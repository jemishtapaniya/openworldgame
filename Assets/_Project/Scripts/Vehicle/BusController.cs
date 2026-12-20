using System;
using BusGame.Utils;
using UnityEngine;

namespace BusGame.Vehicle
{
    public enum DriveMode
    {
        Reverse = -1,
        Neutral = 0,
        Drive = 1
    }

    /// <summary>
    /// Realistic 12,000 kg city bus physics controller using WheelColliders,
    /// low center of mass, engine torque curve, 6-speed automatic gearbox,
    /// speed-sensitive Ackermann steering, service/handbrake, and fuel simulation.
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public class BusController : MonoBehaviour
    {
        [Header("Chassis & Mass")]
        [SerializeField] private float vehicleMassKg = 12000f;
        [SerializeField] private Vector3 centerOfMassOffset = new Vector3(0f, -0.45f, 0.25f);
        [SerializeField] private float aeroDragCoeff = 0.65f;

        [Header("Wheel Colliders & Visual Meshes")]
        [SerializeField] private WheelCollider frontLeftCollider;
        [SerializeField] private WheelCollider frontRightCollider;
        [SerializeField] private WheelCollider rearLeftCollider;
        [SerializeField] private WheelCollider rearRightCollider;

        [SerializeField] private Transform frontLeftVisual;
        [SerializeField] private Transform frontRightVisual;
        [SerializeField] private Transform rearLeftVisual;
        [SerializeField] private Transform rearRightVisual;
        [SerializeField] private Transform steeringWheelVisual;

        [Header("Engine & Automatic Gearbox")]
        [SerializeField] private float idleRpm = 650f;
        [SerializeField] private float maxRpm = 2400f;
        [SerializeField] private float peakEngineTorqueNm = 1250f;
        [SerializeField] private float finalDriveRatio = 4.63f;
        [SerializeField] private float[] forwardGearRatios = { 3.49f, 1.86f, 1.41f, 1.00f, 0.75f, 0.62f };
        [SerializeField] private float reverseGearRatio = 4.60f;
        [SerializeField] private AnimationCurve engineTorqueCurve = new AnimationCurve(
            new Keyframe(0f, 0.45f),
            new Keyframe(0.35f, 0.85f),
            new Keyframe(0.55f, 1.00f),
            new Keyframe(0.82f, 0.90f),
            new Keyframe(1.00f, 0.55f));

        [Header("Steering & Brakes")]
        [SerializeField] private float maxLowSpeedSteerAngle = 42f;
        [SerializeField] private float minHighSpeedSteerAngle = 14f;
        [SerializeField] private float steerResponseSpeed = 5.5f;
        [SerializeField] private float maxBrakeTorqueNm = 22000f;
        [SerializeField] private float handbrakeTorqueNm = 32000f;
        [SerializeField] private float maxSpeedKmh = 95f;

        [Header("Fuel")]
        [SerializeField] private float fuelCapacityLiters = 260f;
        [SerializeField] private float currentFuelLiters = 240f;

        private Rigidbody _rb;
        private BusInputProvider _input;
        private BusLightsAndDoors _lights;

        private float _currentSteerAngle;
        private float _engineRpm;
        private int _currentForwardGear = 1; // 1..6
        private DriveMode _driveMode = DriveMode.Drive;
        private float _shiftCooldown;

        public float SpeedMps { get; private set; }
        public float SpeedKmh => SpeedMps * 3.6f;
        public float SignedForwardSpeedMps { get; private set; }
        public float EngineRpm => _engineRpm;
        public float NormalizedRpm => Mathf.Clamp01((_engineRpm - idleRpm) / Mathf.Max(1f, maxRpm - idleRpm));
        public DriveMode CurrentDriveMode => _driveMode;
        public int CurrentForwardGear => _currentForwardGear;
        public float NormalizedSteer => _currentSteerAngle / Mathf.Max(1f, maxLowSpeedSteerAngle);
        public float FuelNormalized => Mathf.Clamp01(currentFuelLiters / Mathf.Max(1f, fuelCapacityLiters));
        public bool IsBraking { get; private set; }
        public bool IsHandbrakeOn => _input != null && _input.HandbrakeActive;
        public string GearDisplayString =>
            _driveMode == DriveMode.Neutral ? "N" :
            (_driveMode == DriveMode.Reverse ? "R" : $"D{_currentForwardGear}");

        public event Action<DriveMode, int> OnGearChanged;

        public void BindParts(
            WheelCollider flCol, WheelCollider frCol, WheelCollider rlCol, WheelCollider rrCol,
            Transform flVis, Transform frVis, Transform rlVis, Transform rrVis,
            Transform steerWheel, BusInputProvider input, BusLightsAndDoors lights)
        {
            frontLeftCollider = flCol;
            frontRightCollider = frCol;
            rearLeftCollider = rlCol;
            rearRightCollider = rrCol;
            frontLeftVisual = flVis;
            frontRightVisual = frVis;
            rearLeftVisual = rlVis;
            rearRightVisual = rrVis;
            steeringWheelVisual = steerWheel;
            _input = input;
            _lights = lights;
            HookInputEvents();
        }

        private void Awake()
        {
            _rb = GetComponent<Rigidbody>();
            _rb.mass = vehicleMassKg;
            _rb.centerOfMass = centerOfMassOffset;
            _rb.interpolation = RigidbodyInterpolation.Interpolate;
            UnityCompat.SetDrag(_rb, 0.04f, 0.15f);

            if (_input == null) _input = GetComponent<BusInputProvider>();
            if (_lights == null) _lights = GetComponent<BusLightsAndDoors>();
            HookInputEvents();
        }

        private void OnDestroy()
        {
            UnhookInputEvents();
        }

        private void HookInputEvents()
        {
            if (_input == null) return;
            UnhookInputEvents();
            _input.OnGearCyclePressed += CycleDriveMode;
            _input.OnGearSelectRequested += SetDriveModeInt;
        }

        private void UnhookInputEvents()
        {
            if (_input == null) return;
            _input.OnGearCyclePressed -= CycleDriveMode;
            _input.OnGearSelectRequested -= SetDriveModeInt;
        }

        public void CycleDriveMode()
        {
            DriveMode next = _driveMode == DriveMode.Drive
                ? DriveMode.Neutral
                : (_driveMode == DriveMode.Neutral ? DriveMode.Reverse : DriveMode.Drive);
            SetDriveMode(next);
        }

        public void SetDriveModeInt(int mode)
        {
            SetDriveMode((DriveMode)Mathf.Clamp(mode, -1, 1));
        }

        public void SetDriveMode(DriveMode mode)
        {
            if (_driveMode == mode) return;
            _driveMode = mode;
            if (mode == DriveMode.Drive) _currentForwardGear = 1;
            OnGearChanged?.Invoke(_driveMode, _currentForwardGear);
        }

        public void RefillFuel()
        {
            currentFuelLiters = fuelCapacityLiters;
        }

        public void SetFrozen(bool frozen)
        {
            if (_rb == null) _rb = GetComponent<Rigidbody>();
            if (_rb == null) return;
            if (!frozen)
            {
                _rb.isKinematic = false;
                UnityCompat.SetVelocity(_rb, Vector3.zero);
                _rb.angularVelocity = Vector3.zero;
            }
            else
            {
                if (!_rb.isKinematic)
                {
                    UnityCompat.SetVelocity(_rb, Vector3.zero);
                    _rb.angularVelocity = Vector3.zero;
                }
                _rb.isKinematic = true;
            }
        }

        public void ResetPhysicsAt(Vector3 pos, Quaternion rot)
        {
            if (_rb == null) _rb = GetComponent<Rigidbody>();
            if (_rb != null && !_rb.isKinematic)
            {
                UnityCompat.SetVelocity(_rb, Vector3.zero);
                _rb.angularVelocity = Vector3.zero;
            }
            transform.SetPositionAndRotation(pos, rot);
            _currentSteerAngle = 0f;
            _engineRpm = idleRpm;
        }

        private void FixedUpdate()
        {
            if (frontLeftCollider == null || _rb == null) return;

            Vector3 vel = UnityCompat.GetVelocity(_rb);
            SpeedMps = vel.magnitude;
            SignedForwardSpeedMps = Vector3.Dot(vel, transform.forward);

            float steerIn = _input != null ? _input.SteerInput : 0f;
            float throttleIn = _input != null ? _input.ThrottleInput : 0f;
            float brakeIn = _input != null ? _input.BrakeInput : 0f;
            bool handbrake = _input != null && _input.HandbrakeActive;

            // 1. Speed-sensitive Ackermann steering
            float speedFactor = Mathf.Clamp01(SpeedKmh / 85f);
            float maxSteer = Mathf.Lerp(maxLowSpeedSteerAngle, minHighSpeedSteerAngle, speedFactor);
            float targetSteer = steerIn * maxSteer;
            _currentSteerAngle = Mathf.MoveTowards(_currentSteerAngle, targetSteer, steerResponseSpeed * Time.fixedDeltaTime * 25f);

            // Inner wheel turns slightly sharper than outer wheel (Ackermann approximation)
            float innerBoost = 1.12f;
            frontLeftCollider.steerAngle = _currentSteerAngle < 0f ? _currentSteerAngle * innerBoost : _currentSteerAngle;
            frontRightCollider.steerAngle = _currentSteerAngle > 0f ? _currentSteerAngle * innerBoost : _currentSteerAngle;

            // 2. Engine RPM & Automatic Gearbox
            UpdateAutomaticGearbox(throttleIn);

            // 3. Drive torque (rear-wheel drive city bus)
            float motorTorque = 0f;
            if (currentFuelLiters > 0.01f && !handbrake && _driveMode != DriveMode.Neutral)
            {
                bool overSpeed = SpeedKmh >= maxSpeedKmh;
                if (!overSpeed && throttleIn > 0.02f)
                {
                    if (_rb.IsSleeping()) _rb.WakeUp();
                    float normRpm = Mathf.Clamp01(_engineRpm / maxRpm);
                    float curveMult = engineTorqueCurve.Evaluate(normRpm);
                    float gearRatio = _driveMode == DriveMode.Reverse
                        ? -reverseGearRatio
                        : forwardGearRatios[_currentForwardGear - 1];

                    // Split torque across rear dual wheels
                    motorTorque = (peakEngineTorqueNm * curveMult * throttleIn * gearRatio * finalDriveRatio) * 0.5f;
                }
            }

            rearLeftCollider.motorTorque = motorTorque;
            rearRightCollider.motorTorque = motorTorque;

            // 4. Brakes & Handbrake
            IsBraking = brakeIn > 0.05f;
            float serviceBrake = brakeIn * maxBrakeTorqueNm;
            float frontBrake = serviceBrake * 0.48f;
            float rearBrake = Mathf.Max(serviceBrake * 0.52f, handbrake ? handbrakeTorqueNm : 0f);

            // Gentle engine braking when off throttle
            if (throttleIn < 0.02f && brakeIn < 0.02f && _driveMode != DriveMode.Neutral && SpeedMps > 1f)
            {
                rearBrake += 450f;
            }

            frontLeftCollider.brakeTorque = frontBrake;
            frontRightCollider.brakeTorque = frontBrake;
            rearLeftCollider.brakeTorque = rearBrake;
            rearRightCollider.brakeTorque = rearBrake;

            // Clean full stop when braking at very low speed (eliminates 2-3 km/h WheelCollider creep)
            if ((brakeIn > 0.08f || handbrake) && SpeedKmh < 3.8f && throttleIn < 0.05f)
            {
                Vector3 damped = Vector3.MoveTowards(vel, new Vector3(0f, vel.y, 0f), Time.fixedDeltaTime * 8.5f);
                UnityCompat.SetVelocity(_rb, damped);
                if (damped.x * damped.x + damped.z * damped.z < 0.04f)
                {
                    _rb.angularVelocity = new Vector3(0f, _rb.angularVelocity.y * 0.5f, 0f);
                }
            }

            // Crisp reverse launch: release tiny forward creep when player taps Reverse + Gas
            if (_driveMode == DriveMode.Reverse && throttleIn > 0.1f && SignedForwardSpeedMps > 0.1f && SignedForwardSpeedMps < 1.5f)
            {
                UnityCompat.SetVelocity(_rb, new Vector3(0f, vel.y, 0f));
            }

            // 5. Aerodynamic drag + subtle downforce
            if (SpeedMps > 0.5f)
            {
                Vector3 dragForce = -vel.normalized * (0.5f * 1.225f * aeroDragCoeff * 7.2f * SpeedMps * SpeedMps);
                _rb.AddForce(dragForce);
            }

            // 6. Fuel burn (auto-tops up only when explicitly refilled; gentle realistic rate ~35L/100km)
            float burnPerSec = (0.0008f + throttleIn * 0.008f) * Time.fixedDeltaTime;
            currentFuelLiters = Mathf.Max(0f, currentFuelLiters - burnPerSec);

            // 7. Update lights & visuals
            if (_lights != null)
            {
                _lights.SetBrakeLights(IsBraking || handbrake);
                _lights.SetReverseLights(_driveMode == DriveMode.Reverse);
            }

            SyncWheelVisuals();
            SyncSteeringWheelVisual();
        }

        private void UpdateAutomaticGearbox(float throttle)
        {
            if (_shiftCooldown > 0f) _shiftCooldown -= Time.fixedDeltaTime;

            float wheelRpm = Mathf.Abs((rearLeftCollider.rpm + rearRightCollider.rpm) * 0.5f);
            float gearRatio = _driveMode == DriveMode.Reverse
                ? reverseGearRatio
                : (_driveMode == DriveMode.Drive ? forwardGearRatios[_currentForwardGear - 1] : 0f);

            float targetRpm = _driveMode == DriveMode.Neutral
                ? idleRpm + throttle * (maxRpm - idleRpm) * 0.85f
                : Mathf.Max(idleRpm + throttle * 320f, wheelRpm * gearRatio * finalDriveRatio * 0.12f);

            _engineRpm = Mathf.Lerp(_engineRpm, Mathf.Clamp(targetRpm, idleRpm, maxRpm), Time.fixedDeltaTime * 7f);

            if (_driveMode == DriveMode.Drive && _shiftCooldown <= 0f)
            {
                float upshiftRpm = Mathf.Lerp(1750f, 2250f, throttle);
                float downshiftRpm = 1050f;

                if (_engineRpm > upshiftRpm && _currentForwardGear < forwardGearRatios.Length && SpeedMps > 2.5f)
                {
                    _currentForwardGear++;
                    _shiftCooldown = 0.65f;
                    OnGearChanged?.Invoke(_driveMode, _currentForwardGear);
                }
                else if (_engineRpm < downshiftRpm && _currentForwardGear > 1)
                {
                    _currentForwardGear--;
                    _shiftCooldown = 0.5f;
                    OnGearChanged?.Invoke(_driveMode, _currentForwardGear);
                }
            }
        }

        private void SyncWheelVisuals()
        {
            SyncSingleWheel(frontLeftCollider, frontLeftVisual);
            SyncSingleWheel(frontRightCollider, frontRightVisual);
            SyncSingleWheel(rearLeftCollider, rearLeftVisual);
            SyncSingleWheel(rearRightCollider, rearRightVisual);
        }

        private static void SyncSingleWheel(WheelCollider col, Transform vis)
        {
            if (col == null || vis == null) return;
            col.GetWorldPose(out Vector3 pos, out Quaternion rot);
            vis.SetPositionAndRotation(pos, rot);
        }

        private void SyncSteeringWheelVisual()
        {
            if (steeringWheelVisual == null) return;
            // City bus steering wheel turns ~540 degrees lock-to-lock
            float wheelDeg = -NormalizedSteer * 450f;
            steeringWheelVisual.localRotation = Quaternion.Euler(26f, 0f, wheelDeg);
        }
    }
}
