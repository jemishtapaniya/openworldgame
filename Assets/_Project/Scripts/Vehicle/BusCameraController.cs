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
        private float _freeYaw = 25f;
        private float _freePitch = 18f;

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
        }

        private void HandleLookInput()
        {
            if (_mode == BusCameraMode.ChaseView) return;

            // Touch drag (only when not interacting with UI controls)
            if (Input.touchCount == 1)
            {
                Touch t = Input.GetTouch(0);
                if (t.phase == TouchPhase.Moved && (EventSystem.current == null || !EventSystem.current.IsPointerOverGameObject(t.fingerId)))
                {
                    ApplyLookDelta(t.deltaPosition.x * 0.25f, t.deltaPosition.y * 0.20f);
                }
            }
            else if (Input.touchCount == 2 && _mode == BusCameraMode.FreeView)
            {
                Touch t0 = Input.GetTouch(0);
                Touch t1 = Input.GetTouch(1);
                float prevDist = ((t0.position - t0.deltaPosition) - (t1.position - t1.deltaPosition)).magnitude;
                float currDist = (t0.position - t1.position).magnitude;
                freeDistance = Mathf.Clamp(freeDistance - (currDist - prevDist) * 0.03f, freeMinDist, freeMaxDist);
            }
            else if (Input.GetMouseButton(1))
            {
                ApplyLookDelta(Input.GetAxis("Mouse X") * 3.2f, Input.GetAxis("Mouse Y") * 2.5f);
            }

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
            if (_cam != null) _cam.fieldOfView = Mathf.Lerp(_cam.fieldOfView, 68f, Time.deltaTime * 6f);
        }

        private void UpdateChaseView()
        {
            Vector3 flatForward = targetBus.forward;
            flatForward.y = 0f;
            if (flatForward.sqrMagnitude < 0.01f) flatForward = Vector3.forward;
            flatForward.Normalize();

            Vector3 desiredPos = targetBus.position - flatForward * chaseDistance + Vector3.up * chaseHeight;
            transform.position = Vector3.Lerp(transform.position, desiredPos, Time.deltaTime * chaseFollowDamping);

            Vector3 lookTarget = targetBus.position + Vector3.up * 2.1f + flatForward * 3.5f;
            Quaternion desiredRot = Quaternion.LookRotation(lookTarget - transform.position, Vector3.up);
            transform.rotation = Quaternion.Slerp(transform.rotation, desiredRot, Time.deltaTime * (chaseFollowDamping + 2f));

            if (_cam != null && busController != null)
            {
                float targetFov = Mathf.Lerp(58f, 72f, Mathf.Clamp01(busController.SpeedKmh / 90f));
                _cam.fieldOfView = Mathf.Lerp(_cam.fieldOfView, targetFov, Time.deltaTime * 4f);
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
