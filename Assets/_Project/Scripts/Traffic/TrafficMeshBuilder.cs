using System.Collections.Generic;
using BusGame.Utils;
using UnityEngine;
using UnityEngine.Rendering;

namespace BusGame.Traffic
{
    /// <summary>
    /// References to dynamic lamp renderers and night headlight beam cones on a spawned AI vehicle.
    /// </summary>
    public class TrafficVehicleLightsRef
    {
        public Renderer[] HeadlightMeshes;
        public Renderer[] BrakeLightMeshes;
        public Renderer[] LeftIndMeshes;
        public Renderer[] RightIndMeshes;
        public GameObject[] HeadlightBeams;
    }

    /// <summary>
    /// Builds sculpted procedural meshes for AI Cars, Trucks, and Bikes
    /// with grounded contact shadows, wheel arches, chrome trim, license plates,
    /// front/side/rear amber turn indicators, brake lamps, and subtle night headlight cones.
    /// </summary>
    public static class TrafficMeshBuilder
    {
        private static Material _cachedShadowMat;
        private static Material _cachedBeamMat;

        public static TrafficVehicleLightsRef BuildCar(
            Transform parent,
            Material bodyMat,
            Material glassMat,
            Material darkMat,
            Material rimMat,
            Material plateMat,
            Material headMat,
            Material tailMat,
            Material indMat)
        {
            var heads = new List<Renderer>();
            var brakes = new List<Renderer>();
            var leftInds = new List<Renderer>();
            var rightInds = new List<Renderer>();
            var beams = new List<GameObject>();

            // Grounded soft contact shadow quad so the car sits firmly on asphalt
            AddContactShadow(parent, 2.35f, 4.95f);

            // Sculpted sedan body profile (extruded side silhouette with sloped hood, curved roof, trunk)
            Vector2[] carProfile =
            {
                new Vector2(-2.12f, 0.28f), // rear lower bumper
                new Vector2(-2.20f, 0.62f), // rear bumper lip
                new Vector2(-2.06f, 0.89f), // trunk lip
                new Vector2(-1.42f, 0.93f), // trunk base
                new Vector2(-0.84f, 1.38f), // rear roof edge
                new Vector2( 0.44f, 1.40f), // front roof edge
                new Vector2( 1.06f, 0.93f), // windshield base
                new Vector2( 1.98f, 0.78f), // hood nose
                new Vector2( 2.20f, 0.56f), // front bumper top
                new Vector2( 2.12f, 0.28f)  // front lower bumper
            };
            CreateExtrudedMesh(parent, "SedanBody", carProfile, 1.78f, bodyMat);

            // Tinted wraparound windshield, rear window & side glass strip + B-pillar accent
            AddBox(parent, "Windshield", new Vector3(0f, 1.15f, 0.74f), new Vector3(1.56f, 0.52f, 0.06f), glassMat, Quaternion.Euler(-48f, 0f, 0f));
            AddBox(parent, "RearGlass", new Vector3(0f, 1.14f, -1.12f), new Vector3(1.54f, 0.50f, 0.06f), glassMat, Quaternion.Euler(46f, 0f, 0f));
            AddBox(parent, "SideGlass", new Vector3(0f, 1.12f, -0.20f), new Vector3(1.80f, 0.36f, 1.50f), glassMat);
            AddBox(parent, "BPillar", new Vector3(0f, 1.12f, -0.18f), new Vector3(1.82f, 0.37f, 0.09f), darkMat);

            // Wheel arch flares & lower side skirts
            AddBox(parent, "SkirtL", new Vector3(-0.90f, 0.34f, 0f), new Vector3(0.06f, 0.14f, 1.85f), darkMat);
            AddBox(parent, "SkirtR", new Vector3( 0.90f, 0.34f, 0f), new Vector3(0.06f, 0.14f, 1.85f), darkMat);
            AddBox(parent, "ArchFL", new Vector3(-0.90f, 0.48f, 1.32f), new Vector3(0.06f, 0.38f, 0.80f), darkMat);
            AddBox(parent, "ArchFR", new Vector3( 0.90f, 0.48f, 1.32f), new Vector3(0.06f, 0.38f, 0.80f), darkMat);
            AddBox(parent, "ArchRL", new Vector3(-0.90f, 0.48f, -1.32f), new Vector3(0.06f, 0.38f, 0.80f), darkMat);
            AddBox(parent, "ArchRR", new Vector3( 0.90f, 0.48f, -1.32f), new Vector3(0.06f, 0.38f, 0.80f), darkMat);

            // 4 Realistic wheels with alloy rims
            AddWheel(parent, "WheelFL", new Vector3(-0.86f, 0.33f, 1.32f), 0.33f, 0.22f, darkMat, rimMat);
            AddWheel(parent, "WheelFR", new Vector3( 0.86f, 0.33f, 1.32f), 0.33f, 0.22f, darkMat, rimMat);
            AddWheel(parent, "WheelRL", new Vector3(-0.86f, 0.33f, -1.32f), 0.33f, 0.22f, darkMat, rimMat);
            AddWheel(parent, "WheelRR", new Vector3( 0.86f, 0.33f, -1.32f), 0.33f, 0.22f, darkMat, rimMat);

            // Side mirrors, chrome grille, license plates & dual exhaust tips
            AddBox(parent, "MirrorL", new Vector3(-0.98f, 0.94f, 0.62f), new Vector3(0.18f, 0.11f, 0.12f), bodyMat);
            AddBox(parent, "MirrorR", new Vector3( 0.98f, 0.94f, 0.62f), new Vector3(0.18f, 0.11f, 0.12f), bodyMat);
            AddBox(parent, "FrontGrille", new Vector3(0f, 0.50f, 2.20f), new Vector3(0.96f, 0.18f, 0.05f), darkMat);
            AddBox(parent, "FrontChrome", new Vector3(0f, 0.54f, 2.22f), new Vector3(0.92f, 0.04f, 0.03f), rimMat);
            AddBox(parent, "FrontPlate", new Vector3(0f, 0.36f, 2.19f), new Vector3(0.46f, 0.11f, 0.04f), plateMat);
            AddBox(parent, "RearPlate", new Vector3(0f, 0.58f, -2.19f), new Vector3(0.48f, 0.12f, 0.04f), plateMat);
            AddBox(parent, "ExhaustL", new Vector3(-0.48f, 0.31f, -2.16f), new Vector3(0.09f, 0.09f, 0.12f), rimMat);
            AddBox(parent, "ExhaustR", new Vector3( 0.48f, 0.31f, -2.16f), new Vector3(0.09f, 0.09f, 0.12f), rimMat);

            // Headlights + subtle night volumetric beam cones
            heads.Add(AddBox(parent, "HeadL", new Vector3(-0.60f, 0.64f, 2.16f), new Vector3(0.34f, 0.12f, 0.06f), headMat));
            heads.Add(AddBox(parent, "HeadR", new Vector3( 0.60f, 0.64f, 2.16f), new Vector3(0.34f, 0.12f, 0.06f), headMat));
            beams.Add(CreateLightBeamCone(parent, "CarBeamL", new Vector3(-0.60f, 0.62f, 2.20f), 9.0f, 0.13f, 1.45f));
            beams.Add(CreateLightBeamCone(parent, "CarBeamR", new Vector3( 0.60f, 0.62f, 2.20f), 9.0f, 0.13f, 1.45f));

            // Taillights / brake lights + center high-mount stop lamp
            brakes.Add(AddBox(parent, "TailL", new Vector3(-0.62f, 0.72f, -2.15f), new Vector3(0.36f, 0.13f, 0.06f), tailMat));
            brakes.Add(AddBox(parent, "TailR", new Vector3( 0.62f, 0.72f, -2.15f), new Vector3(0.36f, 0.13f, 0.06f), tailMat));
            brakes.Add(AddBox(parent, "HighStopLamp", new Vector3(0f, 1.32f, -0.92f), new Vector3(0.46f, 0.06f, 0.05f), tailMat));

            // Front, side-fender, and rear amber turn indicators
            leftInds.Add(AddBox(parent, "IndFL", new Vector3(-0.82f, 0.64f, 2.12f), new Vector3(0.12f, 0.10f, 0.09f), indMat));
            leftInds.Add(AddBox(parent, "IndSideL", new Vector3(-0.91f, 0.76f, 0.85f), new Vector3(0.04f, 0.06f, 0.16f), indMat));
            leftInds.Add(AddBox(parent, "IndRL", new Vector3(-0.84f, 0.72f, -2.12f), new Vector3(0.12f, 0.11f, 0.09f), indMat));

            rightInds.Add(AddBox(parent, "IndFR", new Vector3( 0.82f, 0.64f, 2.12f), new Vector3(0.12f, 0.10f, 0.09f), indMat));
            rightInds.Add(AddBox(parent, "IndSideR", new Vector3( 0.91f, 0.76f, 0.85f), new Vector3(0.04f, 0.06f, 0.16f), indMat));
            rightInds.Add(AddBox(parent, "IndRR", new Vector3( 0.84f, 0.72f, -2.12f), new Vector3(0.12f, 0.11f, 0.09f), indMat));

            return new TrafficVehicleLightsRef
            {
                HeadlightMeshes = heads.ToArray(),
                BrakeLightMeshes = brakes.ToArray(),
                LeftIndMeshes = leftInds.ToArray(),
                RightIndMeshes = rightInds.ToArray(),
                HeadlightBeams = beams.ToArray()
            };
        }

