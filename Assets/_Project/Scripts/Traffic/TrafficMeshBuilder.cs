using UnityEngine;

namespace BusGame.Traffic
{
    /// <summary>
    /// Builds sleek, sculpted procedural meshes for AI Cars, Trucks, and Bikes
    /// (sloped hoods, angled windshields, tapered cabins, real cylindrical wheels with rims,
    /// headlights, taillights, and side mirrors) instead of plain square boxes.
    /// </summary>
    public static class TrafficMeshBuilder
    {
        public static void BuildCar(Transform parent, Material bodyMat, Material glassMat, Material darkMat, Material rimMat, Material headMat, Material tailMat)
        {
            // Sculpted sedan body profile (extruded side silhouette with sloped hood, curved roof, trunk)
            Vector2[] carProfile =
            {
                new Vector2(-2.12f, 0.28f), // rear lower bumper
                new Vector2(-2.18f, 0.62f), // rear bumper lip
                new Vector2(-2.05f, 0.88f), // trunk lip
                new Vector2(-1.42f, 0.92f), // trunk base
                new Vector2(-0.82f, 1.38f), // rear roof edge
                new Vector2( 0.42f, 1.40f), // front roof edge
                new Vector2( 1.05f, 0.92f), // windshield base
                new Vector2( 1.98f, 0.78f), // hood nose
                new Vector2( 2.18f, 0.56f), // front bumper top
                new Vector2( 2.12f, 0.28f)  // front lower bumper
            };
            CreateExtrudedMesh(parent, "SedanBody", carProfile, 1.78f, bodyMat);

            // Tinted wraparound windshield, rear window & side glass strip
            AddBox(parent, "Windshield", new Vector3(0f, 1.15f, 0.74f), new Vector3(1.56f, 0.52f, 0.06f), glassMat, Quaternion.Euler(-48f, 0f, 0f));
            AddBox(parent, "RearGlass", new Vector3(0f, 1.14f, -1.12f), new Vector3(1.54f, 0.50f, 0.06f), glassMat, Quaternion.Euler(46f, 0f, 0f));
            AddBox(parent, "SideGlass", new Vector3(0f, 1.12f, -0.20f), new Vector3(1.80f, 0.36f, 1.50f), glassMat);

            // 4 Realistic wheels with alloy rims
            AddWheel(parent, "WheelFL", new Vector3(-0.86f, 0.33f, 1.32f), 0.33f, 0.22f, darkMat, rimMat);
            AddWheel(parent, "WheelFR", new Vector3( 0.86f, 0.33f, 1.32f), 0.33f, 0.22f, darkMat, rimMat);
            AddWheel(parent, "WheelRL", new Vector3(-0.86f, 0.33f, -1.32f), 0.33f, 0.22f, darkMat, rimMat);
            AddWheel(parent, "WheelRR", new Vector3( 0.86f, 0.33f, -1.32f), 0.33f, 0.22f, darkMat, rimMat);

            // Side mirrors, front grille, headlights, taillights
            AddBox(parent, "MirrorL", new Vector3(-0.98f, 0.94f, 0.62f), new Vector3(0.18f, 0.11f, 0.12f), bodyMat);
            AddBox(parent, "MirrorR", new Vector3( 0.98f, 0.94f, 0.62f), new Vector3(0.18f, 0.11f, 0.12f), bodyMat);
            AddBox(parent, "FrontGrille", new Vector3(0f, 0.50f, 2.18f), new Vector3(0.95f, 0.18f, 0.06f), darkMat);
            AddBox(parent, "HeadL", new Vector3(-0.62f, 0.64f, 2.14f), new Vector3(0.34f, 0.12f, 0.06f), headMat);
            AddBox(parent, "HeadR", new Vector3( 0.62f, 0.64f, 2.14f), new Vector3(0.34f, 0.12f, 0.06f), headMat);
            AddBox(parent, "TailL", new Vector3(-0.64f, 0.72f, -2.14f), new Vector3(0.36f, 0.13f, 0.06f), tailMat);
            AddBox(parent, "TailR", new Vector3( 0.64f, 0.72f, -2.14f), new Vector3(0.36f, 0.13f, 0.06f), tailMat);
        }

