using System;
using System.Collections.Generic;
using UnityEngine;

namespace BusGame.Utils
{
    /// <summary>
    /// Prevents floating-point precision jitter during long open-world drives by shifting
    /// registered root transforms back toward (0,0,0) when the tracked vehicle exceeds a threshold.
    /// </summary>
    public class WorldOriginShifter : MonoBehaviour
    {
        [Tooltip("Horizontal distance in meters from world origin before recentering.")]
        [SerializeField] private float shiftThresholdMeters = 2000f;

        private Transform _trackedTarget;
        private readonly List<Transform> _shiftableRoots = new List<Transform>();

        /// <summary>
        /// Accumulated world offset (meters) applied so far; add to Unity local pos to get origin-relative meters.
        /// </summary>
        public Vector3 AccumulatedOffset { get; private set; }

        public event Action<Vector3> OnOriginShifted;

        public void SetTrackedTarget(Transform target)
        {
            _trackedTarget = target;
        }

        public void RegisterRoot(Transform root)
        {
            if (root != null && !_shiftableRoots.Contains(root))
            {
                _shiftableRoots.Add(root);
            }
        }

        public void UnregisterRoot(Transform root)
        {
            _shiftableRoots.Remove(root);
        }

        public void ResetOrigin()
        {
            AccumulatedOffset = Vector3.zero;
        }

        private void FixedUpdate()
        {
            if (_trackedTarget == null) return;

            Vector3 pos = _trackedTarget.position;
            float flatDistSq = pos.x * pos.x + pos.z * pos.z;
            if (flatDistSq < shiftThresholdMeters * shiftThresholdMeters) return;

            Vector3 delta = new Vector3(-pos.x, 0f, -pos.z);
            AccumulatedOffset -= delta;

            for (int i = _shiftableRoots.Count - 1; i >= 0; i--)
            {
                Transform root = _shiftableRoots[i];
                if (root == null)
                {
                    _shiftableRoots.RemoveAt(i);
                    continue;
                }
                root.position += delta;
            }

            OnOriginShifted?.Invoke(delta);
        }
    }
}
