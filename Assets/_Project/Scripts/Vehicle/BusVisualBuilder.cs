using System.Collections.Generic;
using BusGame.Utils;
using UnityEngine;

namespace BusGame.Vehicle
{
    public struct BuiltBusRig
    {
        public GameObject Root;
        public BusController Controller;
        public BusInputProvider Input;
        public BusLightsAndDoors LightsAndDoors;
        public BusAudioController Audio;
        public Transform CabinCameraAnchor;
        public Transform DriverSeatAnchor;
        public Transform SteeringWheelTransform;
    }

    /// <summary>
    /// Procedurally constructs a detailed 11.5m city bus with exterior bodywork,
    /// transparent URP glass windows, passenger interior (seats, handrails, dashboard, steering wheel),
    /// animated folding doors, working lights, WheelColliders, AntiRollBars, and LODGroup.
    /// </summary>
    public static class BusVisualBuilder
    {
        private static Shader UrpLit => UnityCompat.FindLitShader();

        public static BuiltBusRig CreateCityBus(Vector3 spawnPos, Quaternion spawnRot)
        {
            GameObject root = new GameObject("CityBus");
            root.transform.SetPositionAndRotation(spawnPos, spawnRot);

            Rigidbody rb = root.AddComponent<Rigidbody>();
            rb.mass = 12000f;

            // Materials (deeper metallic automotive clearcoat feel)
            Material bodyPaintMat = MakeMat(new Color(0.08f, 0.30f, 0.62f), 0.86f, 0.28f);   // Metallic Coach Blue
            Material stripeMat = MakeMat(new Color(0.95f, 0.72f, 0.10f), 0.72f, 0.22f);      // Gold transit stripe
            Material roofWhiteMat = MakeMat(new Color(0.92f, 0.93f, 0.95f), 0.62f, 0.10f);
            Material darkTrimMat = MakeMat(new Color(0.14f, 0.15f, 0.17f), 0.35f, 0.2f);
            Material interiorFloorMat = MakeMat(new Color(0.22f, 0.23f, 0.25f), 0.2f, 0f);
            Material seatMat = MakeMat(new Color(0.16f, 0.28f, 0.46f), 0.3f, 0f);
            Material metalPoleMat = MakeMat(new Color(0.85f, 0.78f, 0.18f), 0.8f, 0.85f);
            Material tireMat = MakeMat(new Color(0.08f, 0.08f, 0.09f), 0.2f, 0f);
            Material rimMat = MakeMat(new Color(0.75f, 0.77f, 0.80f), 0.85f, 0.9f);
            Material glassMat = MakeGlassMat();

            var allRenderers = new List<Renderer>();

            // Visual Body Root
            GameObject visual = new GameObject("BusVisual");
            visual.transform.SetParent(root.transform, false);

            // Chassis floor & lower skirt (11.5m long x 2.55m wide)
            AddPart(visual.transform, "FloorDeck", PrimitiveType.Cube, new Vector3(0f, 0.68f, 0f), new Vector3(2.48f, 0.18f, 11.4f), interiorFloorMat, true, allRenderers);
            AddPart(visual.transform, "LowerBodyLeft", PrimitiveType.Cube, new Vector3(-1.22f, 1.05f, 0f), new Vector3(0.08f, 0.85f, 11.4f), bodyPaintMat, true, allRenderers);
            AddPart(visual.transform, "LowerBodyRight", PrimitiveType.Cube, new Vector3(1.22f, 1.05f, 0.2f), new Vector3(0.08f, 0.85f, 10.6f), bodyPaintMat, false, allRenderers);
            AddPart(visual.transform, "GoldStripeLeft", PrimitiveType.Cube, new Vector3(-1.27f, 1.25f, 0f), new Vector3(0.02f, 0.14f, 11.35f), stripeMat, false, allRenderers);
            AddPart(visual.transform, "GoldStripeRight", PrimitiveType.Cube, new Vector3(1.27f, 1.25f, 0.2f), new Vector3(0.02f, 0.14f, 10.55f), stripeMat, false, allRenderers);

            // Front & Rear bumpers + sculpted coach mask, grille, wipers & roof fairing
            AddPart(visual.transform, "FrontBumper", PrimitiveType.Cube, new Vector3(0f, 0.62f, 5.74f), new Vector3(2.50f, 0.30f, 0.24f), darkTrimMat, true, allRenderers);
            AddPart(visual.transform, "FrontLowerMask", PrimitiveType.Cube, new Vector3(0f, 1.08f, 5.68f), new Vector3(2.48f, 0.66f, 0.14f), bodyPaintMat, true, allRenderers);
            AddPart(visual.transform, "FrontGrille", PrimitiveType.Cube, new Vector3(0f, 0.88f, 5.77f), new Vector3(1.28f, 0.22f, 0.05f), darkTrimMat, false, allRenderers);
            AddPart(visual.transform, "FrontChromeBar", PrimitiveType.Cube, new Vector3(0f, 1.18f, 5.76f), new Vector3(1.92f, 0.07f, 0.04f), rimMat, false, allRenderers);
            AddPart(visual.transform, "WiperLeft", PrimitiveType.Cube, new Vector3(-0.52f, 1.56f, 5.71f), new Vector3(0.72f, 0.04f, 0.04f), darkTrimMat, false, allRenderers, Quaternion.Euler(0f, 0f, 18f));
            AddPart(visual.transform, "WiperRight", PrimitiveType.Cube, new Vector3(0.52f, 1.56f, 5.71f), new Vector3(0.72f, 0.04f, 0.04f), darkTrimMat, false, allRenderers, Quaternion.Euler(0f, 0f, -18f));
            AddPart(visual.transform, "FrontHeader", PrimitiveType.Cube, new Vector3(0f, 2.86f, 5.64f), new Vector3(2.48f, 0.44f, 0.18f), bodyPaintMat, false, allRenderers, Quaternion.Euler(8f, 0f, 0f));
            AddPart(visual.transform, "FrontRoofCap", PrimitiveType.Cube, new Vector3(0f, 3.12f, 5.42f), new Vector3(2.46f, 0.18f, 0.56f), roofWhiteMat, false, allRenderers, Quaternion.Euler(14f, 0f, 0f));
            AddPart(visual.transform, "DestinationBoard", PrimitiveType.Cube, new Vector3(0f, 2.88f, 5.74f), new Vector3(1.48f, 0.24f, 0.04f), MakeEmissiveMat(new Color(0.1f, 0.1f, 0.1f), new Color(1f, 0.65f, 0.1f) * 1.8f), false, allRenderers);

            // Wheel arch flares (removes flat box sides)
            AddPart(visual.transform, "ArchFL", PrimitiveType.Cube, new Vector3(-1.26f, 0.72f, 3.2f), new Vector3(0.08f, 0.56f, 1.32f), darkTrimMat, false, allRenderers);
            AddPart(visual.transform, "ArchFR", PrimitiveType.Cube, new Vector3(1.26f, 0.72f, 3.2f), new Vector3(0.08f, 0.56f, 1.32f), darkTrimMat, false, allRenderers);
            AddPart(visual.transform, "ArchRL", PrimitiveType.Cube, new Vector3(-1.26f, 0.72f, -2.6f), new Vector3(0.08f, 0.56f, 1.32f), darkTrimMat, false, allRenderers);
            AddPart(visual.transform, "ArchRR", PrimitiveType.Cube, new Vector3(1.26f, 0.72f, -2.6f), new Vector3(0.08f, 0.56f, 1.32f), darkTrimMat, false, allRenderers);

            AddPart(visual.transform, "RearBumper", PrimitiveType.Cube, new Vector3(0f, 0.62f, -5.74f), new Vector3(2.50f, 0.30f, 0.24f), darkTrimMat, true, allRenderers);
            AddPart(visual.transform, "RearPanel", PrimitiveType.Cube, new Vector3(0f, 1.85f, -5.68f), new Vector3(2.48f, 2.15f, 0.14f), bodyPaintMat, true, allRenderers);
            // Luxury rear smoked glass window + chrome waist trim + center LED brake bar
            AddPart(visual.transform, "RearWindowFrame", PrimitiveType.Cube, new Vector3(0f, 2.26f, -5.76f), new Vector3(2.04f, 0.96f, 0.04f), darkTrimMat, false, allRenderers);
            AddPart(visual.transform, "RearSmokedGlass", PrimitiveType.Cube, new Vector3(0f, 2.26f, -5.78f), new Vector3(1.88f, 0.82f, 0.03f), MakeMat(new Color(0.06f, 0.10f, 0.14f), 0.94f, 0.25f), false, allRenderers);
            AddPart(visual.transform, "RearChromeTrim", PrimitiveType.Cube, new Vector3(0f, 1.72f, -5.76f), new Vector3(2.46f, 0.07f, 0.04f), rimMat, false, allRenderers);
            AddPart(visual.transform, "RearGoldStripe", PrimitiveType.Cube, new Vector3(0f, 1.62f, -5.76f), new Vector3(2.46f, 0.10f, 0.04f), stripeMat, false, allRenderers);
            AddPart(visual.transform, "RearVents", PrimitiveType.Cube, new Vector3(0f, 1.18f, -5.76f), new Vector3(1.42f, 0.42f, 0.04f), darkTrimMat, false, allRenderers);
            AddPart(visual.transform, "RearVentSlats1", PrimitiveType.Cube, new Vector3(0f, 1.28f, -5.79f), new Vector3(1.32f, 0.04f, 0.02f), rimMat, false, allRenderers);
            AddPart(visual.transform, "RearVentSlats2", PrimitiveType.Cube, new Vector3(0f, 1.18f, -5.79f), new Vector3(1.32f, 0.04f, 0.02f), rimMat, false, allRenderers);
            AddPart(visual.transform, "RearVentSlats3", PrimitiveType.Cube, new Vector3(0f, 1.08f, -5.79f), new Vector3(1.32f, 0.04f, 0.02f), rimMat, false, allRenderers);
            AddPart(visual.transform, "RearLicensePlate", PrimitiveType.Cube, new Vector3(0f, 0.80f, -5.79f), new Vector3(0.56f, 0.14f, 0.03f), roofWhiteMat, false, allRenderers);
            AddPart(visual.transform, "RearCenterBrakeBar", PrimitiveType.Cube, new Vector3(0f, 2.94f, -5.79f), new Vector3(0.78f, 0.08f, 0.04f), MakeEmissiveMat(new Color(0.6f, 0.05f, 0.05f), new Color(1f, 0.10f, 0.06f) * 2.2f), false, allRenderers);
            AddPart(visual.transform, "RearSpoiler", PrimitiveType.Cube, new Vector3(0f, 3.08f, -5.74f), new Vector3(2.48f, 0.14f, 0.30f), stripeMat, false, allRenderers);
            // Twin chrome exhaust tailpipes & rear mudflaps
            AddPart(visual.transform, "ExhaustL", PrimitiveType.Cylinder, new Vector3(-0.68f, 0.44f, -5.80f), new Vector3(0.11f, 0.16f, 0.11f), rimMat, false, allRenderers, Quaternion.Euler(90f, 0f, 0f));
            AddPart(visual.transform, "ExhaustR", PrimitiveType.Cylinder, new Vector3(-0.52f, 0.44f, -5.80f), new Vector3(0.11f, 0.16f, 0.11f), rimMat, false, allRenderers, Quaternion.Euler(90f, 0f, 0f));
            AddPart(visual.transform, "MudflapRL", PrimitiveType.Cube, new Vector3(-1.02f, 0.38f, -3.28f), new Vector3(0.52f, 0.40f, 0.04f), darkTrimMat, false, allRenderers);
            AddPart(visual.transform, "MudflapRR", PrimitiveType.Cube, new Vector3( 1.02f, 0.38f, -3.28f), new Vector3(0.52f, 0.40f, 0.04f), darkTrimMat, false, allRenderers);
            // Roof corner clearance markers
            Material redMarker = MakeEmissiveMat(new Color(0.8f, 0.08f, 0.06f), new Color(1f, 0.12f, 0.06f) * 2.0f);
            AddPart(visual.transform, "RoofMarkerRL", PrimitiveType.Cube, new Vector3(-1.08f, 3.08f, -5.89f), new Vector3(0.16f, 0.08f, 0.04f), redMarker, false, allRenderers);
            AddPart(visual.transform, "RoofMarkerRR", PrimitiveType.Cube, new Vector3( 1.08f, 3.08f, -5.89f), new Vector3(0.16f, 0.08f, 0.04f), redMarker, false, allRenderers);
            AddPart(visual.transform, "SideSkirtChromeL", PrimitiveType.Cube, new Vector3(-1.27f, 0.72f, 0.2f), new Vector3(0.02f, 0.06f, 10.6f), rimMat, false, allRenderers);
            AddPart(visual.transform, "SideSkirtChromeR", PrimitiveType.Cube, new Vector3( 1.27f, 0.72f, 0.2f), new Vector3(0.02f, 0.06f, 10.6f), rimMat, false, allRenderers);

            // Roof + twin sculpted AC pods
            AddPart(visual.transform, "Roof", PrimitiveType.Cube, new Vector3(0f, 3.08f, 0f), new Vector3(2.50f, 0.14f, 11.15f), roofWhiteMat, true, allRenderers);
            AddPart(visual.transform, "RoofACUnitFront", PrimitiveType.Cube, new Vector3(0f, 3.24f, 1.4f), new Vector3(1.62f, 0.24f, 2.4f), roofWhiteMat, false, allRenderers);
            AddPart(visual.transform, "RoofACUnitRear", PrimitiveType.Cube, new Vector3(0f, 3.24f, -2.1f), new Vector3(1.56f, 0.22f, 2.1f), roofWhiteMat, false, allRenderers);

            // Window Pillars (Left & Right)
            float[] pillarZ = { -5.55f, -3.5f, -1.3f, 0.9f, 3.1f, 5.55f };
            for (int i = 0; i < pillarZ.Length; i++)
            {
                AddPart(visual.transform, $"PillarL_{i}", PrimitiveType.Cube, new Vector3(-1.22f, 2.25f, pillarZ[i]), new Vector3(0.10f, 1.60f, 0.16f), darkTrimMat, false, allRenderers);
                if (i != 4) // Leave front door bay clear on right side
                    AddPart(visual.transform, $"PillarR_{i}", PrimitiveType.Cube, new Vector3(1.22f, 2.25f, pillarZ[i]), new Vector3(0.10f, 1.60f, 0.16f), darkTrimMat, false, allRenderers);
            }

            // Glass windows (crystal-clear URP glass with no shadow casting so Cabin View is bright in daylight!)
            SetNoShadow(AddPart(visual.transform, "WindshieldGlass", PrimitiveType.Cube, new Vector3(0f, 2.08f, 5.66f), new Vector3(2.34f, 1.25f, 0.03f), glassMat, false, allRenderers));
            SetNoShadow(AddPart(visual.transform, "LeftGlass", PrimitiveType.Cube, new Vector3(-1.22f, 2.22f, 0f), new Vector3(0.03f, 1.38f, 10.9f), glassMat, false, allRenderers));
            SetNoShadow(AddPart(visual.transform, "RightGlassRear", PrimitiveType.Cube, new Vector3(1.22f, 2.22f, -1.0f), new Vector3(0.03f, 1.38f, 8.8f), glassMat, false, allRenderers));

            // Side Mirrors
            AddPart(visual.transform, "MirrorArmL", PrimitiveType.Cube, new Vector3(-1.38f, 2.25f, 5.52f), new Vector3(0.32f, 0.06f, 0.06f), darkTrimMat, false, allRenderers);
            AddPart(visual.transform, "MirrorHeadL", PrimitiveType.Cube, new Vector3(-1.52f, 2.12f, 5.52f), new Vector3(0.10f, 0.34f, 0.18f), darkTrimMat, false, allRenderers);
            AddPart(visual.transform, "MirrorArmR", PrimitiveType.Cube, new Vector3(1.38f, 2.25f, 5.52f), new Vector3(0.32f, 0.06f, 0.06f), darkTrimMat, false, allRenderers);
            AddPart(visual.transform, "MirrorHeadR", PrimitiveType.Cube, new Vector3(1.52f, 2.12f, 5.52f), new Vector3(0.10f, 0.34f, 0.18f), darkTrimMat, false, allRenderers);

            // Interior: Dashboard, Steering Wheel, Driver Seat, Passenger Seats, Grab Poles
            AddPart(visual.transform, "Dashboard", PrimitiveType.Cube, new Vector3(-0.62f, 1.35f, 5.15f), new Vector3(1.05f, 0.55f, 0.55f), darkTrimMat, false, allRenderers);
            AddPart(visual.transform, "DriverSeatBase", PrimitiveType.Cube, new Vector3(-0.66f, 1.05f, 4.35f), new Vector3(0.55f, 0.45f, 0.55f), seatMat, false, allRenderers);
            AddPart(visual.transform, "DriverSeatBack", PrimitiveType.Cube, new Vector3(-0.66f, 1.55f, 4.10f), new Vector3(0.52f, 0.72f, 0.14f), seatMat, false, allRenderers);

            GameObject steerPivot = new GameObject("SteeringWheelPivot");
            steerPivot.transform.SetParent(visual.transform, false);
            steerPivot.transform.localPosition = new Vector3(-0.66f, 1.58f, 4.86f);
            steerPivot.transform.localRotation = Quaternion.Euler(26f, 0f, 0f);
            AddPart(steerPivot.transform, "SteerCol", PrimitiveType.Cylinder, new Vector3(0f, 0f, 0.12f), new Vector3(0.08f, 0.18f, 0.08f), darkTrimMat, false, allRenderers, Quaternion.Euler(90f, 0f, 0f));
            AddPart(steerPivot.transform, "SteerRimTop", PrimitiveType.Cube, new Vector3(0f, 0.21f, 0f), new Vector3(0.32f, 0.04f, 0.04f), darkTrimMat, false, allRenderers);
            AddPart(steerPivot.transform, "SteerRimBottom", PrimitiveType.Cube, new Vector3(0f, -0.21f, 0f), new Vector3(0.32f, 0.04f, 0.04f), darkTrimMat, false, allRenderers);
            AddPart(steerPivot.transform, "SteerRimLeft", PrimitiveType.Cube, new Vector3(-0.21f, 0f, 0f), new Vector3(0.04f, 0.36f, 0.04f), darkTrimMat, false, allRenderers);
            AddPart(steerPivot.transform, "SteerRimRight", PrimitiveType.Cube, new Vector3(0.21f, 0f, 0f), new Vector3(0.04f, 0.36f, 0.04f), darkTrimMat, false, allRenderers);
            AddPart(steerPivot.transform, "SteerCrossbar", PrimitiveType.Cube, new Vector3(0f, 0f, 0f), new Vector3(0.42f, 0.06f, 0.03f), darkTrimMat, false, allRenderers);

            // Passenger Seats (2+2 layout)
            for (int row = 0; row < 6; row++)
            {
                float z = 2.6f - row * 1.25f;
                AddPart(visual.transform, $"SeatL_{row}", PrimitiveType.Cube, new Vector3(-0.78f, 1.12f, z), new Vector3(0.75f, 0.55f, 0.52f), seatMat, false, allRenderers);
                AddPart(visual.transform, $"SeatR_{row}", PrimitiveType.Cube, new Vector3(0.78f, 1.12f, z), new Vector3(0.75f, 0.55f, 0.52f), seatMat, false, allRenderers);
            }
            AddPart(visual.transform, "HandrailLeft", PrimitiveType.Cylinder, new Vector3(-0.42f, 2.55f, 0.2f), new Vector3(0.04f, 4.2f, 0.04f), metalPoleMat, false, allRenderers, Quaternion.Euler(90f, 0f, 0f));
            AddPart(visual.transform, "HandrailRight", PrimitiveType.Cylinder, new Vector3(0.42f, 2.55f, 0.2f), new Vector3(0.04f, 4.2f, 0.04f), metalPoleMat, false, allRenderers, Quaternion.Euler(90f, 0f, 0f));

            // Animated Passenger Doors (Front Right Bay around Z = 4.35)
            GameObject doorA = new GameObject("FrontDoorLeafA");
            doorA.transform.SetParent(visual.transform, false);
            doorA.transform.localPosition = new Vector3(1.22f, 1.72f, 4.02f);
            SetNoShadow(AddPart(doorA.transform, "LeafMeshA", PrimitiveType.Cube, Vector3.zero, new Vector3(0.06f, 1.95f, 0.62f), glassMat, false, allRenderers));

            GameObject doorB = new GameObject("FrontDoorLeafB");
            doorB.transform.SetParent(visual.transform, false);
            doorB.transform.localPosition = new Vector3(1.22f, 1.72f, 4.68f);
            SetNoShadow(AddPart(doorB.transform, "LeafMeshB", PrimitiveType.Cube, Vector3.zero, new Vector3(0.06f, 1.95f, 0.62f), glassMat, false, allRenderers));

            // Lights (Projector Headlights + DRL LEDs, Brake, Reverse, Indicators, Cabin Dome)
            Renderer headL = AddPart(visual.transform, "HeadlightL", PrimitiveType.Cube, new Vector3(-0.92f, 0.92f, 5.75f), new Vector3(0.36f, 0.16f, 0.06f), MakeMat(new Color(0.92f, 0.95f, 0.98f), 0.92f, 0.1f), false, allRenderers).GetComponent<Renderer>();
            Renderer headR = AddPart(visual.transform, "HeadlightR", PrimitiveType.Cube, new Vector3(0.92f, 0.92f, 5.75f), new Vector3(0.36f, 0.16f, 0.06f), MakeMat(new Color(0.92f, 0.95f, 0.98f), 0.92f, 0.1f), false, allRenderers).GetComponent<Renderer>();
            Material drlMat = MakeEmissiveMat(Color.white, new Color(0.95f, 0.97f, 1.0f) * 2.2f);
            AddPart(visual.transform, "DrlStripL", PrimitiveType.Cube, new Vector3(-0.92f, 0.78f, 5.77f), new Vector3(0.38f, 0.045f, 0.04f), drlMat, false, allRenderers);
            AddPart(visual.transform, "DrlStripR", PrimitiveType.Cube, new Vector3( 0.92f, 0.78f, 5.77f), new Vector3(0.38f, 0.045f, 0.04f), drlMat, false, allRenderers);

            Light spotL = CreateSpotLight(visual.transform, "HeadSpotL", new Vector3(-0.92f, 0.92f, 5.86f));
            Light spotR = CreateSpotLight(visual.transform, "HeadSpotR", new Vector3(0.92f, 0.92f, 5.86f));
            Light domeLight = CreatePointLight(visual.transform, "CabinDomeLight", new Vector3(-0.15f, 2.75f, 3.2f));
            domeLight.enabled = true; // Subtle daylight fill so cabin view is never pitch-black

            // Volumetric additive headlight beam cones for unmistakable real headlight presence
            Material beamMat = MakeLightBeamMat();
            GameObject beamL = CreateHeadlightBeamCone(visual.transform, "BeamConeL", new Vector3(-0.92f, 0.90f, 5.85f), beamMat);
            GameObject beamR = CreateHeadlightBeamCone(visual.transform, "BeamConeR", new Vector3( 0.92f, 0.90f, 5.85f), beamMat);

            // Real asphalt-illuminating glow lights for brake lights and turn indicators
            Light brakeGlow = CreateColoredPointLight(visual.transform, "BrakeGlowLight", new Vector3(0f, 1.0f, -6.2f), new Color(1f, 0.08f, 0.05f), 9f, 5.5f);
            Light leftIndGlow = CreateColoredPointLight(visual.transform, "LeftIndGlow", new Vector3(-1.65f, 1.1f, -4.4f), new Color(1f, 0.55f, 0.04f), 8f, 4.8f);
            Light rightIndGlow = CreateColoredPointLight(visual.transform, "RightIndGlow", new Vector3( 1.65f, 1.1f, -4.4f), new Color(1f, 0.55f, 0.04f), 8f, 4.8f);

            // Side luggage bay panel seams + front fog lamps
            for (int lb = 0; lb < 3; lb++)
            {
                float lz = 1.6f - lb * 1.9f;
                AddPart(visual.transform, $"LuggageSeamL_{lb}", PrimitiveType.Cube, new Vector3(-1.268f, 1.00f, lz), new Vector3(0.015f, 0.55f, 0.025f), darkTrimMat, false, allRenderers);
                AddPart(visual.transform, $"LuggageSeamR_{lb}", PrimitiveType.Cube, new Vector3( 1.268f, 1.00f, lz), new Vector3(0.015f, 0.55f, 0.025f), darkTrimMat, false, allRenderers);
            }
            AddPart(visual.transform, "FogLampL", PrimitiveType.Cylinder, new Vector3(-0.92f, 0.62f, 5.86f), new Vector3(0.14f, 0.03f, 0.14f), drlMat, false, allRenderers, Quaternion.Euler(90f, 0f, 0f));
            AddPart(visual.transform, "FogLampR", PrimitiveType.Cylinder, new Vector3( 0.92f, 0.62f, 5.86f), new Vector3(0.14f, 0.03f, 0.14f), drlMat, false, allRenderers, Quaternion.Euler(90f, 0f, 0f));

            Renderer brakeL = AddPart(visual.transform, "BrakeLightL", PrimitiveType.Cube, new Vector3(-0.98f, 1.05f, -5.75f), new Vector3(0.28f, 0.16f, 0.05f), MakeMat(new Color(0.55f, 0.05f, 0.05f), 0.7f, 0f), false, allRenderers).GetComponent<Renderer>();
            Renderer brakeR = AddPart(visual.transform, "BrakeLightR", PrimitiveType.Cube, new Vector3(0.98f, 1.05f, -5.75f), new Vector3(0.28f, 0.16f, 0.05f), MakeMat(new Color(0.55f, 0.05f, 0.05f), 0.7f, 0f), false, allRenderers).GetComponent<Renderer>();
            Renderer revL = AddPart(visual.transform, "ReverseLightL", PrimitiveType.Cube, new Vector3(-0.68f, 1.05f, -5.75f), new Vector3(0.18f, 0.14f, 0.05f), MakeMat(new Color(0.8f, 0.8f, 0.75f), 0.7f, 0f), false, allRenderers).GetComponent<Renderer>();
            Renderer revR = AddPart(visual.transform, "ReverseLightR", PrimitiveType.Cube, new Vector3(0.68f, 1.05f, -5.75f), new Vector3(0.18f, 0.14f, 0.05f), MakeMat(new Color(0.8f, 0.8f, 0.75f), 0.7f, 0f), false, allRenderers).GetComponent<Renderer>();

            Renderer indFL = AddPart(visual.transform, "IndFL", PrimitiveType.Cube, new Vector3(-1.14f, 0.92f, 5.76f), new Vector3(0.22f, 0.16f, 0.06f), MakeMat(new Color(0.55f, 0.30f, 0.04f), 0.7f, 0f), false, allRenderers).GetComponent<Renderer>();
            Renderer indRL = AddPart(visual.transform, "IndRL", PrimitiveType.Cube, new Vector3(-1.10f, 1.32f, -5.78f), new Vector3(0.28f, 0.16f, 0.06f), MakeMat(new Color(0.55f, 0.30f, 0.04f), 0.7f, 0f), false, allRenderers).GetComponent<Renderer>();
            Renderer indSL1 = AddPart(visual.transform, "IndSideL1", PrimitiveType.Cube, new Vector3(-1.28f, 1.02f, 4.45f), new Vector3(0.05f, 0.11f, 0.24f), MakeMat(new Color(0.55f, 0.30f, 0.04f), 0.7f, 0f), false, allRenderers).GetComponent<Renderer>();
            Renderer indSL2 = AddPart(visual.transform, "IndSideL2", PrimitiveType.Cube, new Vector3(-1.28f, 1.02f, -0.4f), new Vector3(0.05f, 0.11f, 0.24f), MakeMat(new Color(0.55f, 0.30f, 0.04f), 0.7f, 0f), false, allRenderers).GetComponent<Renderer>();
            Renderer indSL3 = AddPart(visual.transform, "IndSideL3", PrimitiveType.Cube, new Vector3(-1.28f, 1.02f, -4.6f), new Vector3(0.05f, 0.11f, 0.24f), MakeMat(new Color(0.55f, 0.30f, 0.04f), 0.7f, 0f), false, allRenderers).GetComponent<Renderer>();

            Renderer indFR = AddPart(visual.transform, "IndFR", PrimitiveType.Cube, new Vector3(1.14f, 0.92f, 5.76f), new Vector3(0.22f, 0.16f, 0.06f), MakeMat(new Color(0.55f, 0.30f, 0.04f), 0.7f, 0f), false, allRenderers).GetComponent<Renderer>();
            Renderer indRR = AddPart(visual.transform, "IndRR", PrimitiveType.Cube, new Vector3(1.10f, 1.32f, -5.78f), new Vector3(0.28f, 0.16f, 0.06f), MakeMat(new Color(0.55f, 0.30f, 0.04f), 0.7f, 0f), false, allRenderers).GetComponent<Renderer>();
            Renderer indSR1 = AddPart(visual.transform, "IndSideR1", PrimitiveType.Cube, new Vector3(1.28f, 1.02f, 3.35f), new Vector3(0.05f, 0.11f, 0.24f), MakeMat(new Color(0.55f, 0.30f, 0.04f), 0.7f, 0f), false, allRenderers).GetComponent<Renderer>();
            Renderer indSR2 = AddPart(visual.transform, "IndSideR2", PrimitiveType.Cube, new Vector3(1.28f, 1.02f, -0.4f), new Vector3(0.05f, 0.11f, 0.24f), MakeMat(new Color(0.55f, 0.30f, 0.04f), 0.7f, 0f), false, allRenderers).GetComponent<Renderer>();
            Renderer indSR3 = AddPart(visual.transform, "IndSideR3", PrimitiveType.Cube, new Vector3(1.28f, 1.02f, -4.6f), new Vector3(0.05f, 0.11f, 0.24f), MakeMat(new Color(0.55f, 0.30f, 0.04f), 0.7f, 0f), false, allRenderers).GetComponent<Renderer>();

            // Beveled upper side roof fairing strips (smooth coach shoulder line instead of hard 90-degree box edge)
            AddPart(visual.transform, "RoofBevelL", PrimitiveType.Cube, new Vector3(-1.18f, 3.07f, 0f), new Vector3(0.22f, 0.18f, 11.1f), roofWhiteMat, false, allRenderers, Quaternion.Euler(0f, 0f, 28f));
            AddPart(visual.transform, "RoofBevelR", PrimitiveType.Cube, new Vector3( 1.18f, 3.07f, 0f), new Vector3(0.22f, 0.18f, 11.1f), roofWhiteMat, false, allRenderers, Quaternion.Euler(0f, 0f, -28f));
            AddPart(visual.transform, "WaistWhiteBandL", PrimitiveType.Cube, new Vector3(-1.265f, 1.44f, 0f), new Vector3(0.02f, 0.12f, 11.35f), roofWhiteMat, false, allRenderers);
            AddPart(visual.transform, "WaistWhiteBandR", PrimitiveType.Cube, new Vector3( 1.265f, 1.44f, 0.2f), new Vector3(0.02f, 0.12f, 10.55f), roofWhiteMat, false, allRenderers);

            // Wheels & WheelColliders (Wheelbase ~ 5.8m: Front Z=+3.2, Rear Z=-2.6)
            GameObject wheelColRoot = new GameObject("WheelColliders");
            wheelColRoot.transform.SetParent(root.transform, false);

            WheelCollider wcFL = CreateWheelCollider(wheelColRoot.transform, "WC_FL", new Vector3(-1.05f, 0.52f, 3.2f));
            WheelCollider wcFR = CreateWheelCollider(wheelColRoot.transform, "WC_FR", new Vector3(1.05f, 0.52f, 3.2f));
            WheelCollider wcRL = CreateWheelCollider(wheelColRoot.transform, "WC_RL", new Vector3(-1.02f, 0.52f, -2.6f));
            WheelCollider wcRR = CreateWheelCollider(wheelColRoot.transform, "WC_RR", new Vector3(1.02f, 0.52f, -2.6f));

            Transform visFL = CreateWheelVisual(visual.transform, "WheelVis_FL", new Vector3(-1.05f, 0.52f, 3.2f), dualTire: false, tireMat, rimMat, allRenderers);
            Transform visFR = CreateWheelVisual(visual.transform, "WheelVis_FR", new Vector3(1.05f, 0.52f, 3.2f), dualTire: false, tireMat, rimMat, allRenderers);
            Transform visRL = CreateWheelVisual(visual.transform, "WheelVis_RL", new Vector3(-1.02f, 0.52f, -2.6f), dualTire: true, tireMat, rimMat, allRenderers);
            Transform visRR = CreateWheelVisual(visual.transform, "WheelVis_RR", new Vector3(1.02f, 0.52f, -2.6f), dualTire: true, tireMat, rimMat, allRenderers);

            // Anti-roll bars on front and rear axles
            AntiRollBar frontArb = wheelColRoot.AddComponent<AntiRollBar>();
            frontArb.Configure(wcFL, wcFR, 24000f);
            AntiRollBar rearArb = wheelColRoot.AddComponent<AntiRollBar>();
            rearArb.Configure(wcRL, wcRR, 32000f);

            // Anchors for Driver & Cabin Camera
            GameObject driverAnchor = new GameObject("DriverSeatAnchor");
            driverAnchor.transform.SetParent(visual.transform, false);
            driverAnchor.transform.localPosition = new Vector3(-0.66f, 1.24f, 4.35f);

            GameObject cabinCamAnchor = new GameObject("CabinCameraAnchor");
            cabinCamAnchor.transform.SetParent(visual.transform, false);
            // Positioned just in front of driver eyes so camera sees clearly over steering wheel & dashboard
            cabinCamAnchor.transform.localPosition = new Vector3(-0.66f, 2.06f, 4.62f);

            // LODGroup
            LODGroup lodGroup = root.AddComponent<LODGroup>();
            lodGroup.SetLODs(new[] { new LOD(0.02f, allRenderers.ToArray()) });
            lodGroup.RecalculateBounds();

            // Components
            BusInputProvider input = root.AddComponent<BusInputProvider>();
            BusLightsAndDoors lights = root.AddComponent<BusLightsAndDoors>();
            lights.BindParts(
                new[] { spotL, spotR }, domeLight,
                new[] { headL, headR },
                new[] { brakeL, brakeR },
                new[] { revL, revR },
                new[] { indFL, indRL, indSL1, indSL2, indSL3 },
                new[] { indFR, indRR, indSR1, indSR2, indSR3 },
                doorA.transform, doorB.transform,
                input);
            lights.BindGlowExtras(new[] { beamL, beamR }, brakeGlow, leftIndGlow, rightIndGlow);

            BusController controller = root.AddComponent<BusController>();
            controller.BindParts(
                wcFL, wcFR, wcRL, wcRR,
                visFL, visFR, visRL, visRR,
                steerPivot.transform,
                input,
                lights);

            BusAudioController audio = root.AddComponent<BusAudioController>();
            root.AddComponent<BusCrashFeedback>();

            return new BuiltBusRig
            {
                Root = root,
                Controller = controller,
                Input = input,
                LightsAndDoors = lights,
                Audio = audio,
                CabinCameraAnchor = cabinCamAnchor.transform,
                DriverSeatAnchor = driverAnchor.transform,
                SteeringWheelTransform = steerPivot.transform
            };
        }

