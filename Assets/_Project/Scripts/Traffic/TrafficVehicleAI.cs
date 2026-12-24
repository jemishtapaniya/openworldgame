using System.Collections.Generic;
using BusGame.Core;
using BusGame.Vehicle;
using UnityEngine;

namespace BusGame.Traffic
{
    public enum TrafficVehicleType
    {
        Car,
        Truck,
        Bike,
        Auto,
        Bus
    }

    /// <summary>
    /// Individual AI vehicle (Car, Truck, Bike, Indian Auto-Rickshaw, or City Bus) navigating the OSM RoadGraph.
    /// Drives on the LEFT in India (configurable via GameSettings), follows lanes &amp; one-way roads,
    /// stops at red traffic signals, slows for curves, uses throttled SphereCast collision avoidance
    /// so it never passes through walls/barricades/vehicles, runs night headlights/brake/indicator lights,
    /// and smoothly pulls aside on broad roads (&gt;= 7.5 m) when the player bus honks behind it.
    /// </summary>
    public class TrafficVehicleAI : MonoBehaviour
    {
        private const float BroadRoadWidthThreshold = 7.5f;
        private const float HornDetectRange = 42f;
        private const float HornYieldHoldDuration = 2.5f;

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        private static readonly Color HeadOffBase = new Color(0.76f, 0.78f, 0.80f);
        private static readonly Color HeadOnBase = new Color(1.0f, 0.98f, 0.86f);
        private static readonly Color HeadOnEmit = new Color(1.0f, 0.95f, 0.80f) * 3.8f;

        private static readonly Color TailOffBase = new Color(0.42f, 0.05f, 0.05f);
        private static readonly Color TailRunBase = new Color(0.78f, 0.08f, 0.06f);
        private static readonly Color TailRunEmit = new Color(0.95f, 0.08f, 0.05f) * 1.6f;
        private static readonly Color BrakeOnBase = new Color(1.0f, 0.14f, 0.08f);
        private static readonly Color BrakeOnEmit = new Color(1.0f, 0.12f, 0.06f) * 5.2f;

        private static readonly Color IndOffBase = new Color(0.46f, 0.25f, 0.04f);
        private static readonly Color IndOnBase = new Color(1.0f, 0.64f, 0.04f);
        private static readonly Color IndOnEmit = new Color(1.0f, 0.56f, 0.02f) * 4.6f;

        public TrafficVehicleType VehicleType { get; private set; }
        public float VehicleLength { get; private set; }
        public float VehicleHalfWidth { get; private set; }

        private RoadGraphEdge _currentEdge;
        private RoadGraphEdge _nextEdge;
        private float _edgeProgressMeters;
        private float _currentSpeedMps;
        private float _maxAccel = 3.2f;
        private float _maxBrake = 7.5f;
        private Transform _playerBus;
        private BusInputProvider _busInput;
        private List<TrafficVehicleAI> _activePeers;
        private Collider _ownCollider;
        private float _wallCheckTimer;
        private bool _wallBlockedAhead;

        // Horn yield state
        private float _hornYieldTimer;
        private float _hornYieldOffset;
        private float _hornYieldTargetOffset;
        private bool _isYieldingToHorn;

        // Lighting state
        private TrafficVehicleLightsRef _lights;
        private MaterialPropertyBlock _mpb;
        private bool _headlightsOn;
        private bool _braking;
        private bool _leftIndActive;
        private bool _rightIndActive;
        private bool _lastHeadState;
        private bool _lastBrakeState;
        private bool _lastRunState;
        private bool _lastLeftIndState;
        private bool _lastRightIndState;
        private bool _lightsDirty = true;

        public void ConfigureType(TrafficVehicleType type)
        {
            VehicleType = type;
            if (_ownCollider == null) _ownCollider = GetComponent<Collider>();
            _wallCheckTimer = Random.Range(0f, 0.15f);
            _wallBlockedAhead = false;

            switch (type)
            {
                case TrafficVehicleType.Bus:
                    VehicleLength = 10.2f;
                    VehicleHalfWidth = 1.25f;
                    _maxAccel = 1.85f;
                    _maxBrake = 5.4f;
                    break;
                case TrafficVehicleType.Truck:
                    VehicleLength = 7.2f;
                    VehicleHalfWidth = 1.18f;
                    _maxAccel = 2.0f;
                    _maxBrake = 5.5f;
                    break;
                case TrafficVehicleType.Auto:
                    VehicleLength = 2.8f;
                    VehicleHalfWidth = 0.68f;
                    _maxAccel = 2.9f;
                    _maxBrake = 7.2f;
                    break;
                case TrafficVehicleType.Bike:
                    VehicleLength = 2.1f;
                    VehicleHalfWidth = 0.42f;
                    _maxAccel = 4.6f;
                    _maxBrake = 9.0f;
                    break;
                default:
                    VehicleLength = 4.4f;
                    VehicleHalfWidth = 0.92f;
                    _maxAccel = 3.4f;
                    _maxBrake = 7.8f;
                    break;
            }
        }

