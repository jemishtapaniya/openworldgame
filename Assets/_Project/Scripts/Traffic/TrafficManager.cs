using System.Collections.Generic;
using BusGame.Core;
using BusGame.Map;
using BusGame.Utils;
using BusGame.Vehicle;
using UnityEngine;

namespace BusGame.Traffic
{
    /// <summary>
    /// Manages pooled AI Cars, Trucks, and Bikes on the streamed OSM RoadGraph near the player's bus,
    /// spawns TrafficSignalControllers at signalized intersections, and despawns distant vehicles.
    /// </summary>
    public class TrafficManager : MonoBehaviour
    {
        [Header("Traffic Density & Radii")]
        [SerializeField] private int maxActiveVehicles = 20;
        [SerializeField] private float minSpawnRadius = 65f;
        [SerializeField] private float maxSpawnRadius = 240f;
        [SerializeField] private float despawnRadius = 290f;

        private MapChunkManager _mapManager;
        private WorldOriginShifter _originShifter;
        private Transform _playerBus;
        private BusInputProvider _busInput;
        private RoadGraph _roadGraph;

        private readonly List<TrafficVehicleAI> _activeVehicles = new List<TrafficVehicleAI>();
        private readonly Queue<TrafficVehicleAI> _pool = new Queue<TrafficVehicleAI>();
        private readonly Dictionary<TileCoord, List<TrafficSignalController>> _tileSignals = new Dictionary<TileCoord, List<TrafficSignalController>>();

        private float _spawnCheckTimer;

        // Shared materials to avoid GPU material bloat / leaks across vehicle pool cycles
        private Material[] _carBodyMats;
        private Material[] _busBodyMats;
        private Material _busStripeMat;
        private Material _autoYellowMat;
        private Material _autoGreenMat;
        private Material _truckBodyMat;
        private Material _darkMat;
        private Material _glassMat;
        private Material _rimMat;
        private Material _plateMat;
        private Material _headMat;
        private Material _tailMat;
        private Material _indMat;

        public RoadGraph Graph => _roadGraph;

        public void Initialize(MapChunkManager mapManager, Transform playerBus, WorldOriginShifter shifter)
        {
            if (_mapManager != null)
            {
                _mapManager.OnTileLoaded -= HandleTileLoaded;
                _mapManager.OnTileUnloaded -= HandleTileUnloaded;
            }
            if (_originShifter != null)
            {
                _originShifter.OnOriginShifted -= HandleOriginShifted;
            }

            _mapManager = mapManager;
            _playerBus = playerBus;
            _busInput = playerBus != null ? playerBus.GetComponent<BusInputProvider>() : null;
            _originShifter = shifter;
            _roadGraph = new RoadGraph(_mapManager.Elevation, _mapManager.TileSizeMeters);

            EnsureSharedMaterials();

            _mapManager.OnTileLoaded += HandleTileLoaded;
            _mapManager.OnTileUnloaded += HandleTileUnloaded;
            if (_originShifter != null) _originShifter.OnOriginShifted += HandleOriginShifted;

            ApplyQualityPreset(GameSettings.Current.qualityPreset);
        }

