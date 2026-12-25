using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using BusGame.Utils;
using UnityEngine;

namespace BusGame.Map
{
    public class LoadedMapTile
    {
        public TileCoord Coord;
        public MapTileData Data;
        public ElevationGridData ElevationGrid;
        public GameObject RootObject;
        public List<TileMeshBuilder.PlacedRoadsideItem> PlacedObjects = new List<TileMeshBuilder.PlacedRoadsideItem>();
    }

    internal struct TileRetryEntry
    {
        public int Attempts;
        public float NextRetryTime;
        public OsmFailureReason Reason;
        public string Detail;
    }

    /// <summary>
    /// Streams small 300m x 300m OpenStreetMap + Elevation tiles ahead of the bus with
    /// atomic disk caching, exponential backoff retries, and ZERO silent fake road fallbacks.
    /// </summary>
    public class MapChunkManager : MonoBehaviour
    {
        [Header("Streaming Settings")]
        [SerializeField] private float tileSizeMeters = 300f;
        [SerializeField] private int loadRadiusTiles = 1; // 1 => 3x3 (900m x 900m), 2 => 5x5 (1.5km x 1.5km)
        [SerializeField] private bool allowNetworkDownloads = true;

        private MapCacheStorage _cache;
        private OsmOverpassClient _overpass;
        private ElevationService _elevation;
        private MapMaterialLibrary _materials;
        private WorldOriginShifter _originShifter;
        private Transform _trackedTarget;

        private readonly Dictionary<TileCoord, LoadedMapTile> _loadedTiles = new Dictionary<TileCoord, LoadedMapTile>();
        private readonly HashSet<TileCoord> _loadingTiles = new HashSet<TileCoord>();
        private readonly Dictionary<TileCoord, TileRetryEntry> _retryQueue = new Dictionary<TileCoord, TileRetryEntry>();
        private TileCoord _lastCenterTile = new TileCoord(int.MaxValue, int.MaxValue);
        private int _loadSessionId;
        private float _lastRetryPollTime;

        public double OriginLat { get; private set; }
        public double OriginLon { get; private set; }
        public float TileSizeMeters => tileSizeMeters;
        public MapMaterialLibrary Materials => _materials;
        public ElevationService Elevation => _elevation;
        public string LastOsmError => _overpass != null ? _overpass.LastErrorMessage : string.Empty;
        public OsmFailureReason LastFailureReason => _overpass != null ? _overpass.LastFailureReason : OsmFailureReason.None;
        public bool HasPendingRetries => _retryQueue.Count > 0;
        public IReadOnlyDictionary<TileCoord, LoadedMapTile> LoadedTiles => _loadedTiles;

        public event Action<LoadedMapTile> OnTileLoaded;
        public event Action<TileCoord> OnTileUnloaded;
        public event Action OnTilesCleared;
        /// <summary>Raised whenever a tile is actively downloading or waiting to retry after failure.</summary>
        public event Action<TileCoord, bool, string> OnTileLoadStatusChanged;

        private void Awake()
        {
            _cache = new MapCacheStorage();
            _overpass = new OsmOverpassClient(_cache);
            _elevation = new ElevationService(_cache);
            _materials = new MapMaterialLibrary();
        }

        public void Initialize(double originLat, double originLon, Transform trackedTarget, WorldOriginShifter shifter)
        {
            ClearAllTiles();
            OriginLat = originLat;
            OriginLon = originLon;
            _trackedTarget = trackedTarget;
            _originShifter = shifter;
            _elevation.ResetOriginElevation();
            _lastCenterTile = new TileCoord(int.MaxValue, int.MaxValue);
            UpdateStreaming(forceImmediate: true);
        }

        public void SetLoadRadius(int radiusTiles)
        {
            loadRadiusTiles = Mathf.Clamp(radiusTiles, 1, 3);
            _lastCenterTile = new TileCoord(int.MaxValue, int.MaxValue);
        }

        /// <summary>Immediately clears retry cooldowns and re-attempts any pending failed tiles.</summary>
        public void RetryFailedTiles()
        {
            OsmOverpassClient.ClearCooldowns();
            var keys = new List<TileCoord>(_retryQueue.Keys);
            for (int i = 0; i < keys.Count; i++)
            {
                var tc = keys[i];
                var entry = _retryQueue[tc];
                entry.NextRetryTime = 0f;
                _retryQueue[tc] = entry;
            }
            _lastCenterTile = new TileCoord(int.MaxValue, int.MaxValue);
            UpdateStreaming(forceImmediate: true);
        }

        private void Update()
        {
            if (_trackedTarget == null) return;
            UpdateStreaming(forceImmediate: false);

            // Poll failed tiles waiting on delayed retry backoff
            if (_retryQueue.Count > 0 && Time.realtimeSinceStartup - _lastRetryPollTime >= 1.0f)
            {
                _lastRetryPollTime = Time.realtimeSinceStartup;
                ProcessDueRetries();
            }
        }