        public void BindLights(TrafficVehicleLightsRef lights)
        {
            _lights = lights;
            if (_mpb == null) _mpb = new MaterialPropertyBlock();
            _lightsDirty = true;
            ApplyLightVisuals(force: true);
        }

        public void SpawnOnEdge(
            RoadGraphEdge edge,
            float startOffsetMeters,
            Transform playerBus,
            List<TrafficVehicleAI> peers,
            BusInputProvider busInput = null)
        {
            _currentEdge = edge;
            _edgeProgressMeters = Mathf.Clamp(startOffsetMeters, 0f, Mathf.Max(0f, edge.Length - 1f));
            _playerBus = playerBus;
            _busInput = busInput;
            _activePeers = peers;
            _currentSpeedMps = edge.SpeedLimitMps * 0.65f;
            _hornYieldTimer = 0f;
            _hornYieldOffset = 0f;
            _hornYieldTargetOffset = 0f;
            _isYieldingToHorn = false;
            _nextEdge = ChooseNextEdge(edge);
            _lightsDirty = true;

            Vector3 pos = GetLanePosition(edge, _edgeProgressMeters, 0f);
            transform.position = pos;
            if (edge.Direction.sqrMagnitude > 0.001f)
                transform.rotation = Quaternion.LookRotation(edge.Direction, Vector3.up);
        }

        private void Update()
        {
            if (_currentEdge == null) return;

            float dt = Time.deltaTime;
            float targetSpeed = _currentEdge.SpeedLimitMps;

            // 0. Check player bus horn yielding rule (give way on broad roads only!)
            UpdateHornYield(dt);
            if (_isYieldingToHorn)
            {
                targetSpeed = Mathf.Min(targetSpeed, 5.5f);
            }

            // 1. Slow down ahead of sharp curves & activate turn indicator
            float distToEnd = Mathf.Max(0f, _currentEdge.Length - _edgeProgressMeters);
            _leftIndActive = false;
            _rightIndActive = false;

            if (_nextEdge != null)
            {
                float dot = Vector3.Dot(_currentEdge.Direction, _nextEdge.Direction);
                if (dot < 0.85f && distToEnd < 35f)
                {
                    float crossY = Vector3.Cross(_currentEdge.Direction, _nextEdge.Direction).y;
                    if (crossY > 0.05f) _rightIndActive = true;
                    else if (crossY < -0.05f) _leftIndActive = true;

                    if (distToEnd < 26f)
                    {
                        float curveSpeed = Mathf.Lerp(5.5f, _currentEdge.SpeedLimitMps, Mathf.InverseLerp(-0.2f, 0.85f, dot));
                        targetSpeed = Mathf.Min(targetSpeed, curveSpeed);
                    }
                }
            }

            // Indicate toward outer curb while pulling aside for the player bus horn
            if (_isYieldingToHorn)
            {
                if (GameSettings.Current.rightHandTraffic) _rightIndActive = true;
                else _leftIndActive = true;
            }

            // 2. Stop strictly at red/yellow traffic signals or yield briefly at busy junctions
            if (_currentEdge.To != null)
            {
                if (_currentEdge.To.Signal != null)
                {
                    SignalLightColor sig = _currentEdge.To.Signal.GetStateForDirection(_currentEdge.Direction);
                    if (sig != SignalLightColor.Green && distToEnd < 24f && distToEnd > 2.0f)
                    {
                        float stopScale = Mathf.Clamp01((distToEnd - 5.5f) / 15f);
                        targetSpeed = Mathf.Min(targetSpeed, targetSpeed * stopScale);
                        if (distToEnd < 6.8f) targetSpeed = 0f;
                    }
                }
                else if (_currentEdge.To.IsJunction && distToEnd < 11f && distToEnd > 2f)
                {
                    targetSpeed = Mathf.Min(targetSpeed, 6.5f);
                }
            }

            // 3. Safe distance ahead (check active AI peers + player bus + physical walls/barricades)
            _wallCheckTimer -= dt;
            if (_wallCheckTimer <= 0f)
            {
                _wallCheckTimer = 0.16f;
                _wallBlockedAhead = CheckPhysicalWallAhead();
            }

            float minClearGap = _wallBlockedAhead ? 0f : ComputeForwardObstacleGap();
            float desiredGap = VehicleLength * 0.5f + 4.2f + _currentSpeedMps * 1.2f;
            if (minClearGap < desiredGap)
            {
                float gapFactor = Mathf.Clamp01((minClearGap - (VehicleLength * 0.5f + 3.0f)) / Mathf.Max(1f, desiredGap));
                targetSpeed = Mathf.Min(targetSpeed, targetSpeed * gapFactor);
                if (minClearGap <= VehicleLength * 0.5f + 3.2f || _wallBlockedAhead) targetSpeed = 0f;
            }

            // Smooth acceleration / braking
            _braking = (_currentSpeedMps > targetSpeed + 0.6f) || (_currentSpeedMps < 0.5f);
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
                    // Never drive wrong-way against a one-way street; despawn cleanly at true one-way dead ends
                    if (_currentEdge.IsOneWay)
                    {
                        gameObject.SetActive(false);
                        return;
                    }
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

            Vector3 targetPos = GetLanePosition(_currentEdge, _edgeProgressMeters, _hornYieldOffset);
            transform.position = Vector3.Lerp(transform.position, targetPos, Mathf.Clamp01(dt * 12f));

            if (_currentEdge.Direction.sqrMagnitude > 0.001f)
            {
                Quaternion targetRot = Quaternion.LookRotation(_currentEdge.Direction, Vector3.up);
                transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, Mathf.Clamp01(dt * 8f));
            }

