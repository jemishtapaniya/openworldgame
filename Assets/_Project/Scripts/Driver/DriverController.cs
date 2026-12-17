using BusGame.Vehicle;
using UnityEngine;

namespace BusGame.Driver
{
    public struct DriverSkeletonRefs
    {
        public Transform Root;
        public Transform Chest;
        public Transform Head;
        public Transform LeftEyelid;
        public Transform RightEyelid;
        public Transform LeftUpperArm;
        public Transform LeftForearm;
        public Transform LeftHand;
        public Transform RightUpperArm;
        public Transform RightForearm;
        public Transform RightHand;
    }

    /// <summary>
    /// Drives the visible cab driver animations:
    /// - Two-bone IK (or Humanoid Animator IK) keeping both hands locked to the rotating steering wheel rim
    /// - Smooth head look into turns and reverse look
    /// - Sinusoidal chest breathing and natural periodic eye blinking
    /// </summary>
    public class DriverController : MonoBehaviour
    {
        [SerializeField] private BusController busController;
        [SerializeField] private Transform steeringWheel;
        [SerializeField] private Animator humanoidAnimator;

        private DriverSkeletonRefs _rig;
        private Transform _leftGripTarget;
        private Transform _rightGripTarget;

        private Vector3 _chestBaseScale;
        private Vector3 _chestBaseLocalPos;
        private float _headYaw;
        private float _headPitch;
        private float _blinkTimer;
        private float _nextBlinkInterval = 3.5f;
        private float _blinkCloseAmount;

        public void Initialize(BusController bus, Transform wheelTransform, DriverSkeletonRefs skeleton)
        {
            busController = bus;
            steeringWheel = wheelTransform;
            _rig = skeleton;

            if (_rig.Chest != null)
            {
                _chestBaseScale = _rig.Chest.localScale;
                _chestBaseLocalPos = _rig.Chest.localPosition;
            }

            CreateGripAnchorsOnWheel();
        }

        private void CreateGripAnchorsOnWheel()
        {
            if (steeringWheel == null) return;

            var leftGo = new GameObject("DriverLeftGripTarget");
            leftGo.transform.SetParent(steeringWheel, false);
            leftGo.transform.localPosition = new Vector3(-0.21f, 0.03f, -0.04f);
            _leftGripTarget = leftGo.transform;

            var rightGo = new GameObject("DriverRightGripTarget");
            rightGo.transform.SetParent(steeringWheel, false);
            rightGo.transform.localPosition = new Vector3(0.21f, 0.03f, -0.04f);
            _rightGripTarget = rightGo.transform;
        }

        private void LateUpdate()
        {
            UpdateBreathing();
            UpdateBlink();
            UpdateHeadLook();

            if (humanoidAnimator == null)
            {
                UpdateProceduralArmIK();
            }
        }

        private void OnAnimatorIK(int layerIndex)
        {
            if (humanoidAnimator == null) return;

            if (_leftGripTarget != null)
            {
                humanoidAnimator.SetIKPositionWeight(AvatarIKGoal.LeftHand, 1f);
                humanoidAnimator.SetIKRotationWeight(AvatarIKGoal.LeftHand, 1f);
                humanoidAnimator.SetIKPosition(AvatarIKGoal.LeftHand, _leftGripTarget.position);
                humanoidAnimator.SetIKRotation(AvatarIKGoal.LeftHand, _leftGripTarget.rotation);
            }

            if (_rightGripTarget != null)
            {
                humanoidAnimator.SetIKPositionWeight(AvatarIKGoal.RightHand, 1f);
                humanoidAnimator.SetIKRotationWeight(AvatarIKGoal.RightHand, 1f);
                humanoidAnimator.SetIKPosition(AvatarIKGoal.RightHand, _rightGripTarget.position);
                humanoidAnimator.SetIKRotation(AvatarIKGoal.RightHand, _rightGripTarget.rotation);
            }

            if (busController != null)
            {
                Vector3 lookDir = transform.forward * 10f + transform.right * (busController.NormalizedSteer * 4.5f);
                humanoidAnimator.SetLookAtWeight(0.75f, 0.15f, 0.85f);
                humanoidAnimator.SetLookAtPosition(transform.position + Vector3.up * 1.4f + lookDir);
            }
        }

        private void UpdateBreathing()
        {
            if (_rig.Chest == null) return;
            float breath = Mathf.Sin(Time.time * 1.65f);
            _rig.Chest.localScale = _chestBaseScale + new Vector3(0.014f, 0.008f, 0.018f) * breath;
            _rig.Chest.localPosition = _chestBaseLocalPos + new Vector3(0f, 0.005f * breath, 0f);
        }

