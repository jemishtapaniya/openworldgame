using BusGame.Core;
using BusGame.Utils;
using UnityEngine;

namespace BusGame.Vehicle
{
    /// <summary>
    /// Handles realistic bus crash physics feedback: metallic impact audio,
    /// camera shake scaled by collision impulse, and gentle physical deflection.
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public class BusCrashFeedback : MonoBehaviour
    {
        private AudioSource _crashSource;
        private AudioClip _crashClip;
        private BusCameraController _cameraController;
        private float _lastCrashTime = -10f;

        private void Awake()
        {
            GameObject go = new GameObject("CrashAudio");
            go.transform.SetParent(transform, false);
            _crashSource = go.AddComponent<AudioSource>();
            _crashSource.spatialBlend = 0.5f;
            _crashSource.playOnAwake = false;
            _crashClip = GenerateCrashClip();
        }

        private void Start()
        {
            _cameraController = UnityCompat.FindFirstObject<BusCameraController>();
        }

        private void OnCollisionEnter(Collision collision)
        {
            float impactSpeed = collision.relativeVelocity.magnitude;
            if (impactSpeed < 2.2f) return;
            if (Time.time - _lastCrashTime < 0.22f) return;
            _lastCrashTime = Time.time;

            float intensity01 = Mathf.Clamp01((impactSpeed - 2.0f) / 14.0f);
            float vol = Mathf.Lerp(0.35f, 0.95f, intensity01) * GameSettings.Current.masterVolume;

            if (_crashSource != null && _crashClip != null && vol > 0.01f)
            {
                _crashSource.pitch = Mathf.Lerp(0.82f, 1.12f, Random.value);
                _crashSource.PlayOneShot(_crashClip, vol);
            }

            if (_cameraController != null)
            {
                _cameraController.AddImpactShake(Mathf.Lerp(0.18f, 0.72f, intensity01));
            }
        }

        private static AudioClip GenerateCrashClip()
        {
            const int sr = 22050;
            int len = Mathf.RoundToInt(sr * 0.42f);
            float[] data = new float[len];
            var rng = new System.Random(909);
            float lp = 0f;
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)sr;
                float env = Mathf.Exp(-t * 9.5f);
                float white = (float)(rng.NextDouble() * 2.0 - 1.0);
                lp = lp + 0.28f * (white - lp);
                float thud = Mathf.Sin(2f * Mathf.PI * 78f * t) * Mathf.Exp(-t * 14f) * 0.7f;
                float clang = Mathf.Sin(2f * Mathf.PI * 240f * t) * Mathf.Exp(-t * 22f) * 0.25f;
                data[i] = Mathf.Clamp((lp * 0.85f + thud + clang) * env, -0.95f, 0.95f);
            }
            AudioClip clip = AudioClip.Create("ProceduralCrash", len, 1, sr, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