        private void EnsureSharedMaterials()
        {
            if (_carBodyMats != null) return;

            Color[] carPalette =
            {
                new Color(0.70f, 0.14f, 0.14f), // Crimson metallic
                new Color(0.86f, 0.87f, 0.89f), // Pearl white
                new Color(0.14f, 0.24f, 0.42f), // Deep navy
                new Color(0.20f, 0.21f, 0.24f), // Graphite grey
                new Color(0.14f, 0.40f, 0.30f), // Emerald green
                new Color(0.56f, 0.58f, 0.62f)  // Metallic silver
            };

            _carBodyMats = new Material[carPalette.Length];
            for (int i = 0; i < carPalette.Length; i++)
                _carBodyMats[i] = UnityCompat.CreateSafeLitMaterial(carPalette[i], 0.84f, 0.32f, instancing: true);

            Color[] busPalette =
            {
                new Color(0.76f, 0.14f, 0.14f), // DTC / BEST red
                new Color(0.10f, 0.38f, 0.68f), // City transit blue
                new Color(0.86f, 0.42f, 0.08f), // Orange Express
                new Color(0.12f, 0.48f, 0.28f)  // CNG green city bus
            };
            _busBodyMats = new Material[busPalette.Length];
            for (int i = 0; i < busPalette.Length; i++)
                _busBodyMats[i] = UnityCompat.CreateSafeLitMaterial(busPalette[i], 0.72f, 0.18f, instancing: true);

            _busStripeMat = UnityCompat.CreateSafeLitMaterial(new Color(0.92f, 0.90f, 0.84f), 0.56f, 0.08f, instancing: true);
            _autoYellowMat = UnityCompat.CreateSafeLitMaterial(new Color(0.96f, 0.76f, 0.08f), 0.65f, 0.12f, instancing: true);
            _autoGreenMat = UnityCompat.CreateSafeLitMaterial(new Color(0.08f, 0.44f, 0.20f), 0.65f, 0.12f, instancing: true);

            _truckBodyMat = UnityCompat.CreateSafeLitMaterial(new Color(0.84f, 0.82f, 0.76f), 0.52f, 0.16f, instancing: true);
            _darkMat = UnityCompat.CreateSafeLitMaterial(new Color(0.09f, 0.10f, 0.11f), 0.26f, 0.05f, instancing: true);
            _glassMat = UnityCompat.CreateSafeLitMaterial(new Color(0.07f, 0.13f, 0.19f), 0.95f, 0.22f, instancing: true);
            _rimMat = UnityCompat.CreateSafeLitMaterial(new Color(0.78f, 0.80f, 0.84f), 0.88f, 0.92f, instancing: true);
            _plateMat = UnityCompat.CreateSafeLitMaterial(new Color(0.92f, 0.90f, 0.82f), 0.45f, 0.05f, instancing: true);

            // Light materials have _EMISSION enabled so per-vehicle MaterialPropertyBlock drives on/off cleanly
            _headMat = UnityCompat.CreateSafeLitMaterial(new Color(0.76f, 0.78f, 0.80f), 0.9f, 0f, instancing: false);
            _headMat.EnableKeyword("_EMISSION");
            if (_headMat.HasProperty("_EmissionColor")) _headMat.SetColor("_EmissionColor", Color.black);

            _tailMat = UnityCompat.CreateSafeLitMaterial(new Color(0.42f, 0.05f, 0.05f), 0.85f, 0f, instancing: false);
            _tailMat.EnableKeyword("_EMISSION");
            if (_tailMat.HasProperty("_EmissionColor")) _tailMat.SetColor("_EmissionColor", Color.black);

            _indMat = UnityCompat.CreateSafeLitMaterial(new Color(0.46f, 0.25f, 0.04f), 0.85f, 0f, instancing: false);
            _indMat.EnableKeyword("_EMISSION");
            if (_indMat.HasProperty("_EmissionColor")) _indMat.SetColor("_EmissionColor", Color.black);
        }

        public void ApplyQualityPreset(QualityPreset preset)
        {
            maxActiveVehicles = preset == QualityPreset.Low ? 10 : (preset == QualityPreset.Medium ? 20 : 32);
        }

        public void ClearAllTraffic()
        {
            for (int i = _activeVehicles.Count - 1; i >= 0; i--)
            {
                ReturnToPool(_activeVehicles[i]);
            }
            _activeVehicles.Clear();

            foreach (var kvp in _tileSignals)
            {
                for (int i = 0; i < kvp.Value.Count; i++)
                {
                    if (kvp.Value[i] != null) Destroy(kvp.Value[i].gameObject);
                }
            }
            _tileSignals.Clear();
            _roadGraph?.Clear();
        }

        private void OnDestroy()
        {
            if (_mapManager != null)
            {
                _mapManager.OnTileLoaded -= HandleTileLoaded;
                _mapManager.OnTileUnloaded -= HandleTileUnloaded;
            }
            if (_originShifter != null)
            {
                _originShifter.OnOriginShifted -= HandleOriginShifted;
            }
        }

        private void HandleOriginShifted(Vector3 delta)
        {
            _roadGraph?.ShiftAllNodes(delta);
            for (int i = 0; i < _activeVehicles.Count; i++)
            {
                if (_activeVehicles[i] != null) _activeVehicles[i].transform.position += delta;
            }
            foreach (var kvp in _tileSignals)
            {
                for (int i = 0; i < kvp.Value.Count; i++)
                {
                    if (kvp.Value[i] != null) kvp.Value[i].transform.position += delta;
                }
            }
        }

