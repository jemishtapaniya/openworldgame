using UnityEngine;

namespace BusGame.Vehicle
{
    /// <summary>
    /// Simulates a physical anti-roll / stabilizer bar between left and right WheelColliders
    /// on an axle, producing realistic body roll resistance and lateral weight transfer.
    /// </summary>
    public class AntiRollBar : MonoBehaviour
    {
        [SerializeField] private WheelCollider leftWheel;
        [SerializeField] private WheelCollider rightWheel;
        [SerializeField] private float antiRollStiffness = 28000f;

        private Rigidbody _rb;

        public void Configure(WheelCollider left, WheelCollider right, float stiffness = 28000f)
        {
            leftWheel = left;
            rightWheel = right;
            antiRollStiffness = stiffness;
        }

        private void Awake()
        {
            _rb = GetComponentInParent<Rigidbody>();
        }

        private void FixedUpdate()
        {
            if (_rb == null || leftWheel == null || rightWheel == null) return;

            float travelL = 1.0f;
            float travelR = 1.0f;

            bool groundedL = leftWheel.GetGroundHit(out WheelHit hitL);
            if (groundedL)
            {
                travelL = (-leftWheel.transform.InverseTransformPoint(hitL.point).y - leftWheel.radius) / leftWheel.suspensionDistance;
            }

            bool groundedR = rightWheel.GetGroundHit(out WheelHit hitR);
            if (groundedR)
            {
                travelR = (-rightWheel.transform.InverseTransformPoint(hitR.point).y - rightWheel.radius) / rightWheel.suspensionDistance;
            }

            float antiRollForce = (travelL - travelR) * antiRollStiffness;

            if (groundedL)
                _rb.AddForceAtPosition(leftWheel.transform.up * -antiRollForce, leftWheel.transform.position);
            if (groundedR)
                _rb.AddForceAtPosition(rightWheel.transform.up * antiRollForce, rightWheel.transform.position);
        }
    }
}
