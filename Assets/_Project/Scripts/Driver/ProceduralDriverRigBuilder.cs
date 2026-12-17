using BusGame.Vehicle;
using UnityEngine;

namespace BusGame.Driver
{
    /// <summary>
    /// Builds an articulated seated humanoid driver inside the bus cab with uniform shirt,
    /// skin, hair, eyelids, arms, forearms, hands, and legs ready for DriverController IK.
    /// </summary>
    public static class ProceduralDriverRigBuilder
    {
        private static Shader UrpLit => Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");

        public static DriverController SpawnDriverInBus(BuiltBusRig busRig)
        {
            GameObject driverRoot = new GameObject("BusDriver");
            driverRoot.transform.SetParent(busRig.DriverSeatAnchor, false);
            driverRoot.transform.localPosition = Vector3.zero;
            driverRoot.transform.localRotation = Quaternion.identity;

            Material shirtMat = MakeMat(new Color(0.18f, 0.42f, 0.64f), 0.2f);
            Material pantsMat = MakeMat(new Color(0.12f, 0.14f, 0.18f), 0.15f);
            Material skinMat = MakeMat(new Color(0.76f, 0.56f, 0.44f), 0.25f);
            Material hairMat = MakeMat(new Color(0.10f, 0.08f, 0.07f), 0.3f);
            Material shoeMat = MakeMat(new Color(0.08f, 0.08f, 0.09f), 0.35f);

            // Pelvis / Hips
            CreateLimbMesh(driverRoot.transform, "Pelvis", PrimitiveType.Cube, new Vector3(0f, 0.08f, 0f), new Vector3(0.34f, 0.16f, 0.24f), pantsMat);

            // Seated Legs
            CreateLimbMesh(driverRoot.transform, "ThighL", PrimitiveType.Capsule, new Vector3(-0.11f, 0.06f, 0.20f), new Vector3(0.13f, 0.22f, 0.13f), pantsMat, Quaternion.Euler(86f, 0f, 0f));
            CreateLimbMesh(driverRoot.transform, "ThighR", PrimitiveType.Capsule, new Vector3(0.11f, 0.06f, 0.20f), new Vector3(0.13f, 0.22f, 0.13f), pantsMat, Quaternion.Euler(86f, 0f, 0f));
            CreateLimbMesh(driverRoot.transform, "ShinL", PrimitiveType.Capsule, new Vector3(-0.11f, -0.18f, 0.39f), new Vector3(0.11f, 0.22f, 0.11f), pantsMat, Quaternion.Euler(12f, 0f, 0f));
            CreateLimbMesh(driverRoot.transform, "ShinR", PrimitiveType.Capsule, new Vector3(0.11f, -0.18f, 0.39f), new Vector3(0.11f, 0.22f, 0.11f), pantsMat, Quaternion.Euler(12f, 0f, 0f));
            CreateLimbMesh(driverRoot.transform, "ShoeL", PrimitiveType.Cube, new Vector3(-0.11f, -0.40f, 0.44f), new Vector3(0.11f, 0.08f, 0.22f), shoeMat);
            CreateLimbMesh(driverRoot.transform, "ShoeR", PrimitiveType.Cube, new Vector3(0.11f, -0.40f, 0.44f), new Vector3(0.11f, 0.08f, 0.22f), shoeMat);

            // Chest / Torso
            GameObject chest = new GameObject("Chest");
            chest.transform.SetParent(driverRoot.transform, false);
            chest.transform.localPosition = new Vector3(0f, 0.36f, -0.02f);
            CreateLimbMesh(chest.transform, "TorsoMesh", PrimitiveType.Cube, Vector3.zero, new Vector3(0.38f, 0.44f, 0.22f), shirtMat);
            CreateLimbMesh(chest.transform, "Collar", PrimitiveType.Cylinder, new Vector3(0f, 0.24f, 0f), new Vector3(0.13f, 0.05f, 0.13f), skinMat);

            // Head & Face
            GameObject headPivot = new GameObject("Head");
            headPivot.transform.SetParent(chest.transform, false);
            headPivot.transform.localPosition = new Vector3(0f, 0.35f, 0.02f);
            CreateLimbMesh(headPivot.transform, "Skull", PrimitiveType.Sphere, Vector3.zero, new Vector3(0.21f, 0.24f, 0.22f), skinMat);
            CreateLimbMesh(headPivot.transform, "HairCap", PrimitiveType.Sphere, new Vector3(0f, 0.04f, -0.02f), new Vector3(0.215f, 0.18f, 0.225f), hairMat);
            CreateLimbMesh(headPivot.transform, "Nose", PrimitiveType.Cube, new Vector3(0f, -0.01f, 0.11f), new Vector3(0.03f, 0.045f, 0.03f), skinMat);

            Material eyeMat = MakeMat(new Color(0.06f, 0.06f, 0.07f), 0.7f);
            CreateLimbMesh(headPivot.transform, "EyeL", PrimitiveType.Sphere, new Vector3(-0.042f, 0.02f, 0.098f), new Vector3(0.025f, 0.025f, 0.015f), eyeMat);
            CreateLimbMesh(headPivot.transform, "EyeR", PrimitiveType.Sphere, new Vector3(0.042f, 0.02f, 0.098f), new Vector3(0.025f, 0.025f, 0.015f), eyeMat);

            GameObject lidL = CreateLimbMesh(headPivot.transform, "EyelidL", PrimitiveType.Cube, new Vector3(-0.042f, 0.026f, 0.104f), new Vector3(0.036f, 0.01f, 0.02f), skinMat);
            GameObject lidR = CreateLimbMesh(headPivot.transform, "EyelidR", PrimitiveType.Cube, new Vector3(0.042f, 0.026f, 0.104f), new Vector3(0.036f, 0.01f, 0.02f), skinMat);

            // Articulated Arms (UpperArm -> Forearm -> Hand)
            var (lu, lf, lh) = CreateArmChain(chest.transform, "Left", new Vector3(-0.22f, 0.16f, 0.02f), shirtMat, skinMat);
            var (ru, rf, rh) = CreateArmChain(chest.transform, "Right", new Vector3(0.22f, 0.16f, 0.02f), shirtMat, skinMat);

            var skeleton = new DriverSkeletonRefs
            {
                Root = driverRoot.transform,
                Chest = chest.transform,
                Head = headPivot.transform,
                LeftEyelid = lidL.transform,
                RightEyelid = lidR.transform,
                LeftUpperArm = lu,
                LeftForearm = lf,
                LeftHand = lh,
                RightUpperArm = ru,
                RightForearm = rf,
                RightHand = rh
            };

            DriverController controller = driverRoot.AddComponent<DriverController>();
            controller.Initialize(busRig.Controller, busRig.SteeringWheelTransform, skeleton);
            return controller;
        }

