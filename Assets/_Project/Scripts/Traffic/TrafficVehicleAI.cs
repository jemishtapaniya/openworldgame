using System.Collections.Generic;
using BusGame.Core;
using UnityEngine;

namespace BusGame.Traffic
{
    public enum TrafficVehicleType
    {
        Car,
        Truck,
        Bike
    }

    /// <summary>
    /// Individual AI vehicle (Car, Truck, or Bike) navigating the OSM RoadGraph.
    /// Follows lanes, obeys speed limits, slows for sharp curves, stops at red traffic signals
    /// and junctions, and maintains safe IDM-style following gaps behind vehicles and the player bus.
    /// </summary>
    public class TrafficVehicleAI : MonoBehaviour
    {
        public TrafficVehicleType VehicleType { get; private set; }
        public float VehicleLength { get; private set; }

        private RoadGraphEdge _currentEdge;
        private RoadGraphEdge _nextEdge;
        private float _edgeProgressMeters;
        private float _currentSpeedMps;
        private float _maxAccel = 3.2f;
        private float _maxBrake = 7.5f;
        private Transform _playerBus;
        private List<TrafficVehicleAI> _activePeers;

        public void ConfigureType(TrafficVehicleType type)
        {
            VehicleType = type;
            switch (type)
            {
                case TrafficVehicleType.Truck:
                    VehicleLength = 7.2f;
                    _maxAccel = 2.0f;
                    _maxBrake = 5.5f;
                    break;
                case TrafficVehicleType.Bike:
                    VehicleLength = 2.1f;
                    _maxAccel = 4.6f;
                    _maxBrake = 9.0f;
                    break;
                default:
                    VehicleLength = 4.4f;
                    _maxAccel = 3.4f;
                    _maxBrake = 7.8f;
                    break;
            }
        }

        public void SpawnOnEdge(RoadGraphEdge edge, float startOffsetMeters, Transform playerBus, List<TrafficVehicleAI> peers)
        {
            _currentEdge = edge;
            _edgeProgressMeters = Mathf.Clamp(startOffsetMeters, 0f, Mathf.Max(0f, edge.Length - 1f));
            _playerBus = playerBus;
            _activePeers = peers;
            _currentSpeedMps = edge.SpeedLimitMps * 0.65f;
            _nextEdge = ChooseNextEdge(edge);

            Vector3 pos = GetLanePosition(edge, _edgeProgressMeters);
            transform.position = pos;
            if (edge.Direction.sqrMagnitude > 0.001f)
                transform.rotation = Quaternion.LookRotation(edge.Direction, Vector3.up);
        }

        private void Update()
        {
            if (_currentEdge == null) return;

            float dt = Time.deltaTime;
            float targetSpeed = _currentEdge.SpeedLimitMps;

            // 1. Slow down ahead of sharp curves
            float distToEnd = Mathf.Max(0f, _currentEdge.Length - _edgeProgressMeters);
            if (_nextEdge != null)
            {
                float dot = Vector3.Dot(_currentEdge.Direction, _nextEdge.Direction);
                if (dot < 0.85f && distToEnd < 24f)
                {
                    float curveSpeed = Mathf.Lerp(5.5f, _currentEdge.SpeedLimitMps, Mathf.InverseLerp(-0.2f, 0.85f, dot));
                    targetSpeed = Mathf.Min(targetSpeed, curveSpeed);
                }
            }

            // 2. Stop at red/yellow traffic signals or yield briefly at busy junctions
            if (_currentEdge.To != null)
            {
                if (_currentEdge.To.Signal != null)
                {
                    SignalLightColor sig = _currentEdge.To.Signal.GetStateForDirection(_currentEdge.Direction);
                    if (sig != SignalLightColor.Green && distToEnd < 22f && distToEnd > 2.5f)
                    {
                        float stopScale = Mathf.Clamp01((distToEnd - 5.5f) / 14f);
                        targetSpeed = Mathf.Min(targetSpeed, targetSpeed * stopScale);
                        if (distToEnd < 6.5f) targetSpeed = 0f;
                    }
                }
                else if (_currentEdge.To.IsJunction && distToEnd < 10f && distToEnd > 2f)
                {
                    targetSpeed = Mathf.Min(targetSpeed, 6.5f);
                }
            }

            // 3. Safe distance ahead (check active AI peers + player bus)
            float minClearGap = ComputeForwardObstacleGap();
            float desiredGap = VehicleLength * 0.5f + 4.0f + _currentSpeedMps * 1.15f;
            if (minClearGap < desiredGap)
            {
                float gapFactor = Mathf.Clamp01((minClearGap - (VehicleLength * 0.5f + 3.2f)) / Mathf.Max(1f, desiredGap));
                targetSpeed = Mathf.Min(targetSpeed, targetSpeed * gapFactor);
                if (minClearGap < VehicleLength * 0.5f + 3.5f) targetSpeed = 0f;
            }

            // Smooth acceleration / braking
            if (_currentSpeedMps < targetSpeed)
                _currentSpeedMps = Mathf.MoveTowards(_currentSpeedMps, targetSpeed, _maxAccel * dt);
            else
                _currentSpeedMps = Mathf.MoveTowards(_currentSpeedMps, targetSpeed, _maxBrake * dt);

            _edgeProgressMeters += _currentSpeedMps * dt;

            // Advance across edges
            while (_currentEdge != null && _edgeProgressMeters >= _currentEdge.Length)
            {
                float overflow = _edgeProgressMeters - _currentEdge.Length;
                if (_nextEdge == null)
                {
                    // Reverse back along opposite edge if dead-end, or despawn cleanly
                    RoadGraphEdge fallback = FindAnyOutgoing(_currentEdge.To, _currentEdge.From);
                    if (fallback == null)
                    {
                        gameObject.SetActive(false);
                        return;
                    }
                    _currentEdge = fallback;
                }
                else
                {
                    _currentEdge = _nextEdge;
                }

                _edgeProgressMeters = overflow;
                _nextEdge = ChooseNextEdge(_currentEdge);
            }

            Vector3 targetPos = GetLanePosition(_currentEdge, _edgeProgressMeters);
            transform.position = Vector3.Lerp(transform.position, targetPos, Mathf.Clamp01(dt * 12f));

            if (_currentEdge.Direction.sqrMagnitude > 0.001f)
            {
                Quaternion targetRot = Quaternion.LookRotation(_currentEdge.Direction, Vector3.up);
                transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, Mathf.Clamp01(dt * 8f));
            }
        }