        private void ProcessDueRetries()
        {
            float now = Time.realtimeSinceStartup;
            var due = new List<TileCoord>();
            foreach (var kvp in _retryQueue)
            {
                if (_loadedTiles.ContainsKey(kvp.Key) || _loadingTiles.Contains(kvp.Key)) continue;
                if (now >= kvp.Value.NextRetryTime) due.Add(kvp.Key);
            }
            for (int i = 0; i < due.Count; i++)
            {
                TileCoord tc = due[i];
                OnTileLoadStatusChanged?.Invoke(tc, false, "Loading map...");
                _ = LoadTileAsync(tc);
            }
        }

        private void UpdateStreaming(bool forceImmediate)
        {
            Vector3 originRelativePos = _trackedTarget.position + (_originShifter != null ? _originShifter.AccumulatedOffset : Vector3.zero);
            TileCoord center = new TileCoord(
                Mathf.RoundToInt(originRelativePos.x / tileSizeMeters),
                Mathf.RoundToInt(originRelativePos.z / tileSizeMeters));

            if (!forceImmediate && center.Equals(_lastCenterTile)) return;
            _lastCenterTile = center;

            // Unload out-of-range tiles (keep +1 ring hysteresis)
            int keepRadius = loadRadiusTiles + 1;
            var toUnload = new List<TileCoord>();
            foreach (var kvp in _loadedTiles)
            {
                if (Mathf.Abs(kvp.Key.x - center.x) > keepRadius ||
                    Mathf.Abs(kvp.Key.z - center.z) > keepRadius)
                {
                    toUnload.Add(kvp.Key);
                }
            }
            for (int i = 0; i < toUnload.Count; i++) UnloadTile(toUnload[i]);

            // Drop retry entries for tiles the player has already left far behind
            var staleRetries = new List<TileCoord>();
            foreach (var kvp in _retryQueue)
            {
                if (Mathf.Abs(kvp.Key.x - center.x) > keepRadius ||
                    Mathf.Abs(kvp.Key.z - center.z) > keepRadius)
                    staleRetries.Add(kvp.Key);
            }
            for (int i = 0; i < staleRetries.Count; i++) _retryQueue.Remove(staleRetries[i]);

            // Collect missing tiles within radius
            float now = Time.realtimeSinceStartup;
            var coordsToLoad = new List<TileCoord>();
            for (int dz = -loadRadiusTiles; dz <= loadRadiusTiles; dz++)
            {
                for (int dx = -loadRadiusTiles; dx <= loadRadiusTiles; dx++)
                {
                    TileCoord tc = new TileCoord(center.x + dx, center.z + dz);
                    if (_loadedTiles.ContainsKey(tc) || _loadingTiles.Contains(tc)) continue;
                    if (_retryQueue.TryGetValue(tc, out TileRetryEntry re) && now < re.NextRetryTime) continue;
                    coordsToLoad.Add(tc);
                }
            }

            // Prioritize: center tile (0) FIRST, then tiles AHEAD of the bus, then remaining neighbors!
            Vector3 fwd = _trackedTarget.forward;
            Vector2 fwdXZ = new Vector2(fwd.x, fwd.z);
            if (fwdXZ.sqrMagnitude > 0.001f) fwdXZ.Normalize();

            coordsToLoad.Sort((a, b) =>
            {
                float sa = ScoreTilePriority(a, center, fwdXZ);
                float sb = ScoreTilePriority(b, center, fwdXZ);
                return sa.CompareTo(sb);
            });

            for (int i = 0; i < coordsToLoad.Count; i++)
            {
                _ = LoadTileAsync(coordsToLoad[i]);
            }
        }

        private static float ScoreTilePriority(TileCoord tc, TileCoord center, Vector2 busFwdXZ)
        {
            int dx = tc.x - center.x;
            int dz = tc.z - center.z;
            if (dx == 0 && dz == 0) return -100f; // Center tile always loads first!

            float distSq = dx * dx + dz * dz;
            Vector2 dir = new Vector2(dx, dz).normalized;
            float forwardDot = Vector2.Dot(dir, busFwdXZ); // +1 ahead, -1 behind
            return distSq - forwardDot * 0.85f;
        }

