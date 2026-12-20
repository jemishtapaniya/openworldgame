using BusGame.Utils;
using UnityEngine;

namespace BusGame.Traffic
{
    public enum SignalLightColor
    {
        Green,
        Yellow,
        Red
    }

    /// <summary>
    /// Two-axis traffic signal controller placed at OSM signalized intersections.
    /// North-South and East-West phases alternate automatically with visual emissive lamps.
    /// </summary>
    public class TrafficSignalController : MonoBehaviour
    {
        [SerializeField] private float greenDuration = 11f;
        [SerializeField] private float yellowDuration = 3f;

        private float _cycleTimer;
        private Renderer _nsLampRenderer;
        private Renderer _ewLampRenderer;
        private SignalLightColor _nsState = SignalLightColor.Green;
        private SignalLightColor _ewState = SignalLightColor.Red;

        public static TrafficSignalController SpawnAt(Transform parent, Vector3 worldPos, float initialOffset)
        {
            GameObject go = new GameObject("TrafficSignal");
            go.transform.SetParent(parent, false);
            go.transform.position = worldPos;

            TrafficSignalController ctrl = go.AddComponent<TrafficSignalController>();
            ctrl._cycleTimer = initialOffset;
            ctrl.BuildVisualPole();
            return ctrl;
        }

        private void BuildVisualPole()
        {
            Shader lit = UnityCompat.FindLitShader();
            Material poleMat = UnityCompat.CreateSafeLitMaterial(new Color(0.22f, 0.24f, 0.26f), 0.2f, 0f, instancing: true);

            GameObject fbxPole = UnityCompat.InstantiateNormalizedModel("Models/TrafficLight", transform, 5.4f, matchHeight: true);
            if (fbxPole == null)
            {
                GameObject pole = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                pole.transform.SetParent(transform, false);
                pole.transform.localPosition = new Vector3(0f, 2.6f, 0f);
                pole.transform.localScale = new Vector3(0.18f, 2.6f, 0.18f);
                Destroy(pole.GetComponent<Collider>());
                pole.GetComponent<Renderer>().sharedMaterial = poleMat;

                GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
                box.transform.SetParent(transform, false);
                box.transform.localPosition = new Vector3(0f, 4.9f, 0f);
                box.transform.localScale = new Vector3(0.45f, 0.9f, 0.45f);
                Destroy(box.GetComponent<Collider>());
                box.GetComponent<Renderer>().sharedMaterial = poleMat;
            }

            _nsLampRenderer = CreateLamp("LampNS", new Vector3(0f, 4.9f, 0.24f), new Vector3(0.28f, 0.28f, 0.05f), lit);
            _ewLampRenderer = CreateLamp("LampEW", new Vector3(0.24f, 4.9f, 0f), new Vector3(0.05f, 0.28f, 0.28f), lit);
        }

        private Renderer CreateLamp(string name, Vector3 localPos, Vector3 scale, Shader lit)
        {
            GameObject lamp = GameObject.CreatePrimitive(PrimitiveType.Cube);
            lamp.name = name;
            lamp.transform.SetParent(transform, false);
            lamp.transform.localPosition = localPos;
            lamp.transform.localScale = scale;
            Destroy(lamp.GetComponent<Collider>());
            Renderer r = lamp.GetComponent<Renderer>();
            r.material = UnityCompat.CreateSafeMaterial(lit);
            return r;
        }

        private void Update()
        {
            float halfCycle = greenDuration + yellowDuration;
            float fullCycle = halfCycle * 2f;
            _cycleTimer = (_cycleTimer + Time.deltaTime) % fullCycle;

            if (_cycleTimer < greenDuration)
            {
                _nsState = SignalLightColor.Green;
                _ewState = SignalLightColor.Red;
            }
            else if (_cycleTimer < halfCycle)
            {
                _nsState = SignalLightColor.Yellow;
                _ewState = SignalLightColor.Red;
            }
            else if (_cycleTimer < halfCycle + greenDuration)
            {
                _nsState = SignalLightColor.Red;
                _ewState = SignalLightColor.Green;
            }
            else
            {
                _nsState = SignalLightColor.Red;
                _ewState = SignalLightColor.Yellow;
            }

            ApplyLampColor(_nsLampRenderer, _nsState);
            ApplyLampColor(_ewLampRenderer, _ewState);
        }

        public SignalLightColor GetStateForDirection(Vector3 travelDir)
        {
            bool mostlyNorthSouth = Mathf.Abs(travelDir.z) >= Mathf.Abs(travelDir.x);
            return mostlyNorthSouth ? _nsState : _ewState;
        }

        private static void ApplyLampColor(Renderer r, SignalLightColor state)
        {
            if (r == null) return;
            Color c = state == SignalLightColor.Green
                ? new Color(0.15f, 0.95f, 0.25f)
                : (state == SignalLightColor.Yellow ? new Color(1f, 0.78f, 0.1f) : new Color(0.95f, 0.14f, 0.12f));
            Material m = r.material;
            m.SetColor("_BaseColor", c);
            m.color = c;
            m.EnableKeyword("_EMISSION");
            m.SetColor("_EmissionColor", c * 2.2f);
        }
    }
}
