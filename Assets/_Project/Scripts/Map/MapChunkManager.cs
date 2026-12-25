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
        public GameObject RootObject;
    }

    /// <summary>
    /// Streams 500m x 500m OpenStreetMap + Elevation tiles in and out around the player's bus.
    /// Integrates with WorldOriginShifter so distant drives remain precision-stable.
    /// </summary>
    public class MapChunkManager : MonoBehaviour
    {
        [Header("Streaming Settings")]
        [SerializeField] private float tileSizeMeters = 500f;
        [SerializeField] private int loadRadiusTiles = 1; // 1 => 3x3 (1.5km x 1.5km), 2 => 5x5
        [SerializeField] private bool allowNetworkDownloads = true;

        private MapCacheStorage _cache;
        private OsmOverpassClient _overpass;
        private ElevationService _elevation;
        private MapMaterialLibrary _materials;
        private WorldOriginShifter _originShifter;
        private Transform _trackedTarget;

        private readonly Dictionary<TileCoord, LoadedMapTile> _loadedTiles = new Dictionary<TileCoord, LoadedMapTile>();
        private readonly HashSet<TileCoord> _loadingTiles = new HashSet<TileCoord>();
        private TileCoord _lastCenterTile = new TileCoord(int.MaxValue, int.MaxValue);
        private int _loadSessionId;

        public double OriginLat { get; private set; }
        public double OriginLon { get; private set; }
        public float TileSizeMeters => tileSizeMeters;
        public MapMaterialLibrary Materials => _materials;
        public ElevationService Elevation => _elevation;
        public string LastOsmError => _overpass != null ? _overpass.LastErrorMessage : string.Empty;
        public IReadOnlyDictionary<TileCoord, LoadedMapTile> LoadedTiles => _loadedTiles;

        public event Action<LoadedMapTile> OnTileLoaded;
        public event Action<TileCoord> OnTileUnloaded;
        public event Action OnTilesCleared;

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

        private void Update()
        {
            if (_trackedTarget == null) return;
            UpdateStreaming(forceImmediate: false);
        }

        private void UpdateStreaming(bool forceImmediate)
        {
            Vector3 originRelativePos = _trackedTarget.position + (_originShifter != null ? _originShifter.AccumulatedOffset : Vector3.zero);
            TileCoord center = new TileCoord(
                Mathf.RoundToInt(originRelativePos.x / tileSizeMeters),
                Mathf.RoundToInt(originRelativePos.z / tileSizeMeters));

            if (!forceImmediate && center.Equals(_lastCenterTile)) return;
            _lastCenterTile = center;

            // Unload out-of-range tiles (keep +1 ring hysteresis to prevent thrashing on tile edges)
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

            for (int i = 0; i < toUnload.Count; i++)
            {
                UnloadTile(toUnload[i]);
            }

            // Load center tile first, then spiral outward
            var coordsToLoad = new List<TileCoord>();
            for (int dz = -loadRadiusTiles; dz <= loadRadiusTiles; dz++)
            {
                for (int dx = -loadRadiusTiles; dx <= loadRadiusTiles; dx++)
                {
                    TileCoord tc = new TileCoord(center.x + dx, center.z + dz);
                    if (!_loadedTiles.ContainsKey(tc) && !_loadingTiles.Contains(tc))
                    {
                        coordsToLoad.Add(tc);
                    }
                }
            }

            coordsToLoad.Sort((a, b) =>
            {
                int da = (a.x - center.x) * (a.x - center.x) + (a.z - center.z) * (a.z - center.z);
                int db = (b.x - center.x) * (b.x - center.x) + (b.z - center.z) * (b.z - center.z);
                return da.CompareTo(db);
            });

            for (int i = 0; i < coordsToLoad.Count; i++)
            {
                _ = LoadTileAsync(coordsToLoad[i]);
            }
        }

        private async Task LoadTileAsync(TileCoord coord)
        {
            int session = _loadSessionId;
            _loadingTiles.Add(coord);
            try
            {
                var elevTask = _elevation.FetchTileElevationAsync(coord, tileSizeMeters, OriginLat, OriginLon, allowNetworkDownloads);
                var osmTask = _overpass.FetchTileAsync(coord, tileSizeMeters, OriginLat, OriginLon, allowNetworkDownloads);

                await Task.WhenAll(elevTask, osmTask);

                if (this == null || gameObject == null || session != _loadSessionId) return;

                ElevationGridData elevGrid = elevTask.Result;
                MapTileData osmData = osmTask.Result;

                GameObject tileGo = TileMeshBuilder.BuildTileObject(osmData, elevGrid, _elevation, tileSizeMeters, _materials);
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
                    RootObject = tileGo
                };

                _loadedTiles[coord] = loaded;
                OnTileLoaded?.Invoke(loaded);
            }
            catch (Exception ex)
            {
                Debug.LogError($"[MapChunkManager] Failed loading tile {coord}: {ex.Message}");
            }
            finally
            {
                if (session == _loadSessionId) _loadingTiles.Remove(coord);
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

            // Pass 1: ground-layer non-bridge roads; Pass 2: any road fallback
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