            // Update headlights, brake lights & blinking turn indicators
            _headlightsOn = EnvironmentManager.CurrentNightFactor > 0.28f;
            ApplyLightVisuals(force: false);
        }

        private void UpdateHornYield(float dt)
        {
            float sideSign = GameSettings.Current.rightHandTraffic ? 1f : -1f;
            bool roadIsBroad = _currentEdge.RoadWidth >= BroadRoadWidthThreshold;

            if (_busInput != null && _busInput.HornHeld && _playerBus != null && roadIsBroad)
            {
                Vector3 toMe = transform.position - _playerBus.position;
                float fwdDist = Vector3.Dot(toMe, _currentEdge.Direction);
                float alignDot = Vector3.Dot(_playerBus.forward, _currentEdge.Direction);
                float latDist = Vector3.Cross(_currentEdge.Direction, toMe).magnitude;

                if (fwdDist > 2.0f && fwdDist < HornDetectRange && alignDot > 0.65f && latDist < _currentEdge.RoadWidth * 0.75f + 2.5f)
                {
                    _hornYieldTimer = HornYieldHoldDuration;
                }
            }

            if (_hornYieldTimer > 0f && roadIsBroad)
            {
                _hornYieldTimer -= dt;
                float baseOffset = Mathf.Min(2.2f, _currentEdge.RoadWidth * 0.24f);
                float outerOffset = Mathf.Clamp(_currentEdge.RoadWidth * 0.37f, baseOffset, _currentEdge.RoadWidth * 0.42f);
                _hornYieldTargetOffset = (outerOffset - baseOffset) * sideSign;
                _isYieldingToHorn = true;
            }
            else
            {
                _hornYieldTimer = 0f;
                _hornYieldTargetOffset = 0f;
                _isYieldingToHorn = false;
            }

            _hornYieldOffset = Mathf.MoveTowards(_hornYieldOffset, _hornYieldTargetOffset, dt * 1.4f);
        }