        private void UpdateBlink()
        {
            _blinkTimer += Time.deltaTime;
            if (_blinkTimer >= _nextBlinkInterval)
            {
                float phase = (_blinkTimer - _nextBlinkInterval) / 0.16f;
                if (phase <= 1f)
                {
                    _blinkCloseAmount = Mathf.Sin(phase * Mathf.PI);
                }
                else
                {
                    _blinkCloseAmount = 0f;
                    _blinkTimer = 0f;
                    _nextBlinkInterval = Random.Range(2.8f, 5.4f);
                }
            }

            float lidY = Mathf.Lerp(0.01f, 0.042f, _blinkCloseAmount);
            if (_rig.LeftEyelid != null)
                _rig.LeftEyelid.localScale = new Vector3(0.036f, lidY, 0.02f);
            if (_rig.RightEyelid != null)
                _rig.RightEyelid.localScale = new Vector3(0.036f, lidY, 0.02f);
        }

        private void UpdateHeadLook()
        {
            if (_rig.Head == null) return;

            float targetYaw = 0f;
            float targetPitch = 2f;

            if (busController != null)
            {
                targetYaw = busController.NormalizedSteer * 24f;
                if (busController.CurrentDriveMode == DriveMode.Reverse)
                {
                    targetYaw = -38f; // Glance toward driver side mirror while reversing
                    targetPitch = 4f;
                }
            }

            // Subtle idle micro-movement
            targetYaw += Mathf.Sin(Time.time * 0.7f) * 2.0f;

            _headYaw = Mathf.Lerp(_headYaw, targetYaw, Time.deltaTime * 5.5f);
            _headPitch = Mathf.Lerp(_headPitch, targetPitch, Time.deltaTime * 5.5f);
            _rig.Head.localRotation = Quaternion.Euler(_headPitch, _headYaw, -_headYaw * 0.12f);
        }

        private void UpdateProceduralArmIK()
        {
            if (_leftGripTarget != null && _rig.LeftUpperArm != null && _rig.LeftForearm != null && _rig.LeftHand != null)
            {
                SolveTwoBoneIK(
                    _rig.LeftUpperArm, _rig.LeftForearm, _rig.LeftHand,
                    _leftGripTarget.position,
                    poleHint: transform.position - transform.right * 0.55f - transform.up * 0.15f);
            }

            if (_rightGripTarget != null && _rig.RightUpperArm != null && _rig.RightForearm != null && _rig.RightHand != null)
            {
                SolveTwoBoneIK(
                    _rig.RightUpperArm, _rig.RightForearm, _rig.RightHand,
                    _rightGripTarget.position,
                    poleHint: transform.position + transform.right * 0.55f - transform.up * 0.15f);
            }
        }

        private static void SolveTwoBoneIK(
            Transform upper, Transform lower, Transform tip,
            Vector3 targetPos, Vector3 poleHint)
        {
            float upperLen = 0.28f;
            float lowerLen = 0.26f;

            Vector3 rootPos = upper.position;
            Vector3 toTarget = targetPos - rootPos;
            float dist = Mathf.Clamp(toTarget.magnitude, 0.08f, upperLen + lowerLen - 0.01f);
            Vector3 dir = toTarget.normalized;

            Vector3 bendPlaneNormal = Vector3.Cross(dir, (poleHint - rootPos).normalized);
            if (bendPlaneNormal.sqrMagnitude < 1e-4f)
                bendPlaneNormal = Vector3.up;
            bendPlaneNormal.Normalize();

            Vector3 bendOut = Vector3.Cross(bendPlaneNormal, dir).normalized;

            float cosAngle = Mathf.Clamp(
                (upperLen * upperLen + dist * dist - lowerLen * lowerLen) / (2f * upperLen * dist),
                -0.99f, 0.99f);
            float sinAngle = Mathf.Sqrt(Mathf.Max(0f, 1f - cosAngle * cosAngle));

            Vector3 elbowPos = rootPos + dir * (upperLen * cosAngle) + bendOut * (upperLen * sinAngle);

            upper.rotation = Quaternion.LookRotation((elbowPos - rootPos).normalized, bendPlaneNormal) * Quaternion.Euler(90f, 0f, 0f);
            lower.position = elbowPos;
            lower.rotation = Quaternion.LookRotation((targetPos - elbowPos).normalized, bendPlaneNormal) * Quaternion.Euler(90f, 0f, 0f);
            tip.position = targetPos;
        }
    }
}