        private static GameObject AddPart(
            Transform parent, string name, PrimitiveType type,
            Vector3 localPos, Vector3 localScale, Material mat, bool keepCollider,
            List<Renderer> renderers, Quaternion? localRot = null)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = localScale;
            if (localRot.HasValue) go.transform.localRotation = localRot.Value;

            if (!keepCollider)
            {
                Collider col = go.GetComponent<Collider>();
                if (col != null) Object.Destroy(col);
            }

            Renderer r = go.GetComponent<Renderer>();
            if (r != null)
            {
                r.sharedMaterial = mat;
                renderers.Add(r);
            }
            return go;
        }

        private static WheelCollider CreateWheelCollider(Transform parent, string name, Vector3 localPos)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;

            WheelCollider wc = go.AddComponent<WheelCollider>();
            wc.mass = 95f;
            wc.radius = 0.52f;
            wc.wheelDampingRate = 1.2f;
            wc.suspensionDistance = 0.24f;
            wc.forceAppPointDistance = 0.1f;

            JointSpring spring = wc.suspensionSpring;
            spring.spring = 195000f;
            spring.damper = 16500f;
            spring.targetPosition = 0.5f;
            wc.suspensionSpring = spring;

            WheelFrictionCurve fwd = wc.forwardFriction;
            fwd.stiffness = 1.35f;
            wc.forwardFriction = fwd;