        public static void BuildTruck(Transform parent, Material bodyMat, Material glassMat, Material darkMat, Material rimMat, Material headMat, Material tailMat)
        {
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

            // Cargo container + lower frame rails
            AddBox(parent, "ChassisFrame", new Vector3(0f, 0.58f, -0.65f), new Vector3(1.90f, 0.24f, 5.80f), darkMat);
            AddBox(parent, "CargoContainer", new Vector3(0f, 1.98f, -1.25f), new Vector3(2.36f, 2.58f, 4.90f), bodyMat);
            AddBox(parent, "RoofTrim", new Vector3(0f, 3.30f, -1.25f), new Vector3(2.38f, 0.08f, 4.92f), darkMat);

            // 6 Realistic wheels
            AddWheel(parent, "WheelFL", new Vector3(-1.06f, 0.44f, 2.15f), 0.44f, 0.28f, darkMat, rimMat);
            AddWheel(parent, "WheelFR", new Vector3( 1.06f, 0.44f, 2.15f), 0.44f, 0.28f, darkMat, rimMat);
            AddWheel(parent, "WheelRL1", new Vector3(-1.06f, 0.44f, -1.85f), 0.44f, 0.36f, darkMat, rimMat);
            AddWheel(parent, "WheelRR1", new Vector3( 1.06f, 0.44f, -1.85f), 0.44f, 0.36f, darkMat, rimMat);
            AddWheel(parent, "WheelRL2", new Vector3(-1.06f, 0.44f, -2.90f), 0.44f, 0.36f, darkMat, rimMat);
            AddWheel(parent, "WheelRR2", new Vector3( 1.06f, 0.44f, -2.90f), 0.44f, 0.36f, darkMat, rimMat);

            // Lights
            AddBox(parent, "HeadL", new Vector3(-0.88f, 0.80f, 3.24f), new Vector3(0.32f, 0.16f, 0.06f), headMat);
            AddBox(parent, "HeadR", new Vector3( 0.88f, 0.80f, 3.24f), new Vector3(0.32f, 0.16f, 0.06f), headMat);
            AddBox(parent, "TailL", new Vector3(-0.92f, 0.84f, -3.72f), new Vector3(0.36f, 0.16f, 0.06f), tailMat);
            AddBox(parent, "TailR", new Vector3( 0.92f, 0.84f, -3.72f), new Vector3(0.36f, 0.16f, 0.06f), tailMat);
        }

        public static void BuildBike(Transform parent, Material bodyMat, Material darkMat, Material rimMat, Material headMat, Material tailMat)
        {
            AddWheel(parent, "FrontWheel", new Vector3(0f, 0.31f, 0.72f), 0.31f, 0.12f, darkMat, rimMat);
            AddWheel(parent, "RearWheel", new Vector3(0f, 0.31f, -0.72f), 0.31f, 0.14f, darkMat, rimMat);

            AddBox(parent, "Fork", new Vector3(0f, 0.62f, 0.56f), new Vector3(0.16f, 0.62f, 0.08f), rimMat, Quaternion.Euler(-22f, 0f, 0f));
            AddBox(parent, "Handlebar", new Vector3(0f, 0.94f, 0.42f), new Vector3(0.68f, 0.06f, 0.06f), darkMat);
            AddBox(parent, "Tank", new Vector3(0f, 0.78f, 0.14f), new Vector3(0.32f, 0.28f, 0.56f), bodyMat, Quaternion.Euler(10f, 0f, 0f));
            AddBox(parent, "Seat", new Vector3(0f, 0.70f, -0.34f), new Vector3(0.28f, 0.14f, 0.66f), darkMat);
            AddBox(parent, "Headlight", new Vector3(0f, 0.84f, 0.62f), new Vector3(0.18f, 0.14f, 0.10f), headMat);
            AddBox(parent, "Taillight", new Vector3(0f, 0.74f, -0.74f), new Vector3(0.14f, 0.09f, 0.08f), tailMat);

            // Stylized rider with helmet
            AddBox(parent, "RiderTorso", new Vector3(0f, 1.12f, -0.14f), new Vector3(0.36f, 0.56f, 0.24f), darkMat, Quaternion.Euler(18f, 0f, 0f));
            GameObject helmet = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            helmet.name = "RiderHelmet";
            helmet.transform.SetParent(parent, false);
            helmet.transform.localPosition = new Vector3(0f, 1.54f, -0.02f);
            helmet.transform.localScale = new Vector3(0.26f, 0.26f, 0.29f);
            Object.Destroy(helmet.GetComponent<Collider>());
            helmet.GetComponent<Renderer>().sharedMaterial = bodyMat;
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

        private static void AddBox(Transform parent, string name, Vector3 pos, Vector3 scale, Material mat, Quaternion? rot = null)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = scale;
            if (rot.HasValue) go.transform.localRotation = rot.Value;
            Object.Destroy(go.GetComponent<Collider>());
            go.GetComponent<Renderer>().sharedMaterial = mat;
        }

        /// <summary>
        /// Extrudes a 2D (z, y) side silhouette symmetrically across X width into a clean 3D mesh.
        /// </summary>
        private static void CreateExtrudedMesh(Transform parent, string name, Vector2[] profileZY, float widthX, Material mat)
        {
            int n = profileZY.Length;
            float hx = widthX * 0.5f;

            var verts = new System.Collections.Generic.List<Vector3>();
            var tris = new System.Collections.Generic.List<int>();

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