        public static TrafficVehicleLightsRef BuildTruck(
            Transform parent,
            Material bodyMat,
            Material glassMat,
            Material darkMat,
            Material rimMat,
            Material plateMat,
            Material headMat,
            Material tailMat,
            Material indMat)
        {
            var heads = new List<Renderer>();
            var brakes = new List<Renderer>();
            var leftInds = new List<Renderer>();
            var rightInds = new List<Renderer>();
            var beams = new List<GameObject>();

            // Grounded soft contact shadow
            AddContactShadow(parent, 2.95f, 7.6f);

            // Sculpted cab profile with angled windshield and roof spoiler fairing
            Vector2[] cabProfile =
            {
                new Vector2(1.20f, 0.42f),
                new Vector2(1.20f, 2.55f),
                new Vector2(2.35f, 2.50f),
                new Vector2(2.92f, 2.12f),
                new Vector2(3.18f, 1.38f),
                new Vector2(3.26f, 0.52f),
                new Vector2(3.10f, 0.42f)
            };
            CreateExtrudedMesh(parent, "TruckCab", cabProfile, 2.22f, bodyMat);
            AddBox(parent, "CabWindshield", new Vector3(0f, 1.82f, 3.04f), new Vector3(2.02f, 0.78f, 0.06f), glassMat, Quaternion.Euler(-22f, 0f, 0f));
            AddBox(parent, "CabGrille", new Vector3(0f, 0.88f, 3.24f), new Vector3(1.55f, 0.42f, 0.06f), darkMat);
            AddBox(parent, "CabChromeBar", new Vector3(0f, 0.96f, 3.27f), new Vector3(1.48f, 0.06f, 0.03f), rimMat);
            AddBox(parent, "FrontBumper", new Vector3(0f, 0.48f, 3.28f), new Vector3(2.26f, 0.24f, 0.16f), darkMat);
            AddBox(parent, "FrontPlate", new Vector3(0f, 0.48f, 3.37f), new Vector3(0.52f, 0.12f, 0.03f), plateMat);
            AddBox(parent, "MirrorL", new Vector3(-1.24f, 1.80f, 2.75f), new Vector3(0.14f, 0.44f, 0.10f), darkMat);
            AddBox(parent, "MirrorR", new Vector3( 1.24f, 1.80f, 2.75f), new Vector3(0.14f, 0.44f, 0.10f), darkMat);

            // Cargo container + lower frame rails + fuel tank + rear underride guard
            AddBox(parent, "ChassisFrame", new Vector3(0f, 0.58f, -0.65f), new Vector3(1.90f, 0.24f, 5.80f), darkMat);
            AddBox(parent, "FuelTankL", new Vector3(-1.02f, 0.56f, 0.25f), new Vector3(0.42f, 0.40f, 1.25f), rimMat);
            AddBox(parent, "CargoContainer", new Vector3(0f, 1.98f, -1.25f), new Vector3(2.36f, 2.58f, 4.90f), bodyMat);
            AddBox(parent, "RoofTrim", new Vector3(0f, 3.30f, -1.25f), new Vector3(2.38f, 0.08f, 4.92f), darkMat);
            AddBox(parent, "RearBumper", new Vector3(0f, 0.56f, -3.72f), new Vector3(2.32f, 0.16f, 0.12f), rimMat);
            AddBox(parent, "RearPlate", new Vector3(0f, 0.56f, -3.79f), new Vector3(0.54f, 0.13f, 0.03f), plateMat);
            AddBox(parent, "MudflapRL", new Vector3(-1.06f, 0.36f, -3.45f), new Vector3(0.44f, 0.42f, 0.04f), darkMat);
            AddBox(parent, "MudflapRR", new Vector3( 1.06f, 0.36f, -3.45f), new Vector3(0.44f, 0.42f, 0.04f), darkMat);

            // 6 Realistic wheels
            AddWheel(parent, "WheelFL", new Vector3(-1.06f, 0.44f, 2.15f), 0.44f, 0.28f, darkMat, rimMat);
            AddWheel(parent, "WheelFR", new Vector3( 1.06f, 0.44f, 2.15f), 0.44f, 0.28f, darkMat, rimMat);
            AddWheel(parent, "WheelRL1", new Vector3(-1.06f, 0.44f, -1.85f), 0.44f, 0.36f, darkMat, rimMat);
            AddWheel(parent, "WheelRR1", new Vector3( 1.06f, 0.44f, -1.85f), 0.44f, 0.36f, darkMat, rimMat);
            AddWheel(parent, "WheelRL2", new Vector3(-1.06f, 0.44f, -2.90f), 0.44f, 0.36f, darkMat, rimMat);
            AddWheel(parent, "WheelRR2", new Vector3( 1.06f, 0.44f, -2.90f), 0.44f, 0.36f, darkMat, rimMat);

            // Headlights + beam cones
            heads.Add(AddBox(parent, "HeadL", new Vector3(-0.88f, 0.80f, 3.24f), new Vector3(0.32f, 0.16f, 0.06f), headMat));
            heads.Add(AddBox(parent, "HeadR", new Vector3( 0.88f, 0.80f, 3.24f), new Vector3(0.32f, 0.16f, 0.06f), headMat));
            beams.Add(CreateLightBeamCone(parent, "TruckBeamL", new Vector3(-0.88f, 0.78f, 3.28f), 11.0f, 0.16f, 1.85f));
            beams.Add(CreateLightBeamCone(parent, "TruckBeamR", new Vector3( 0.88f, 0.78f, 3.28f), 11.0f, 0.16f, 1.85f));

            // Brake / tail lights
            brakes.Add(AddBox(parent, "TailL", new Vector3(-0.90f, 0.84f, -3.72f), new Vector3(0.38f, 0.16f, 0.06f), tailMat));
            brakes.Add(AddBox(parent, "TailR", new Vector3( 0.90f, 0.84f, -3.72f), new Vector3(0.38f, 0.16f, 0.06f), tailMat));
            brakes.Add(AddBox(parent, "RoofBrakeL", new Vector3(-1.02f, 3.16f, -3.72f), new Vector3(0.20f, 0.10f, 0.05f), tailMat));
            brakes.Add(AddBox(parent, "RoofBrakeR", new Vector3( 1.02f, 3.16f, -3.72f), new Vector3(0.20f, 0.10f, 0.05f), tailMat));

            // Front, side, and rear amber indicators
            leftInds.Add(AddBox(parent, "IndFL", new Vector3(-1.08f, 0.80f, 3.22f), new Vector3(0.14f, 0.14f, 0.10f), indMat));
            leftInds.Add(AddBox(parent, "IndSideL1", new Vector3(-1.14f, 1.05f, 2.55f), new Vector3(0.05f, 0.08f, 0.20f), indMat));
            leftInds.Add(AddBox(parent, "IndSideL2", new Vector3(-1.20f, 0.82f, -1.25f), new Vector3(0.05f, 0.08f, 0.20f), indMat));
            leftInds.Add(AddBox(parent, "IndRL", new Vector3(-1.12f, 0.84f, -3.72f), new Vector3(0.14f, 0.15f, 0.08f), indMat));

            rightInds.Add(AddBox(parent, "IndFR", new Vector3( 1.08f, 0.80f, 3.22f), new Vector3(0.14f, 0.14f, 0.10f), indMat));
            rightInds.Add(AddBox(parent, "IndSideR1", new Vector3( 1.14f, 1.05f, 2.55f), new Vector3(0.05f, 0.08f, 0.20f), indMat));
            rightInds.Add(AddBox(parent, "IndSideR2", new Vector3( 1.20f, 0.82f, -1.25f), new Vector3(0.05f, 0.08f, 0.20f), indMat));
            rightInds.Add(AddBox(parent, "IndRR", new Vector3( 1.12f, 0.84f, -3.72f), new Vector3(0.14f, 0.15f, 0.08f), indMat));

            return new TrafficVehicleLightsRef
            {
                HeadlightMeshes = heads.ToArray(),
                BrakeLightMeshes = brakes.ToArray(),
                LeftIndMeshes = leftInds.ToArray(),
                RightIndMeshes = rightInds.ToArray(),
                HeadlightBeams = beams.ToArray()
            };
        }