        private void HandleTileLoaded(LoadedMapTile tile)
        {
            Vector3 shiftOffset = _originShifter != null ? -_originShifter.AccumulatedOffset : Vector3.zero;
            _roadGraph.AddTile(tile.Data, shiftOffset);

            var spawnedSignals = new List<TrafficSignalController>();

            // Spawn traffic signals on OSM signal nodes — offset cleanly onto the sidewalk corner (never in the middle of the road!)
            foreach (var sig in tile.Data.TrafficSignals)
            {
                float y = _mapManager.Elevation.SampleHeight(sig.WorldPos.x, sig.WorldPos.z, _mapManager.TileSizeMeters);
                Vector3 centerPos = new Vector3(sig.WorldPos.x, y, sig.WorldPos.z);
                if (TryFindSafeSignalCorner(centerPos, tile.Data.Roads, out Vector3 cornerPos))
                {
                    TrafficSignalController ctrl = TrafficSignalController.SpawnAt(transform, cornerPos + shiftOffset, Random.Range(0f, 14f));
                    spawnedSignals.Add(ctrl);

                    if (_roadGraph.Nodes.TryGetValue(sig.NodeId, out RoadGraphNode node))
                    {
                        node.Signal = ctrl;
                    }
                }
            }

            // Also attach signals to a few high-degree junctions if tile had no explicit signal tags
            if (spawnedSignals.Count == 0)
            {
                int added = 0;
                foreach (var kvp in _roadGraph.Nodes)
                {
                    RoadGraphNode n = kvp.Value;
                    if (n.OwnerTile.Equals(tile.Coord) && n.Degree >= 4 && n.Signal == null)
                    {
                        // n.Position is already world-shifted; convert back to tile-local coords to test roads
                        Vector3 localCenter = n.Position - shiftOffset;
                        if (TryFindSafeSignalCorner(localCenter, tile.Data.Roads, out Vector3 cornerLocal))
                        {
                            TrafficSignalController ctrl = TrafficSignalController.SpawnAt(transform, cornerLocal + shiftOffset, added * 6f);
                            n.Signal = ctrl;
                            spawnedSignals.Add(ctrl);
                            added++;
                            if (added >= 2) break;
                        }
                    }
                }
            }

            _tileSignals[tile.Coord] = spawnedSignals;
        }

        private static bool TryFindSafeSignalCorner(Vector3 junctionPos, List<OsmRoad> roads, out Vector3 cornerPos)
        {
            return TileMeshBuilder.TryFindFootpathCorner(junctionPos, roads, out cornerPos);
        }

        private void HandleTileUnloaded(TileCoord coord)
        {
            _roadGraph.RemoveTile(coord);
            if (_tileSignals.TryGetValue(coord, out var list))
            {
                for (int i = 0; i < list.Count; i++)
                {
                    if (list[i] != null) Destroy(list[i].gameObject);
                }
                _tileSignals.Remove(coord);
            }
        }

        private void Update()
        {
            if (_playerBus == null || _roadGraph == null) return;

            // Recycle deactivated or out-of-range vehicles
            float despawnSq = despawnRadius * despawnRadius;
            Vector3 busPos = _playerBus.position;

            for (int i = _activeVehicles.Count - 1; i >= 0; i--)
            {
                TrafficVehicleAI ai = _activeVehicles[i];
                if (ai == null || !ai.gameObject.activeInHierarchy)
                {
                    _activeVehicles.RemoveAt(i);
                    if (ai != null) _pool.Enqueue(ai);
                    continue;
                }

                float dSq = (ai.transform.position - busPos).sqrMagnitude;
                if (dSq > despawnSq)
                {
                    ReturnToPool(ai);
                    _activeVehicles.RemoveAt(i);
                }
            }

            _spawnCheckTimer += Time.deltaTime;
            if (_spawnCheckTimer >= 0.45f)
            {
                _spawnCheckTimer = 0f;
                TrySpawnNearPlayer();
            }
        }

        private void TrySpawnNearPlayer()
        {
            if (_activeVehicles.Count >= maxActiveVehicles || _roadGraph.Edges.Count == 0) return;

            Vector3 busPos = _playerBus.position;
            float minSq = minSpawnRadius * minSpawnRadius;
            float maxSq = maxSpawnRadius * maxSpawnRadius;
            Camera cam = Camera.main;
            Vector3 camPos = cam != null ? cam.transform.position : busPos;
            Vector3 camFwd = cam != null ? cam.transform.forward : _playerBus.forward;
            camFwd.y = 0f;
            if (camFwd.sqrMagnitude < 0.01f) camFwd = Vector3.forward;
            camFwd.Normalize();

            for (int attempt = 0; attempt < 16 && _activeVehicles.Count < maxActiveVehicles; attempt++)
            {
                RoadGraphEdge edge = _roadGraph.Edges[Random.Range(0, _roadGraph.Edges.Count)];
                if (edge.Length < 10f) continue;

                Vector3 mid = (edge.From.Position + edge.To.Position) * 0.5f;
                float dSq = (mid - busPos).sqrMagnitude;
                if (dSq < minSq || dSq > maxSq) continue;

                // Spawn strictly OUT of the player's forward camera view cone (unless very far away >= 150m)
                Vector3 toMid = mid - camPos;
                toMid.y = 0f;
                float camDist = toMid.magnitude;
                if (camDist < 150f && camDist > 1f && Vector3.Dot(camFwd, toMid / camDist) > 0.35f)
                    continue;

                if (IsSpaceOccupied(mid, 14f)) continue;

                TrafficVehicleType type = RollVehicleType();
                TrafficVehicleAI ai = RentOrCreateVehicle(type);
                ai.SpawnOnEdge(edge, Random.Range(1f, edge.Length * 0.6f), _playerBus, _activeVehicles, _busInput);
                _activeVehicles.Add(ai);
            }
        }