        private async Task LoadTileAsync(TileCoord coord)
        {
            int session = _loadSessionId;
            _loadingTiles.Add(coord);
            OnTileLoadStatusChanged?.Invoke(coord, false, "Loading map...");
            try
            {
                var elevTask = _elevation.FetchTileElevationAsync(coord, tileSizeMeters, OriginLat, OriginLon, allowNetworkDownloads);
                var osmTask = _overpass.FetchTileAsync(coord, tileSizeMeters, OriginLat, OriginLon, allowNetworkDownloads);

                await Task.WhenAll(elevTask, osmTask);

                if (this == null || gameObject == null || session != _loadSessionId) return;

                OsmFetchResult osmResult = osmTask.Result;
                if (!osmResult.Success || osmResult.Data == null)
                {
                    // NEVER replace a failed tile with fake roads! Schedule delayed retry & notify UI.
                    int attempts = _retryQueue.TryGetValue(coord, out TileRetryEntry prev) ? prev.Attempts + 1 : 1;
                    float expDelay = Mathf.Min(35f, 2.5f * Mathf.Pow(2f, Mathf.Clamp(attempts - 1, 0, 4)));
                    float delay = Mathf.Max(expDelay, osmResult.RetryAfterSeconds);

                    _retryQueue[coord] = new TileRetryEntry
                    {
                        Attempts = attempts,
                        NextRetryTime = Time.realtimeSinceStartup + delay,
                        Reason = osmResult.FailureReason,
                        Detail = osmResult.ErrorMessage
                    };

                    string label = $"Loading map... ({osmResult.ShortReasonLabel}, retry {Mathf.CeilToInt(delay)}s)";
                    OnTileLoadStatusChanged?.Invoke(coord, true, label);
                    return;
                }

                _retryQueue.Remove(coord);

                ElevationGridData elevGrid = elevTask.Result;
                MapTileData osmData = osmResult.Data;

                // Pass ALL currently loaded neighboring roads so poles/trees never touch cross-tile roads!
                var externalRoads = CollectNearbyRoads(coord);
                var placedItems = new List<TileMeshBuilder.PlacedRoadsideItem>();
                GameObject tileGo = TileMeshBuilder.BuildTileObject(osmData, elevGrid, _elevation, tileSizeMeters, _materials, externalRoads, placedItems);
                tileGo.transform.SetParent(transform, false);

                if (_originShifter != null)
                {
                    tileGo.transform.position -= _originShifter.AccumulatedOffset;
                    _originShifter.RegisterRoot(tileGo.transform);
                }

                var loaded = new LoadedMapTile
                {
                    Coord = coord,
                    Data = osmData,
                    ElevationGrid = elevGrid,
                    RootObject = tileGo,
                    PlacedObjects = placedItems
                };

                _loadedTiles[coord] = loaded;

                // Re-check already-loaded neighbor tiles because roads in this new tile may cross old poles/trees!
                RevalidateNeighborsAgainstTile(loaded);
                OnTileLoaded?.Invoke(loaded);
            }
            catch (Exception ex)
            {
                Debug.LogError($"[MapChunkManager] Failed loading tile {coord}: {ex.Message}");
                int attempts = _retryQueue.TryGetValue(coord, out TileRetryEntry prev) ? prev.Attempts + 1 : 1;
                float delay = Mathf.Min(30f, 3f * attempts);
                _retryQueue[coord] = new TileRetryEntry
                {
                    Attempts = attempts,
                    NextRetryTime = Time.realtimeSinceStartup + delay,
                    Reason = OsmFailureReason.ParseError,
                    Detail = ex.Message
                };
                OnTileLoadStatusChanged?.Invoke(coord, true, $"Loading map... (error, retry {Mathf.CeilToInt(delay)}s)");
            }
            finally
            {
                if (session == _loadSessionId) _loadingTiles.Remove(coord);
            }
        }

        private List<OsmRoad> CollectNearbyRoads(TileCoord excludeCoord)
        {
            var list = new List<OsmRoad>();
            foreach (var kvp in _loadedTiles)
            {
                if (kvp.Key.Equals(excludeCoord)) continue;
                if (Mathf.Abs(kvp.Key.x - excludeCoord.x) > 1 || Mathf.Abs(kvp.Key.z - excludeCoord.z) > 1) continue;
                if (kvp.Value.Data?.Roads != null) list.AddRange(kvp.Value.Data.Roads);
            }
            return list;
        }

