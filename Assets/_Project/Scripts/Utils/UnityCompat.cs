using UnityEngine;

namespace BusGame.Utils
{
    /// <summary>
    /// Compatibility helpers spanning Unity 2022 LTS and Unity 6 (6000.x) APIs.
    /// </summary>
    public static class UnityCompat
    {
        public static T FindFirstObject<T>() where T : Object
        {
#if UNITY_2023_1_OR_NEWER
            return Object.FindFirstObjectByType<T>();
#else
            return Object.FindObjectOfType<T>();
#endif
        }

        public static T[] FindAllObjects<T>() where T : Object
        {
#if UNITY_2023_1_OR_NEWER
            return Object.FindObjectsByType<T>(FindObjectsSortMode.None);
#else
            return Object.FindObjectsOfType<T>();
#endif
        }

        public static Vector3 GetVelocity(Rigidbody rb)
        {
#if UNITY_6000_0_OR_NEWER
            return rb.linearVelocity;
#else
            return rb.velocity;
#endif
        }

        public static void SetVelocity(Rigidbody rb, Vector3 value)
        {
#if UNITY_6000_0_OR_NEWER
            rb.linearVelocity = value;
#else
            rb.velocity = value;
#endif
        }

        public static void SetDrag(Rigidbody rb, float linearDrag, float angularDrag)
        {
#if UNITY_6000_0_OR_NEWER
            rb.linearDamping = linearDrag;
            rb.angularDamping = angularDrag;
#else
            rb.drag = linearDrag;
            rb.angularDrag = angularDrag;
#endif
        }
    }
}