        private bool IsSpaceOccupied(Vector3 pos, float radius)
        {
            float rSq = radius * radius;
            for (int i = 0; i < _activeVehicles.Count; i++)
            {
                if ((_activeVehicles[i].transform.position - pos).sqrMagnitude < rSq) return true;
            }
            return false;
        }

        private static TrafficVehicleType RollVehicleType()
        {
            // Realistic Indian urban mix: Cars, Bikes, Auto-Rickshaws, Trucks, City Buses
            float r = Random.value;
            if (r < 0.36f) return TrafficVehicleType.Car;
            if (r < 0.64f) return TrafficVehicleType.Bike;
            if (r < 0.82f) return TrafficVehicleType.Auto;
            if (r < 0.92f) return TrafficVehicleType.Truck;
            return TrafficVehicleType.Bus;
        }

        private TrafficVehicleAI RentOrCreateVehicle(TrafficVehicleType type)
        {
            TrafficVehicleAI ai;
            if (_pool.Count > 0)
            {
                ai = _pool.Dequeue();
                ai.gameObject.SetActive(true);
            }
            else
            {
                ai = CreateVehicleObject(type);
            }
            ai.ConfigureType(type);
            RebuildVehicleSilhouette(ai, type);
            return ai;
        }

        private void ReturnToPool(TrafficVehicleAI ai)
        {
            if (ai == null) return;
            ai.gameObject.SetActive(false);
            _pool.Enqueue(ai);
        }

        private TrafficVehicleAI CreateVehicleObject(TrafficVehicleType type)
        {
            GameObject go = new GameObject($"Traffic_{type}");
            go.transform.SetParent(transform, false);
            BoxCollider col = go.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, 0.8f, 0f);
            col.size = new Vector3(1.8f, 1.4f, 4.2f);
            return go.AddComponent<TrafficVehicleAI>();
        }

        private void RebuildVehicleSilhouette(TrafficVehicleAI ai, TrafficVehicleType type)
        {
            EnsureSharedMaterials();

            for (int i = ai.transform.childCount - 1; i >= 0; i--)
                Destroy(ai.transform.GetChild(i).gameObject);

            Material bodyMat = type == TrafficVehicleType.Truck
                ? _truckBodyMat
                : _carBodyMats[Random.Range(0, _carBodyMats.Length)];

            BoxCollider col = ai.GetComponent<BoxCollider>();
            TrafficVehicleLightsRef lightsRef;

            if (type == TrafficVehicleType.Bike)
            {
                lightsRef = TrafficMeshBuilder.BuildBike(ai.transform, bodyMat, _darkMat, _rimMat, _headMat, _tailMat, _indMat);
                if (col != null) { col.center = new Vector3(0f, 0.7f, 0f); col.size = new Vector3(0.65f, 1.3f, 2.0f); }
            }
            else if (type == TrafficVehicleType.Auto)
            {
                lightsRef = TrafficMeshBuilder.BuildAuto(ai.transform, _autoYellowMat, _autoGreenMat, _glassMat, _darkMat, _rimMat, _plateMat, _headMat, _tailMat, _indMat);
                if (col != null) { col.center = new Vector3(0f, 0.86f, 0f); col.size = new Vector3(1.32f, 1.65f, 2.75f); }
            }
            else if (type == TrafficVehicleType.Truck)
            {
                lightsRef = TrafficMeshBuilder.BuildTruck(ai.transform, bodyMat, _glassMat, _darkMat, _rimMat, _plateMat, _headMat, _tailMat, _indMat);
                if (col != null) { col.center = new Vector3(0f, 1.5f, 0f); col.size = new Vector3(2.35f, 2.6f, 7.0f); }
            }
            else if (type == TrafficVehicleType.Bus)
            {
                Material busMat = _busBodyMats[Random.Range(0, _busBodyMats.Length)];
                lightsRef = TrafficMeshBuilder.BuildBus(ai.transform, busMat, _busStripeMat, _glassMat, _darkMat, _rimMat, _plateMat, _headMat, _tailMat, _indMat);
                if (col != null) { col.center = new Vector3(0f, 1.55f, 0f); col.size = new Vector3(2.46f, 2.9f, 10.1f); }
            }
            else
            {
                lightsRef = TrafficMeshBuilder.BuildCar(ai.transform, bodyMat, _glassMat, _darkMat, _rimMat, _plateMat, _headMat, _tailMat, _indMat);
                if (col != null) { col.center = new Vector3(0f, 0.75f, 0f); col.size = new Vector3(1.82f, 1.4f, 4.2f); }
            }

            ai.BindLights(lightsRef);
        }
    }
}
