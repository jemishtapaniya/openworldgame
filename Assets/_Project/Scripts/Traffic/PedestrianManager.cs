using System.Collections.Generic;
using BusGame.Core;
using BusGame.Utils;
using UnityEngine;

namespace BusGame.Traffic
{
    /// <summary>
    /// Spawns and animates low-poly LOD pedestrians walking along sidewalk offsets
    /// near the player's bus, pausing at red signals and despawning when out of range.
    /// </summary>
    public class PedestrianManager : MonoBehaviour
    {
        [SerializeField] private int maxActivePedestrians = 24;
        [SerializeField] private float spawnRadius = 150f;
        [SerializeField] private float despawnRadius = 195f;

        private class PedestrianAgent
        {
            public GameObject Root;
            public Transform LeftLeg;
            public Transform RightLeg;
            public RoadGraphEdge Edge;
            public float Progress;
            public float SideSign;
            public float Speed;
            public float WalkPhase;
        }

        private TrafficManager _trafficManager;
        private Transform _playerBus;
        private WorldOriginShifter _originShifter;
        private readonly List<PedestrianAgent> _agents = new List<PedestrianAgent>();
        private Shader _litShader;
        private float _spawnTimer;

        public void Initialize(TrafficManager traffic, Transform playerBus, WorldOriginShifter shifter)
        {
            if (_originShifter != null) _originShifter.OnOriginShifted -= HandleOriginShifted;
            _trafficManager = traffic;
            _playerBus = playerBus;
            _originShifter = shifter;
            _litShader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            if (_originShifter != null) _originShifter.OnOriginShifted += HandleOriginShifted;
            ApplyQualityPreset(GameSettings.Current.qualityPreset);
        }

        public void ApplyQualityPreset(QualityPreset preset)
        {
            maxActivePedestrians = preset == QualityPreset.Low ? 10 : (preset == QualityPreset.Medium ? 22 : 36);
        }

        public void ClearAll()
        {
            for (int i = 0; i < _agents.Count; i++)
            {
                if (_agents[i].Root != null) Destroy(_agents[i].Root);
            }
            _agents.Clear();
        }

        private void OnDestroy()
        {
            if (_originShifter != null) _originShifter.OnOriginShifted -= HandleOriginShifted;
        }

        private void HandleOriginShifted(Vector3 delta)
        {
            for (int i = 0; i < _agents.Count; i++)
            {
                if (_agents[i].Root != null) _agents[i].Root.transform.position += delta;
            }
        }

        private void Update()
        {
            if (_playerBus == null || _trafficManager?.Graph == null) return;

            float dt = Time.deltaTime;
            Vector3 busPos = _playerBus.position;
            float despawnSq = despawnRadius * despawnRadius;

            for (int i = _agents.Count - 1; i >= 0; i--)
            {
                PedestrianAgent ped = _agents[i];
                if (ped.Root == null || ped.Edge == null)
                {
                    if (ped.Root != null) Destroy(ped.Root);
                    _agents.RemoveAt(i);
                    continue;
                }

                if ((ped.Root.transform.position - busPos).sqrMagnitude > despawnSq)
                {
                    Destroy(ped.Root);
                    _agents.RemoveAt(i);
                    continue;
                }

                // Pause near red traffic signals at edge end
                bool waitingAtCrossing = false;
                float distToEnd = ped.Edge.Length - ped.Progress;
                if (ped.Edge.To?.Signal != null && distToEnd < 4f)
                {
                    if (ped.Edge.To.Signal.GetStateForDirection(ped.Edge.Direction) != SignalLightColor.Green)
                        waitingAtCrossing = true;
                }

                if (!waitingAtCrossing)
                {
                    ped.Progress += ped.Speed * dt;
                    ped.WalkPhase += dt * ped.Speed * 4.5f;
                    if (ped.Progress >= ped.Edge.Length)
                    {
                        if (ped.Edge.To != null && ped.Edge.To.Outgoing.Count > 0)
                        {
                            ped.Edge = ped.Edge.To.Outgoing[Random.Range(0, ped.Edge.To.Outgoing.Count)];
                            ped.Progress = 0f;
                        }
                        else
                        {
                            Destroy(ped.Root);
                            _agents.RemoveAt(i);
                            continue;
                        }
                    }
                }

                Vector3 pos = GetSidewalkPos(ped.Edge, ped.Progress, ped.SideSign);
                ped.Root.transform.position = pos;
                if (ped.Edge.Direction.sqrMagnitude > 0.01f)
                    ped.Root.transform.rotation = Quaternion.LookRotation(ped.Edge.Direction, Vector3.up);

                float swing = waitingAtCrossing ? 0f : Mathf.Sin(ped.WalkPhase) * 26f;
                ped.LeftLeg.localRotation = Quaternion.Euler(swing, 0f, 0f);
                ped.RightLeg.localRotation = Quaternion.Euler(-swing, 0f, 0f);
            }

            _spawnTimer += dt;
            if (_spawnTimer >= 0.7f)
            {
                _spawnTimer = 0f;
                TrySpawnPedestrians();
            }
        }