        private void RevalidateNeighborsAgainstTile(LoadedMapTile newTile)
        {
            if (newTile?.Data?.Roads == null || newTile.Data.Roads.Count == 0) return;

            var toRebuild = new List<TileCoord>();
            foreach (var kvp in _loadedTiles)
            {
                if (kvp.Key.Equals(newTile.Coord)) continue;
                if (Mathf.Abs(kvp.Key.x - newTile.Coord.x) > 1 || Mathf.Abs(kvp.Key.z - newTile.Coord.z) > 1) continue;

                var placed = kvp.Value.PlacedObjects;
                for (int i = 0; i < placed.Count; i++)
                {
                    var item = placed[i];
                    if (!TileMeshBuilder.IsRoadsideClearOfAllRoads(item.Position, newTile.Data.Roads, null, null, null, item.ClearanceMargin, null))
                    {
                        toRebuild.Add(kvp.Key);
                        break;
                    }
                }
            }

            for (int i = 0; i < toRebuild.Count; i++)
            {
                TileCoord tc = toRebuild[i];
                if (!_loadedTiles.TryGetValue(tc, out LoadedMapTile oldTile)) continue;
                if (oldTile.RootObject != null)
                {
                    _originShifter?.UnregisterRoot(oldTile.RootObject.transform);
                    Destroy(oldTile.RootObject);
                }

                var extRoads = CollectNearbyRoads(tc);
                var newPlaced = new List<TileMeshBuilder.PlacedRoadsideItem>();
                GameObject rebuilt = TileMeshBuilder.BuildTileObject(oldTile.Data, oldTile.ElevationGrid, _elevation, tileSizeMeters, _materials, extRoads, newPlaced);
                rebuilt.transform.SetParent(transform, false);
                if (_originShifter != null)
                {
                    rebuilt.transform.position -= _originShifter.AccumulatedOffset;
                    _originShifter.RegisterRoot(rebuilt.transform);
                }
                oldTile.RootObject = rebuilt;
                oldTile.PlacedObjects = newPlaced;
            }
        }

        private void UnloadTile(TileCoord coord)
        {
            if (_loadedTiles.TryGetValue(coord, out LoadedMapTile tile))
            {
                if (tile.RootObject != null)
                {
                    _originShifter?.UnregisterRoot(tile.RootObject.transform);
                    Destroy(tile.RootObject);
                }
                _loadedTiles.Remove(coord);
                OnTileUnloaded?.Invoke(coord);
            }
        }

        public void ClearAllTiles()
        {
            _loadSessionId++;
            foreach (var kvp in _loadedTiles)
            {
                if (kvp.Value.RootObject != null)
                {
                    _originShifter?.UnregisterRoot(kvp.Value.RootObject.transform);
                    Destroy(kvp.Value.RootObject);
                }
            }
            _loadedTiles.Clear();
            _loadingTiles.Clear();
            _retryQueue.Clear();
            _lastCenterTile = new TileCoord(int.MaxValue, int.MaxValue);
            OnTilesCleared?.Invoke();
        }

        /// <summary>
        /// Finds the closest ground-layer road segment point &amp; heading near (worldX, worldZ)
        /// and places the bus cleanly in the active traffic lane (LEFT in India) facing along the road.
        /// </summary>
        public bool TryGetNearestRoadSpawn(Vector3 nearWorldPos, out Vector3 spawnPos, out Quaternion spawnRotation)
        {
            float bestDistSq = float.MaxValue;
            spawnPos = nearWorldPos + Vector3.up * 0.6f;
            spawnRotation = Quaternion.identity;
            float sideSign = BusGame.Core.GameSettings.Current.rightHandTraffic ? 1f : -1f;

            for (int pass = 0; pass < 2 && bestDistSq == float.MaxValue; pass++)
            {
                foreach (var kvp in _loadedTiles)
                {
                    var roads = kvp.Value.Data.Roads;
                    for (int r = 0; r < roads.Count; r++)
                    {
                        var road = roads[r];
                        if (pass == 0 && (road.IsBridge || road.Layer != 0)) continue;

                        var pts = road.Points;
                        for (int i = 0; i < pts.Count - 1; i++)
                        {
                            Vector3 a = pts[i];
                            Vector3 b = pts[i + 1];
                            Vector3 ab = b - a; ab.y = 0f;
                            float lenSq = ab.sqrMagnitude;
                            if (lenSq < 1f) continue;

                            float t = Mathf.Clamp01(((nearWorldPos.x - a.x) * ab.x + (nearWorldPos.z - a.z) * ab.z) / lenSq);
                            Vector3 closest = a + ab * t;
                            float dx = closest.x - nearWorldPos.x;
                            float dz = closest.z - nearWorldPos.z;
                            float dSq = dx * dx + dz * dz;
                            if (dSq < bestDistSq)
                            {
                                bestDistSq = dSq;
                                float y = _elevation.SampleHeight(closest.x, closest.z, tileSizeMeters);
                                Vector3 fwd = ab / Mathf.Sqrt(lenSq);
                                spawnRotation = Quaternion.LookRotation(fwd, Vector3.up);
                                Vector3 right = Vector3.Cross(Vector3.up, fwd);
                                float laneOff = Mathf.Min(1.9f, road.WidthMeters * 0.22f) * sideSign;
                                spawnPos = new Vector3(closest.x, y + 0.55f, closest.z) + right * laneOff;
                            }
                        }
                    }
                }
            }
            return bestDistSq < float.MaxValue;
        }
    }
}
