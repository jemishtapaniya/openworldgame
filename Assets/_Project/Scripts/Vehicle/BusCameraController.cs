using UnityEngine;
using UnityEngine.EventSystems;

namespace BusGame.Vehicle
{
    public enum BusCameraMode
    {
        ChaseView = 0,
        CabinView = 1,
        FreeView = 2
    }

    /// <summary>
    /// Multi-mode bus camera supporting Cabin (first-person driver seat), Chase (third-person spring follow),
    /// and Free (orbit/pinch-zoom) views.
    /// </summary>
    public class BusCameraController : MonoBehaviour
    {
        [SerializeField] private Transform targetBus;
        [SerializeField] private Transform cabinCameraAnchor;
        [SerializeField] private BusController busController;

        [Header("Chase Camera")]
        [SerializeField] private float chaseDistance = 12.5f;
        [SerializeField] private float chaseHeight = 4.2f;
        [SerializeField] private float chaseFollowDamping = 6.5f;

        [Header("Free Orbit Camera")]
        [SerializeField] private float freeDistance = 14f;
        [SerializeField] private float freeMinDist = 6f;
        [SerializeField] private float freeMaxDist = 30f;

        private Camera _cam;
        private BusInputProvider _input;
        private BusCameraMode _mode = BusCameraMode.ChaseView;

        private float _cabinYaw;
        private float _cabinPitch;
        private float _chaseYawOffset;
        private float _chasePitchOffset;
        private float _chaseIdleTimer;
        private float _freeYaw = 25f;
        private float _freePitch = 18f;
        private Vector3 _chaseVelRef;
        private float _shakeIntensity;

        public void AddImpactShake(float amount)
        {
            _shakeIntensity = Mathf.Clamp01(Mathf.Max(_shakeIntensity, amount));
        }

        public BusCameraMode CurrentMode => _mode;

        public void Bind(Transform bus, Transform cabinAnchor, BusController controller, BusInputProvider input)
        {
            targetBus = bus;
            cabinCameraAnchor = cabinAnchor;
            busController = controller;
            _input = input;
            if (_input != null)
            {
                _input.OnCameraCyclePressed -= CycleCameraMode;
                _input.OnCameraCyclePressed += CycleCameraMode;
            }
        }

        private void Awake()
        {
            _cam = GetComponent<Camera>();
            if (_cam == null) _cam = Camera.main;
        }

        private void OnDestroy()
        {
            if (_input != null) _input.OnCameraCyclePressed -= CycleCameraMode;
        }

        public void CycleCameraMode()
        {
            _mode = (BusCameraMode)(((int)_mode + 1) % 3);
            _cabinYaw = 0f;
            _cabinPitch = 4f;
        }

        public void SetCameraMode(BusCameraMode mode)
        {
            _mode = mode;
        }

        public void SnapBehindTarget()
        {
            if (targetBus == null) return;
            Vector3 flatForward = targetBus.forward;
            flatForward.y = 0f;
            if (flatForward.sqrMagnitude < 0.01f) flatForward = Vector3.forward;
            flatForward.Normalize();

            transform.position = targetBus.position - flatForward * chaseDistance + Vector3.up * chaseHeight;
            Vector3 lookTarget = targetBus.position + Vector3.up * 2.1f + flatForward * 4.0f;
            transform.rotation = Quaternion.LookRotation(lookTarget - transform.position, Vector3.up);
        }

        private void LateUpdate()
        {
            if (targetBus == null) return;

            HandleLookInput();

            switch (_mode)
            {
                case BusCameraMode.CabinView:
                    UpdateCabinView();
                    break;
                case BusCameraMode.ChaseView:
                    UpdateChaseView();
                    break;
                case BusCameraMode.FreeView:
                    UpdateFreeView();
                    break;
            }

            if (_shakeIntensity > 0.005f)
            {
                transform.position += Random.insideUnitSphere * (_shakeIntensity * 0.35f);
                _shakeIntensity = Mathf.MoveTowards(_shakeIntensity, 0f, Time.deltaTime * 2.8f);
            }
        }