        public static TrafficVehicleLightsRef BuildBike(
            Transform parent,
            Material bodyMat,
            Material darkMat,
            Material rimMat,
            Material headMat,
            Material tailMat,
            Material indMat)
        {
            var heads = new List<Renderer>();
            var brakes = new List<Renderer>();
            var leftInds = new List<Renderer>();
            var rightInds = new List<Renderer>();
            var beams = new List<GameObject>();

            AddContactShadow(parent, 0.95f, 2.2f);

            AddWheel(parent, "FrontWheel", new Vector3(0f, 0.31f, 0.72f), 0.31f, 0.12f, darkMat, rimMat);
            AddWheel(parent, "RearWheel", new Vector3(0f, 0.31f, -0.72f), 0.31f, 0.14f, darkMat, rimMat);

            AddBox(parent, "Fork", new Vector3(0f, 0.62f, 0.56f), new Vector3(0.16f, 0.62f, 0.08f), rimMat, Quaternion.Euler(-22f, 0f, 0f));
            AddBox(parent, "Handlebar", new Vector3(0f, 0.94f, 0.42f), new Vector3(0.68f, 0.06f, 0.06f), darkMat);
            AddBox(parent, "Tank", new Vector3(0f, 0.78f, 0.14f), new Vector3(0.32f, 0.28f, 0.56f), bodyMat, Quaternion.Euler(10f, 0f, 0f));
            AddBox(parent, "Seat", new Vector3(0f, 0.70f, -0.34f), new Vector3(0.28f, 0.14f, 0.66f), darkMat);
            AddBox(parent, "Exhaust", new Vector3(0.18f, 0.38f, -0.46f), new Vector3(0.08f, 0.08f, 0.72f), rimMat, Quaternion.Euler(8f, 0f, 0f));
            AddBox(parent, "RearFender", new Vector3(0f, 0.62f, -0.76f), new Vector3(0.18f, 0.08f, 0.34f), darkMat, Quaternion.Euler(-28f, 0f, 0f));

            heads.Add(AddBox(parent, "Headlight", new Vector3(0f, 0.84f, 0.62f), new Vector3(0.18f, 0.14f, 0.10f), headMat));
            beams.Add(CreateLightBeamCone(parent, "BikeBeam", new Vector3(0f, 0.82f, 0.68f), 7.0f, 0.09f, 1.15f));

            brakes.Add(AddBox(parent, "Taillight", new Vector3(0f, 0.74f, -0.76f), new Vector3(0.16f, 0.09f, 0.08f), tailMat));

            leftInds.Add(AddBox(parent, "IndFL", new Vector3(-0.22f, 0.82f, 0.54f), new Vector3(0.08f, 0.06f, 0.06f), indMat));
            leftInds.Add(AddBox(parent, "IndRL", new Vector3(-0.18f, 0.72f, -0.74f), new Vector3(0.08f, 0.06f, 0.06f), indMat));
            rightInds.Add(AddBox(parent, "IndFR", new Vector3( 0.22f, 0.82f, 0.54f), new Vector3(0.08f, 0.06f, 0.06f), indMat));
            rightInds.Add(AddBox(parent, "IndRR", new Vector3( 0.18f, 0.72f, -0.74f), new Vector3(0.08f, 0.06f, 0.06f), indMat));

            // Stylized rider with helmet
            AddBox(parent, "RiderTorso", new Vector3(0f, 1.12f, -0.14f), new Vector3(0.36f, 0.56f, 0.24f), darkMat, Quaternion.Euler(18f, 0f, 0f));
            GameObject helmet = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            helmet.name = "RiderHelmet";
            helmet.transform.SetParent(parent, false);
            helmet.transform.localPosition = new Vector3(0f, 1.54f, -0.02f);
            helmet.transform.localScale = new Vector3(0.26f, 0.26f, 0.29f);
            Object.Destroy(helmet.GetComponent<Collider>());
            helmet.GetComponent<Renderer>().sharedMaterial = bodyMat;

            return new TrafficVehicleLightsRef
            {
                HeadlightMeshes = heads.ToArray(),
                BrakeLightMeshes = brakes.ToArray(),
                LeftIndMeshes = leftInds.ToArray(),
                RightIndMeshes = rightInds.ToArray(),
                HeadlightBeams = beams.ToArray()
            };
        }