        private void ApplyLightVisuals(bool force)
        {
            if (_lights == null) return;
            if (_mpb == null) _mpb = new MaterialPropertyBlock();

            bool blinkOn = (Time.time % 0.72f) < 0.36f;
            bool leftBlink = _leftIndActive && blinkOn;
            bool rightBlink = _rightIndActive && blinkOn;
            bool tailRun = _headlightsOn && !_braking;

            if (force || _lightsDirty || _headlightsOn != _lastHeadState)
            {
                _lastHeadState = _headlightsOn;
                SetRendererColor(_lights.HeadlightMeshes, _headlightsOn ? HeadOnBase : HeadOffBase, _headlightsOn ? HeadOnEmit : Color.black);
                if (_lights.HeadlightBeams != null)
                {
                    for (int i = 0; i < _lights.HeadlightBeams.Length; i++)
                    {
                        if (_lights.HeadlightBeams[i] != null)
                            _lights.HeadlightBeams[i].SetActive(_headlightsOn);
                    }
                }
            }

            if (force || _lightsDirty || _braking != _lastBrakeState || tailRun != _lastRunState)
            {
                _lastBrakeState = _braking;
                _lastRunState = tailRun;
                if (_braking)
                    SetRendererColor(_lights.BrakeLightMeshes, BrakeOnBase, BrakeOnEmit);
                else if (tailRun)
                    SetRendererColor(_lights.BrakeLightMeshes, TailRunBase, TailRunEmit);
                else
                    SetRendererColor(_lights.BrakeLightMeshes, TailOffBase, Color.black);
            }

            if (force || _lightsDirty || leftBlink != _lastLeftIndState)
            {
                _lastLeftIndState = leftBlink;
                SetRendererColor(_lights.LeftIndMeshes, leftBlink ? IndOnBase : IndOffBase, leftBlink ? IndOnEmit : Color.black);
            }

            if (force || _lightsDirty || rightBlink != _lastRightIndState)
            {
                _lastRightIndState = rightBlink;
                SetRendererColor(_lights.RightIndMeshes, rightBlink ? IndOnBase : IndOffBase, rightBlink ? IndOnEmit : Color.black);
            }

            _lightsDirty = false;
        }

        private void SetRendererColor(Renderer[] renderers, Color baseCol, Color emitCol)
        {
            if (renderers == null || renderers.Length == 0) return;
            _mpb.Clear();
            _mpb.SetColor(BaseColorId, baseCol);
            _mpb.SetColor(ColorId, baseCol);
            _mpb.SetColor(EmissionColorId, emitCol);
            for (int i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] != null)
                    renderers[i].SetPropertyBlock(_mpb);
            }
        }

        private bool CheckPhysicalWallAhead()
        {
            Vector3 origin = transform.position + Vector3.up * 0.95f;
            float castRadius = Mathf.Max(0.35f, VehicleHalfWidth * 0.72f);
            float castDist = VehicleLength * 0.5f + Mathf.Max(2.8f, _currentSpeedMps * 0.65f);
            if (_ownCollider != null) _ownCollider.enabled = false;
            bool hitObstacle = Physics.SphereCast(origin, castRadius, transform.forward, out RaycastHit hit, castDist, ~0, QueryTriggerInteraction.Ignore);
            if (_ownCollider != null) _ownCollider.enabled = true;

            if (!hitObstacle) return false;
            // Ignore gently sloped road/terrain surfaces
            if (hit.normal.y > 0.65f) return false;
            return true;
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
                if (fwdDist > 0f && fwdDist < 38f)
                {
                    float latDist = Vector3.Cross(myFwd, toBus).magnitude;
                    if (latDist < VehicleHalfWidth + 1.55f)
                        bestGap = Mathf.Min(bestGap, fwdDist - 5.9f);
                }
            }

            // Check AI peers using exact combined bounding widths & lengths so vehicles never overlap
            if (_activePeers != null)
            {
                for (int i = 0; i < _activePeers.Count; i++)
                {
                    TrafficVehicleAI peer = _activePeers[i];
                    if (peer == null || peer == this || !peer.gameObject.activeInHierarchy) continue;

                    Vector3 toPeer = peer.transform.position - myPos;
                    float fwdDist = Vector3.Dot(toPeer, myFwd);
                    if (fwdDist > 0f && fwdDist < 36f)
                    {
                        float latDist = Vector3.Cross(myFwd, toPeer).magnitude;
                        if (latDist < VehicleHalfWidth + peer.VehicleHalfWidth + 0.55f)
                            bestGap = Mathf.Min(bestGap, fwdDist - peer.VehicleLength * 0.5f);
                    }
                }
            }

            return bestGap;
        }

        private static Vector3 GetLanePosition(RoadGraphEdge edge, float distAlong, float extraLateralOffset)
        {
            Vector3 center = Vector3.Lerp(edge.From.Position, edge.To.Position, Mathf.Clamp01(distAlong / Mathf.Max(0.1f, edge.Length)));
            Vector3 right = Vector3.Cross(Vector3.up, edge.Direction).normalized;
            float sideSign = GameSettings.Current.rightHandTraffic ? 1f : -1f;
            float laneOffset = Mathf.Min(2.2f, edge.RoadWidth * 0.24f) * sideSign + extraLateralOffset;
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