        private static (Transform upper, Transform forearm, Transform hand) CreateArmChain(
            Transform parent, string side, Vector3 shoulderPos, Material sleeveMat, Material skinMat)
        {
            GameObject upper = new GameObject($"{side}UpperArm");
            upper.transform.SetParent(parent, false);
            upper.transform.localPosition = shoulderPos;
            CreateLimbMesh(upper.transform, "Sleeve", PrimitiveType.Capsule, new Vector3(0f, -0.14f, 0f), new Vector3(0.085f, 0.14f, 0.085f), sleeveMat);

            GameObject forearm = new GameObject($"{side}Forearm");
            forearm.transform.SetParent(parent, false);
            forearm.transform.localPosition = shoulderPos + new Vector3(0f, -0.28f, 0f);
            CreateLimbMesh(forearm.transform, "ForearmMesh", PrimitiveType.Capsule, new Vector3(0f, -0.13f, 0f), new Vector3(0.072f, 0.13f, 0.072f), skinMat);

            GameObject hand = new GameObject($"{side}Hand");
            hand.transform.SetParent(parent, false);
            CreateLimbMesh(hand.transform, "HandMesh", PrimitiveType.Sphere, Vector3.zero, new Vector3(0.08f, 0.08f, 0.09f), skinMat);

            return (upper.transform, forearm.transform, hand.transform);
        }

        private static GameObject CreateLimbMesh(
            Transform parent, string name, PrimitiveType type,
            Vector3 localPos, Vector3 localScale, Material mat, Quaternion? localRot = null)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = localScale;
            if (localRot.HasValue) go.transform.localRotation = localRot.Value;

            Collider col = go.GetComponent<Collider>();
            if (col != null) Object.Destroy(col);

            Renderer r = go.GetComponent<Renderer>();
            if (r != null) r.sharedMaterial = mat;
            return go;
        }

        private static Material MakeMat(Color color, float smoothness)
        {
            Material m = new Material(UrpLit) { enableInstancing = true };
            m.SetColor("_BaseColor", color);
            m.color = color;
            m.SetFloat("_Smoothness", smoothness);
            return m;
        }
    }
}