        private float ComputeForwardObstacleGap()
        {
            float bestGap = 999f;
            Vector3 myPos = transform.position;
            Vector3 myFwd = transform.forward;

            // Check player bus
            if (_playerBus != null)
            {
                Vector3 toBus = _playerBus.position - myPos;
                float fwdDist = Vector3.Dot(toBus, myFwd);
                if (fwdDist > 0f && fwdDist < 36f)
                {
                    float latDist = Vector3.Cross(myFwd, toBus).magnitude;
                    if (latDist < 2.6f)
                        bestGap = Mathf.Min(bestGap, fwdDist - 5.5f);
                }
            }

            // Check AI peers
            if (_activePeers != null)
            {
                for (int i = 0; i < _activePeers.Count; i++)
                {
                    TrafficVehicleAI peer = _activePeers[i];
                    if (peer == null || peer == this || !peer.gameObject.activeInHierarchy) continue;

                    Vector3 toPeer = peer.transform.position - myPos;
                    float fwdDist = Vector3.Dot(toPeer, myFwd);
                    if (fwdDist > 0f && fwdDist < 32f)
                    {
                        float latDist = Vector3.Cross(myFwd, toPeer).magnitude;
                        if (latDist < 1.9f)
                            bestGap = Mathf.Min(bestGap, fwdDist - peer.VehicleLength * 0.5f);
                    }
                }
            }

            return bestGap;
        }

        private static Vector3 GetLanePosition(RoadGraphEdge edge, float distAlong)
        {
            Vector3 center = Vector3.Lerp(edge.From.Position, edge.To.Position, Mathf.Clamp01(distAlong / Mathf.Max(0.1f, edge.Length)));
            Vector3 right = Vector3.Cross(Vector3.up, edge.Direction).normalized;
            float sideSign = GameSettings.Current.rightHandTraffic ? 1f : -1f;
            float laneOffset = Mathf.Min(2.2f, edge.RoadWidth * 0.24f) * sideSign;
            return center + right * laneOffset + Vector3.up * 0.05f;
        }

        private static RoadGraphEdge ChooseNextEdge(RoadGraphEdge current)
        {
            if (current?.To == null || current.To.Outgoing.Count == 0) return null;

            var candidates = new List<RoadGraphEdge>(current.To.Outgoing.Count);
            for (int i = 0; i < current.To.Outgoing.Count; i++)
            {
                RoadGraphEdge e = current.To.Outgoing[i];
                if (e.To != current.From) candidates.Add(e);
            }

            if (candidates.Count == 0) return current.To.Outgoing[0];
            return candidates[Random.Range(0, candidates.Count)];
        }

        private static RoadGraphEdge FindAnyOutgoing(RoadGraphNode node, RoadGraphNode avoid)
        {
            if (node == null || node.Outgoing.Count == 0) return null;
            for (int i = 0; i < node.Outgoing.Count; i++)
            {
                if (node.Outgoing[i].To != avoid) return node.Outgoing[i];
            }
            return node.Outgoing[0];
        }
    }
}