        private static void AddContactShadow(Transform parent, float width, float length)
        {
            GameObject quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            quad.name = "ContactShadow";
            quad.transform.SetParent(parent, false);
            quad.transform.localPosition = new Vector3(0f, 0.03f, 0f);
            quad.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            quad.transform.localScale = new Vector3(width, length, 1f);
            Object.Destroy(quad.GetComponent<Collider>());
            Renderer r = quad.GetComponent<Renderer>();
            r.sharedMaterial = GetShadowMat();
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
        }

        private static GameObject CreateLightBeamCone(Transform parent, string name, Vector3 localPos, float length, float rNear, float rFar)
        {
            GameObject root = new GameObject(name);
            root.transform.SetParent(parent, false);
            root.transform.localPosition = localPos;
            root.transform.localRotation = Quaternion.Euler(7f, 0f, 0f);

            const int segs = 10;
            var verts = new Vector3[segs * 2];
            var uvs = new Vector2[segs * 2];
            var tris = new int[segs * 6];
            for (int i = 0; i < segs; i++)
            {
                float a = (i / (float)segs) * Mathf.PI * 2f;
                float cx = Mathf.Cos(a);
                float cy = Mathf.Sin(a);
                verts[i * 2] = new Vector3(cx * rNear, cy * rNear, 0f);
                verts[i * 2 + 1] = new Vector3(cx * rFar, cy * rFar, length);
                uvs[i * 2] = new Vector2(i / (float)segs, 0f);
                uvs[i * 2 + 1] = new Vector2(i / (float)segs, 1f);
            }
            int ti = 0;
            for (int i = 0; i < segs; i++)
            {
                int n = (i + 1) % segs;
                int a0 = i * 2, a1 = a0 + 1;
                int b0 = n * 2, b1 = b0 + 1;
                tris[ti++] = a0; tris[ti++] = b0; tris[ti++] = a1;
                tris[ti++] = a1; tris[ti++] = b0; tris[ti++] = b1;
            }

            Mesh m = new Mesh { name = name };
            m.vertices = verts;
            m.uv = uvs;
            m.triangles = tris;
            m.RecalculateNormals();

            root.AddComponent<MeshFilter>().sharedMesh = m;
            MeshRenderer mr = root.AddComponent<MeshRenderer>();
            mr.sharedMaterial = GetBeamMat();
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            root.SetActive(false);
            return root;
        }