        private void TrySpawnPedestrians()
        {
            var edges = _trafficManager.Graph.Edges;
            if (_agents.Count >= maxActivePedestrians || edges.Count == 0) return;

            Vector3 busPos = _playerBus.position;
            float maxSq = spawnRadius * spawnRadius;

            for (int attempt = 0; attempt < 8 && _agents.Count < maxActivePedestrians; attempt++)
            {
                RoadGraphEdge edge = edges[Random.Range(0, edges.Count)];
                if (edge.Length < 8f) continue;

                Vector3 mid = (edge.From.Position + edge.To.Position) * 0.5f;
                if ((mid - busPos).sqrMagnitude > maxSq) continue;

                _agents.Add(CreatePedestrian(edge));
            }
        }

        private PedestrianAgent CreatePedestrian(RoadGraphEdge edge)
        {
            float side = Random.value > 0.5f ? 1f : -1f;
            float progress = Random.Range(0f, edge.Length * 0.8f);

            GameObject root = new GameObject("Pedestrian");
            root.transform.SetParent(transform, false);
            root.transform.position = GetSidewalkPos(edge, progress, side);

            Color shirtColor = new Color(Random.Range(0.2f, 0.85f), Random.Range(0.2f, 0.85f), Random.Range(0.2f, 0.85f));
            Material shirtMat = new Material(_litShader) { enableInstancing = true, color = shirtColor };
            Material pantsMat = new Material(_litShader) { enableInstancing = true, color = new Color(0.16f, 0.18f, 0.22f) };
            Material skinMat = new Material(_litShader) { enableInstancing = true, color = new Color(0.75f, 0.58f, 0.46f) };

            var renderers = new List<Renderer>();
            renderers.Add(MakePart(root.transform, "Torso", PrimitiveType.Cube, new Vector3(0f, 1.1f, 0f), new Vector3(0.36f, 0.52f, 0.20f), shirtMat));
            renderers.Add(MakePart(root.transform, "Head", PrimitiveType.Sphere, new Vector3(0f, 1.54f, 0f), new Vector3(0.22f, 0.24f, 0.22f), skinMat));

            GameObject legL = new GameObject("LegL");
            legL.transform.SetParent(root.transform, false);
            legL.transform.localPosition = new Vector3(-0.09f, 0.82f, 0f);
            renderers.Add(MakePart(legL.transform, "MeshL", PrimitiveType.Cube, new Vector3(0f, -0.38f, 0f), new Vector3(0.13f, 0.76f, 0.14f), pantsMat));

            GameObject legR = new GameObject("LegR");
            legR.transform.SetParent(root.transform, false);
            legR.transform.localPosition = new Vector3(0.09f, 0.82f, 0f);
            renderers.Add(MakePart(legR.transform, "MeshR", PrimitiveType.Cube, new Vector3(0f, -0.38f, 0f), new Vector3(0.13f, 0.76f, 0.14f), pantsMat));

            LODGroup lod = root.AddComponent<LODGroup>();
            lod.SetLODs(new[] { new LOD(0.015f, renderers.ToArray()) });
            lod.RecalculateBounds();

            return new PedestrianAgent
            {
                Root = root,
                LeftLeg = legL.transform,
                RightLeg = legR.transform,
                Edge = edge,
                Progress = progress,
                SideSign = side,
                Speed = Random.Range(1.15f, 1.55f),
                WalkPhase = Random.Range(0f, 6.28f)
            };
        }

        private static Renderer MakePart(Transform parent, string name, PrimitiveType type, Vector3 pos, Vector3 scale, Material mat)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = scale;
            Destroy(go.GetComponent<Collider>());
            Renderer r = go.GetComponent<Renderer>();
            r.sharedMaterial = mat;
            return r;
        }

        private static Vector3 GetSidewalkPos(RoadGraphEdge edge, float dist, float sideSign)
        {
            Vector3 center = Vector3.Lerp(edge.From.Position, edge.To.Position, Mathf.Clamp01(dist / Mathf.Max(0.1f, edge.Length)));
            Vector3 right = Vector3.Cross(Vector3.up, edge.Direction).normalized;
            float offset = (edge.RoadWidth * 0.5f + 1.05f) * sideSign;
            return center + right * offset + Vector3.up * 0.02f;
        }
    }
}