            WheelFrictionCurve side = wc.sidewaysFriction;
            side.stiffness = 1.45f;
            wc.sidewaysFriction = side;

            return wc;
        }

        private static Transform CreateWheelVisual(
            Transform parent, string name, Vector3 localPos, bool dualTire,
            Material tireMat, Material rimMat, List<Renderer> renderers)
        {
            GameObject pivot = new GameObject(name);
            pivot.transform.SetParent(parent, false);
            pivot.transform.localPosition = localPos;

            float width = dualTire ? 0.52f : 0.30f;
            AddPart(pivot.transform, "Tire", PrimitiveType.Cylinder, Vector3.zero, new Vector3(1.04f, width * 0.5f, 1.04f), tireMat, false, renderers, Quaternion.Euler(0f, 0f, 90f));
            AddPart(pivot.transform, "Rim", PrimitiveType.Cylinder, Vector3.zero, new Vector3(0.58f, width * 0.52f, 0.58f), rimMat, false, renderers, Quaternion.Euler(0f, 0f, 90f));

            return pivot.transform;
        }

        private static void SetNoShadow(GameObject go)
        {
            if (go == null) return;
            Renderer r = go.GetComponent<Renderer>();
            if (r != null)
            {
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
            }
        }

        private static Light CreateSpotLight(Transform parent, string name, Vector3 localPos)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            // Aim beams slightly downward so headlights illuminate the road asphalt ahead
            go.transform.localRotation = Quaternion.Euler(8f, 0f, 0f);
            Light l = go.AddComponent<Light>();
            l.type = LightType.Spot;
            l.range = 85f;
            l.spotAngle = 68f;
            l.intensity = 9.5f;
            l.color = new Color(1f, 0.95f, 0.84f);
            l.enabled = false;
            return l;
        }

        private static Light CreatePointLight(Transform parent, string name, Vector3 localPos)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            Light l = go.AddComponent<Light>();
            l.type = LightType.Point;
            l.range = 9f;
            l.intensity = 1.6f;
            l.color = new Color(1f, 0.95f, 0.88f);
            l.enabled = false;
            return l;
        }

        private static Light CreateColoredPointLight(Transform parent, string name, Vector3 localPos, Color color, float range, float intensity)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            Light l = go.AddComponent<Light>();
            l.type = LightType.Point;
            l.range = range;
            l.intensity = intensity;
            l.color = color;
            l.enabled = false;
            return l;
        }

        private static GameObject CreateHeadlightBeamCone(Transform parent, string name, Vector3 localPos, Material beamMat)
        {
            GameObject root = new GameObject(name);
            root.transform.SetParent(parent, false);
            root.transform.localPosition = localPos;
            root.transform.localRotation = Quaternion.Euler(6f, 0f, 0f);

            // Build open tapered cone mesh along +Z (0..18m)
            const int segs = 12;
            const float len = 18f;
            const float rNear = 0.22f;
            const float rFar = 3.2f;
            var verts = new Vector3[segs * 2];
            var uvs = new Vector2[segs * 2];
            var tris = new int[segs * 6];
            for (int i = 0; i < segs; i++)
            {
                float a = (i / (float)segs) * Mathf.PI * 2f;
                float cx = Mathf.Cos(a);
                float cy = Mathf.Sin(a);
                verts[i * 2] = new Vector3(cx * rNear, cy * rNear, 0f);
                verts[i * 2 + 1] = new Vector3(cx * rFar, cy * rFar, len);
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

            GameObject cone = new GameObject("ConeMesh");
            cone.transform.SetParent(root.transform, false);
            cone.AddComponent<MeshFilter>().sharedMesh = m;
            MeshRenderer r = cone.AddComponent<MeshRenderer>();
            r.sharedMaterial = beamMat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            root.SetActive(false);
            return root;
        }

        private static Material MakeLightBeamMat()
        {
            const int s = 64;
            var tex = new Texture2D(1, s, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < s; y++)
            {
                float t = y / (float)(s - 1);
                float a = Mathf.Pow(1f - t, 1.8f) * 0.28f;
                tex.SetPixel(0, y, new Color(1f, 0.96f, 0.84f, a));
            }
            tex.Apply();

            Shader sh = UnityCompat.FindParticleShader();
            Material mat = UnityCompat.CreateSafeMaterial(sh);
            mat.mainTexture = tex;
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", new Color(1f, 0.96f, 0.84f, 0.35f));
            mat.color = new Color(1f, 0.96f, 0.84f, 0.35f);
            if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
            if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", 2f); // Additive
            if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 0f);
            if (mat.HasProperty("_Cull")) mat.SetInt("_Cull", (int)UnityEngine.Rendering.CullMode.Off);
            if (mat.HasProperty("_SrcBlend")) mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            if (mat.HasProperty("_DstBlend")) mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.One);
            mat.SetOverrideTag("RenderType", "Transparent");
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent + 3;
            return mat;
        }

        private static Material MakeMat(Color color, float smoothness, float metallic)
        {
            return UnityCompat.CreateSafeLitMaterial(color, smoothness, metallic, instancing: true);
        }

        private static Material MakeEmissiveMat(Color baseColor, Color emission)
        {
            Material m = MakeMat(baseColor, 0.4f, 0f);
            m.EnableKeyword("_EMISSION");
            if (m.HasProperty("_EmissionColor")) m.SetColor("_EmissionColor", emission);
            return m;
        }

        private static Material MakeGlassMat()
        {
            Material m = UnityCompat.CreateSafeMaterial(UrpLit);
            // Ultra-clear tinted automotive glass so sunlight pours into Cabin View
            Color tint = new Color(0.72f, 0.86f, 0.94f, 0.14f);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", tint);
            m.color = tint;
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.94f);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0.05f);
            if (m.HasProperty("_Surface")) m.SetFloat("_Surface", 1f);
            if (m.HasProperty("_Blend")) m.SetFloat("_Blend", 0f);
            if (m.HasProperty("_ZWrite")) m.SetFloat("_ZWrite", 0f);
            if (m.HasProperty("_Cull")) m.SetInt("_Cull", (int)UnityEngine.Rendering.CullMode.Off);
            if (m.HasProperty("_AlphaClip")) m.SetFloat("_AlphaClip", 0f);
            if (m.HasProperty("_SrcBlend")) m.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            if (m.HasProperty("_DstBlend")) m.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            m.SetOverrideTag("RenderType", "Transparent");
            m.DisableKeyword("_ALPHATEST_ON");
            m.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            return m;
        }
    }
}