        private static Material GetShadowMat()
        {
            if (_cachedShadowMat != null) return _cachedShadowMat;

            const int sz = 64;
            var tex = new Texture2D(sz, sz, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < sz; y++)
            {
                for (int x = 0; x < sz; x++)
                {
                    float dx = (x / (float)(sz - 1)) * 2f - 1f;
                    float dy = (y / (float)(sz - 1)) * 2f - 1f;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = Mathf.Clamp01(1f - Mathf.SmoothStep(0.35f, 1.0f, d)) * 0.52f;
                    tex.SetPixel(x, y, new Color(0.02f, 0.02f, 0.03f, a));
                }
            }
            tex.Apply();

            Material mat = UnityCompat.CreateSafeMaterial(UnityCompat.FindParticleShader());
            mat.mainTexture = tex;
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.white);
            mat.color = Color.white;
            if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
            if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", 0f);
            if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 0f);
            if (mat.HasProperty("_SrcBlend")) mat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            if (mat.HasProperty("_DstBlend")) mat.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
            mat.SetOverrideTag("RenderType", "Transparent");
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = (int)RenderQueue.Transparent - 1;
            _cachedShadowMat = mat;
            return mat;
        }

        private static Material GetBeamMat()
        {
            if (_cachedBeamMat != null) return _cachedBeamMat;

            const int s = 48;
            var tex = new Texture2D(1, s, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < s; y++)
            {
                float t = y / (float)(s - 1);
                float a = Mathf.Pow(1f - t, 1.9f) * 0.22f;
                tex.SetPixel(0, y, new Color(1f, 0.96f, 0.84f, a));
            }
            tex.Apply();

            Material mat = UnityCompat.CreateSafeMaterial(UnityCompat.FindParticleShader());
            mat.mainTexture = tex;
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", new Color(1f, 0.96f, 0.84f, 0.28f));
            mat.color = new Color(1f, 0.96f, 0.84f, 0.28f);
            if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
            if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", 2f);
            if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 0f);
            if (mat.HasProperty("_Cull")) mat.SetInt("_Cull", (int)CullMode.Off);
            if (mat.HasProperty("_SrcBlend")) mat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            if (mat.HasProperty("_DstBlend")) mat.SetInt("_DstBlend", (int)BlendMode.One);
            mat.SetOverrideTag("RenderType", "Transparent");
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = (int)RenderQueue.Transparent + 3;
            _cachedBeamMat = mat;
            return mat;
        }

        private static void AddWheel(Transform parent, string name, Vector3 pos, float radius, float width, Material tireMat, Material rimMat)
        {
            GameObject tire = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            tire.name = name;
            tire.transform.SetParent(parent, false);
            tire.transform.localPosition = pos;
            tire.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
            tire.transform.localScale = new Vector3(radius * 2f, width * 0.5f, radius * 2f);
            Object.Destroy(tire.GetComponent<Collider>());
            tire.GetComponent<Renderer>().sharedMaterial = tireMat;

            GameObject rim = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            rim.name = name + "_Rim";
            rim.transform.SetParent(tire.transform, false);
            rim.transform.localScale = new Vector3(0.58f, 1.06f, 0.58f);
            Object.Destroy(rim.GetComponent<Collider>());
            rim.GetComponent<Renderer>().sharedMaterial = rimMat;
        }

        private static Renderer AddBox(Transform parent, string name, Vector3 pos, Vector3 scale, Material mat, Quaternion? rot = null)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = scale;
            if (rot.HasValue) go.transform.localRotation = rot.Value;
            Object.Destroy(go.GetComponent<Collider>());
            Renderer r = go.GetComponent<Renderer>();
            r.sharedMaterial = mat;
            return r;
        }

        /// <summary>
        /// Extrudes a 2D (z, y) side silhouette symmetrically across X width into a clean 3D mesh.
        /// </summary>
        private static void CreateExtrudedMesh(Transform parent, string name, Vector2[] profileZY, float widthX, Material mat)
        {
            int n = profileZY.Length;
            float hx = widthX * 0.5f;

            var verts = new List<Vector3>();
            var tris = new List<int>();

            // Side faces (left & right caps)
            int leftStart = verts.Count;
            for (int i = 0; i < n; i++) verts.Add(new Vector3(-hx, profileZY[i].y, profileZY[i].x));
            for (int i = 1; i < n - 1; i++)
            {
                tris.Add(leftStart); tris.Add(leftStart + i); tris.Add(leftStart + i + 1);
            }

            int rightStart = verts.Count;
            for (int i = 0; i < n; i++) verts.Add(new Vector3(hx, profileZY[i].y, profileZY[i].x));
            for (int i = 1; i < n - 1; i++)
            {
                tris.Add(rightStart); tris.Add(rightStart + i + 1); tris.Add(rightStart + i);
            }

            // Perimeter strip (hood, roof, bumpers, underbody)
            for (int i = 0; i < n; i++)
            {
                int next = (i + 1) % n;
                int v0 = verts.Count;
                verts.Add(new Vector3(-hx, profileZY[i].y, profileZY[i].x));
                verts.Add(new Vector3(-hx, profileZY[next].y, profileZY[next].x));
                verts.Add(new Vector3( hx, profileZY[next].y, profileZY[next].x));
                verts.Add(new Vector3( hx, profileZY[i].y, profileZY[i].x));

                tris.Add(v0); tris.Add(v0 + 2); tris.Add(v0 + 1);
                tris.Add(v0); tris.Add(v0 + 3); tris.Add(v0 + 2);
            }

            Mesh m = new Mesh { name = name };
            m.SetVertices(verts);
            m.SetTriangles(tris, 0);
            m.RecalculateNormals();
            m.RecalculateBounds();

            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = m;
            go.AddComponent<MeshRenderer>().sharedMaterial = mat;
        }
    }
}