        private void HandleLookInput()
        {
            // Ignore touches in the lower HUD pedal/steering zone and right-side button zone
            bool didDrag = false;

            if (Input.touchCount == 1)
            {
                Touch t = Input.GetTouch(0);
                float nx = t.position.x / Mathf.Max(1f, Screen.width);
                float ny = t.position.y / Mathf.Max(1f, Screen.height);
                bool inSafeLookZone = (ny > 0.34f && ny < 0.88f && nx > 0.18f && nx < 0.80f);
                if (t.phase == TouchPhase.Moved && inSafeLookZone)
                {
                    ApplyLookDelta(t.deltaPosition.x * 0.28f, t.deltaPosition.y * 0.22f);
                    didDrag = true;
                }
            }
            else if (Input.touchCount == 2)
            {
                Touch t0 = Input.GetTouch(0);
                Touch t1 = Input.GetTouch(1);
                float prevDist = ((t0.position - t0.deltaPosition) - (t1.position - t1.deltaPosition)).magnitude;
                float currDist = (t0.position - t1.position).magnitude;
                freeDistance = Mathf.Clamp(freeDistance - (currDist - prevDist) * 0.03f, freeMinDist, freeMaxDist);
                chaseDistance = Mathf.Clamp(chaseDistance - (currDist - prevDist) * 0.02f, 8f, 22f);
            }
            else if (Input.GetMouseButton(1))
            {
                ApplyLookDelta(Input.GetAxis("Mouse X") * 3.2f, Input.GetAxis("Mouse Y") * 2.5f);
                didDrag = true;
            }

            if (didDrag) _chaseIdleTimer = 0f;
            else _chaseIdleTimer += Time.deltaTime;

            if (_mode == BusCameraMode.FreeView)
            {
                float scroll = Input.GetAxis("Mouse ScrollWheel");
                if (Mathf.Abs(scroll) > 0.001f)
                {
                    freeDistance = Mathf.Clamp(freeDistance - scroll * 10f, freeMinDist, freeMaxDist);
                }
            }
        }

        private void ApplyLookDelta(float dx, float dy)
        {
            if (_mode == BusCameraMode.CabinView)
            {
                _cabinYaw = Mathf.Clamp(_cabinYaw + dx, -85f, 85f);
                _cabinPitch = Mathf.Clamp(_cabinPitch - dy, -30f, 35f);
            }
            else if (_mode == BusCameraMode.ChaseView)
            {
                _chaseYawOffset += dx;
                _chasePitchOffset = Mathf.Clamp(_chasePitchOffset - dy, -10f, 38f);
            }
            else if (_mode == BusCameraMode.FreeView)
            {
                _freeYaw += dx;
                _freePitch = Mathf.Clamp(_freePitch - dy, 5f, 70f);
            }
        }

        private void UpdateCabinView()
        {
            if (cabinCameraAnchor != null)
            {
                transform.position = cabinCameraAnchor.position;
                float steerLook = busController != null ? busController.NormalizedSteer * 10f : 0f;
                Quaternion lookRot = Quaternion.Euler(_cabinPitch, _cabinYaw + steerLook, 0f);
                transform.rotation = cabinCameraAnchor.rotation * lookRot;
            }
            if (_cam != null)
            {
                _cam.nearClipPlane = 0.08f;
                _cam.fieldOfView = Mathf.Lerp(_cam.fieldOfView, 72f, Time.deltaTime * 6f);
            }
        }

        private void UpdateChaseView()
        {
            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            if (_chaseIdleTimer > 3.2f)
            {
                float recenterBlend = 1f - Mathf.Exp(-3.0f * dt);
                _chaseYawOffset = Mathf.Lerp(_chaseYawOffset, 0f, recenterBlend);
                _chasePitchOffset = Mathf.Lerp(_chasePitchOffset, 0f, recenterBlend);
            }

            Vector3 flatForward = targetBus.forward;
            flatForward.y = 0f;
            if (flatForward.sqrMagnitude < 0.01f) flatForward = Vector3.forward;
            flatForward.Normalize();

            Quaternion orbit = Quaternion.Euler(_chasePitchOffset, _chaseYawOffset, 0f);
            Vector3 desiredDir = orbit * flatForward;
            Vector3 desiredPos = targetBus.position - desiredDir * chaseDistance + Vector3.up * chaseHeight;
            transform.position = Vector3.SmoothDamp(transform.position, desiredPos, ref _chaseVelRef, 0.14f, Mathf.Infinity, dt);

            Vector3 lookTarget = targetBus.position + Vector3.up * 2.1f + desiredDir * 3.5f;
            Quaternion desiredRot = Quaternion.LookRotation(lookTarget - transform.position, Vector3.up);
            float rotBlend = 1f - Mathf.Exp(-10.0f * dt);
            transform.rotation = Quaternion.Slerp(transform.rotation, desiredRot, rotBlend);

            if (_cam != null && busController != null)
            {
                float targetFov = Mathf.Lerp(58f, 70f, Mathf.Clamp01(busController.SpeedKmh / 90f));
                _cam.fieldOfView = Mathf.Lerp(_cam.fieldOfView, targetFov, 1f - Mathf.Exp(-5.0f * dt));
            }
        }

        private void UpdateFreeView()
        {
            Quaternion orbit = Quaternion.Euler(_freePitch, targetBus.eulerAngles.y + _freeYaw, 0f);
            Vector3 pivot = targetBus.position + Vector3.up * 1.8f;
            Vector3 desiredPos = pivot - orbit * Vector3.forward * freeDistance;

            transform.position = desiredPos;
            transform.LookAt(pivot);
            if (_cam != null) _cam.fieldOfView = Mathf.Lerp(_cam.fieldOfView, 60f, Time.deltaTime * 6f);
        }
    }
}
