using System.Collections.Generic;
using BusGame.Utils;
using UnityEngine;
using UnityEngine.Rendering;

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
    /// 100% pure-code procedural City Bus builder (zero downloaded models):
    /// - Smooth rounded two-tone metallic clearcoat body shell, curved roof crown &amp; bumpers
    /// - Curved panoramic windscreen, smoked flush side/rear glass &amp; rounded wheel arches
    /// - Lathed 24-segment rotating wheels with matte rubber tires &amp; deep-dish alloy rims (dual rear)
    /// - Wing mirrors with reflective glass, crisp IND number plates, LED destination board &amp; opening doors
    /// - Curved cockpit dashboard, LIVE working speedometer/RPM dials, tubular torus steering wheel,
    ///   sculpted ergonomic seats, vertical stanchions/overhead handrails, and windscreen-mounted wipers
    /// - 2 real headlamp Spot lights (no fake transparent cones) &amp; 3-level LODGroup for mobile >= 30 FPS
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

            // Realistic PBR Materials (paint, clear glass, rubber, brushed chrome/alloy, interior leather/fabric)
            Material paintBlue = MakeMat(new Color(0.06f, 0.28f, 0.60f), 0.88f, 0.34f);     // Metallic clearcoat sapphire blue
            Material paintWhite = MakeMat(new Color(0.93f, 0.94f, 0.96f), 0.82f, 0.16f);    // Pearl clearcoat upper body/roof
            Material accentGold = MakeMat(new Color(0.95f, 0.72f, 0.10f), 0.78f, 0.26f);    // Transit gold swoop stripe
            Material darkRubber = MakeMat(new Color(0.07f, 0.075f, 0.08f), 0.22f, 0.0f);    // Matte vulcanized tire rubber
            Material darkTrim = MakeMat(new Color(0.12f, 0.13f, 0.15f), 0.38f, 0.22f);      // Matte bumper/pillar trim
            Material chromeMat = MakeMat(new Color(0.84f, 0.86f, 0.90f), 0.94f, 0.94f);     // Polished chrome/mirrors/rims
            Material mirrorGlassMat = MakeMat(new Color(0.76f, 0.82f, 0.88f), 0.98f, 0.96f);// Reflective mirror glass
            Material dashMat = MakeMat(new Color(0.14f, 0.15f, 0.17f), 0.34f, 0.08f);       // Textured dark vinyl dashboard
            Material floorMat = MakeMat(new Color(0.20f, 0.21f, 0.23f), 0.24f, 0.0f);       // Non-slip transit floor
            Material seatFabric = MakeMat(new Color(0.14f, 0.29f, 0.48f), 0.28f, 0.0f);     // Upholstered transit seats
            Material seatHeadrest = MakeMat(new Color(0.22f, 0.40f, 0.62f), 0.32f, 0.0f);   // Headrest trim
            Material railYellow = MakeMat(new Color(0.94f, 0.74f, 0.12f), 0.76f, 0.58f);    // Powder-coated yellow handrails
            Material glassClear = MakeGlassMat(new Color(0.72f, 0.86f, 0.94f, 0.14f));      // Bright daylight Cabin View glass
            Material glassSmoked = MakeMat(new Color(0.06f, 0.10f, 0.15f), 0.94f, 0.24f);   // Rear smoked coach window
            Material plateMat = MakeTexturedMat(BusMeshPrimitives.CreateNumberPlateTexture(), 0.55f, 0.08f);
            Material spdDialMat = MakeTexturedMat(BusMeshPrimitives.CreateGaugeDialTexture(isRpm: false), 0.65f, 0.05f);
            Material rpmDialMat = MakeTexturedMat(BusMeshPrimitives.CreateGaugeDialTexture(isRpm: true), 0.65f, 0.05f);
            Material redNeedleMat = MakeEmissiveMat(new Color(1f, 0.15f, 0.08f), new Color(1f, 0.18f, 0.08f) * 1.6f);
            Material drlMat = MakeEmissiveMat(Color.white, new Color(0.95f, 0.97f, 1.0f) * 2.2f);
            Material destBoardMat = MakeEmissiveMat(new Color(0.08f, 0.08f, 0.08f), new Color(1f, 0.68f, 0.12f) * 2.0f);

            var lod0Exterior = new List<Renderer>();
            var lod0Interior = new List<Renderer>();

            GameObject visual = new GameObject("BusVisual");
            visual.transform.SetParent(root.transform, false);

            // Solid chassis collision box (separate from rounded visual shell)
            AddPart(visual.transform, "ChassisColliderDeck", PrimitiveType.Cube, new Vector3(0f, 0.72f, 0f), new Vector3(2.44f, 0.18f, 11.4f), floorMat, true, lod0Interior);

            // ------------------------------------------------------------
            // 1. SMOOTH ROUNDED EXTERIOR SHELL (Lofted rounded profiles!)
            // ------------------------------------------------------------
            // Lower sculpted sapphire-blue skirt (beveled bottom & waist edges)
            Vector2[] skirtProfile =
            {
                new Vector2(-5.70f, 0.52f), new Vector2(-5.76f, 0.78f), new Vector2(-5.74f, 1.46f),
                new Vector2( 5.66f, 1.46f), new Vector2( 5.78f, 1.18f), new Vector2( 5.76f, 0.76f),
                new Vector2( 5.68f, 0.52f)
            };
            Mesh leftSkirtMesh = BusMeshPrimitives.CreateSideProfileShell("SkirtL", skirtProfile, 0.12f, 0.04f);
            AddMesh(visual.transform, "LowerSkirtL", leftSkirtMesh, new Vector3(-1.21f, 0f, 0f), Quaternion.identity, paintBlue, lod0Exterior);

            // Right skirt leaves front boarding doorway (Z = 3.65..5.00) open!
            Vector2[] rightSkirtRear =
            {
                new Vector2(-5.70f, 0.52f), new Vector2(-5.76f, 0.78f), new Vector2(-5.74f, 1.46f),
                new Vector2( 3.65f, 1.46f), new Vector2( 3.65f, 0.52f)
            };
            AddMesh(visual.transform, "LowerSkirtR_Main", BusMeshPrimitives.CreateSideProfileShell("SkirtRMain", rightSkirtRear, 0.12f, 0.04f), new Vector3(1.21f, 0f, 0f), Quaternion.identity, paintBlue, lod0Exterior);
            Vector2[] rightSkirtFront =
            {
                new Vector2(5.00f, 0.52f), new Vector2(5.00f, 1.46f),
                new Vector2(5.66f, 1.46f), new Vector2(5.78f, 1.18f), new Vector2(5.76f, 0.76f), new Vector2(5.68f, 0.52f)
            };
            AddMesh(visual.transform, "LowerSkirtR_Front", BusMeshPrimitives.CreateSideProfileShell("SkirtRFront", rightSkirtFront, 0.12f, 0.04f), new Vector3(1.21f, 0f, 0f), Quaternion.identity, paintBlue, lod0Exterior);

            // Sculpted two-tone transit stripes curving along both sides
            AddPart(visual.transform, "GoldBeltL", PrimitiveType.Cube, new Vector3(-1.275f, 1.38f, -0.02f), new Vector3(0.025f, 0.12f, 11.2f), accentGold, false, lod0Exterior);
            AddPart(visual.transform, "WhiteBeltL", PrimitiveType.Cube, new Vector3(-1.272f, 1.50f, -0.02f), new Vector3(0.022f, 0.10f, 11.2f), paintWhite, false, lod0Exterior);
            AddPart(visual.transform, "GoldBeltR", PrimitiveType.Cube, new Vector3( 1.275f, 1.38f, -1.04f), new Vector3(0.025f, 0.12f, 9.25f), accentGold, false, lod0Exterior);
            AddPart(visual.transform, "WhiteBeltR", PrimitiveType.Cube, new Vector3( 1.272f, 1.50f, -1.04f), new Vector3(0.022f, 0.10f, 9.25f), paintWhite, false, lod0Exterior);

            // Smooth rounded aerodynamic roof crown (lofted cross-section with gentle front & rear taper!)
            var roofRings = new Vector2[][]
            {
                BusMeshPrimitives.RoundedRectProfile(2.26f, 0.24f, 0.11f, 3.04f, 4),
                BusMeshPrimitives.RoundedRectProfile(2.50f, 0.36f, 0.16f, 3.08f, 4),
                BusMeshPrimitives.RoundedRectProfile(2.52f, 0.38f, 0.17f, 3.10f, 4),
                BusMeshPrimitives.RoundedRectProfile(2.50f, 0.36f, 0.16f, 3.06f, 4),
                BusMeshPrimitives.RoundedRectProfile(2.24f, 0.24f, 0.11f, 2.98f, 4)
            };
            float[] roofZs = { -5.78f, -5.20f, 0.0f, 5.10f, 5.72f };
            AddMesh(visual.transform, "RoundedRoofCrown", BusMeshPrimitives.CreateLoftedBody("RoofCrown", roofRings, roofZs), Vector3.zero, Quaternion.identity, paintWhite, lod0Exterior);

            // Sculpted rounded front & rear bumper shells (no boxy slabs!)
            var fBumperRings = new Vector2[][]
            {
                BusMeshPrimitives.RoundedRectProfile(2.50f, 0.44f, 0.12f, 0.68f, 3),
                BusMeshPrimitives.RoundedRectProfile(2.44f, 0.40f, 0.14f, 0.66f, 3),
                BusMeshPrimitives.RoundedRectProfile(2.16f, 0.32f, 0.13f, 0.64f, 3)
            };
            AddMesh(visual.transform, "FrontBumperRounded", BusMeshPrimitives.CreateLoftedBody("FrontBumper", fBumperRings, new[] { 5.42f, 5.74f, 5.88f }), Vector3.zero, Quaternion.identity, darkTrim, lod0Exterior);

            var rBumperRings = new Vector2[][]
            {
                BusMeshPrimitives.RoundedRectProfile(2.16f, 0.32f, 0.13f, 0.64f, 3),
                BusMeshPrimitives.RoundedRectProfile(2.44f, 0.40f, 0.14f, 0.66f, 3),
                BusMeshPrimitives.RoundedRectProfile(2.50f, 0.44f, 0.12f, 0.68f, 3)
            };
            AddMesh(visual.transform, "RearBumperRounded", BusMeshPrimitives.CreateLoftedBody("RearBumper", rBumperRings, new[] { -5.88f, -5.74f, -5.42f }), Vector3.zero, Quaternion.identity, darkTrim, lod0Exterior);

            // Rounded aerodynamic roof AC pods
            var acRings = new Vector2[][]
            {
                BusMeshPrimitives.RoundedRectProfile(1.38f, 0.18f, 0.08f, 3.30f, 3),
                BusMeshPrimitives.RoundedRectProfile(1.66f, 0.28f, 0.12f, 3.35f, 3),
                BusMeshPrimitives.RoundedRectProfile(1.66f, 0.28f, 0.12f, 3.35f, 3),
                BusMeshPrimitives.RoundedRectProfile(1.36f, 0.18f, 0.08f, 3.30f, 3)
            };
            AddMesh(visual.transform, "RoofACFront", BusMeshPrimitives.CreateLoftedBody("RoofACF", acRings, new[] { 0.1f, 0.55f, 2.35f, 2.75f }), Vector3.zero, Quaternion.identity, paintWhite, lod0Exterior);
            AddMesh(visual.transform, "RoofACRear", BusMeshPrimitives.CreateLoftedBody("RoofACR", acRings, new[] { -3.2f, -2.75f, -1.0f, -0.6f }), Vector3.zero, Quaternion.identity, paintWhite, lod0Exterior);

            // Sculpted curved front nose mask + grille + chrome bar + rear panel
            AddPart(visual.transform, "FrontMask", PrimitiveType.Cube, new Vector3(0f, 1.12f, 5.70f), new Vector3(2.44f, 0.68f, 0.18f), paintBlue, true, lod0Exterior);
            AddPart(visual.transform, "FrontGrille", PrimitiveType.Cube, new Vector3(0f, 0.90f, 5.80f), new Vector3(1.26f, 0.24f, 0.05f), darkTrim, false, lod0Exterior);
            AddPart(visual.transform, "FrontChromeBar", PrimitiveType.Cube, new Vector3(0f, 1.22f, 5.80f), new Vector3(1.94f, 0.07f, 0.04f), chromeMat, false, lod0Exterior);
            AddPart(visual.transform, "FrontHeader", PrimitiveType.Cube, new Vector3(0f, 2.78f, 5.62f), new Vector3(2.44f, 0.42f, 0.22f), paintBlue, false, lod0Exterior, Quaternion.Euler(10f, 0f, 0f));
            AddPart(visual.transform, "DestinationBoard", PrimitiveType.Cube, new Vector3(0f, 2.80f, 5.75f), new Vector3(1.48f, 0.22f, 0.04f), destBoardMat, false, lod0Exterior, Quaternion.Euler(10f, 0f, 0f));

            AddPart(visual.transform, "RearPanel", PrimitiveType.Cube, new Vector3(0f, 1.84f, -5.68f), new Vector3(2.46f, 2.12f, 0.16f), paintBlue, true, lod0Exterior);
            AddPart(visual.transform, "RearGoldStripe", PrimitiveType.Cube, new Vector3(0f, 1.56f, -5.77f), new Vector3(2.42f, 0.11f, 0.04f), accentGold, false, lod0Exterior);
            AddPart(visual.transform, "RearChromeTrim", PrimitiveType.Cube, new Vector3(0f, 1.66f, -5.77f), new Vector3(2.42f, 0.06f, 0.04f), chromeMat, false, lod0Exterior);
            AddPart(visual.transform, "RearVents", PrimitiveType.Cube, new Vector3(0f, 1.18f, -5.77f), new Vector3(1.40f, 0.42f, 0.04f), darkTrim, false, lod0Exterior);
            AddPart(visual.transform, "RearVentSlat1", PrimitiveType.Cube, new Vector3(0f, 1.28f, -5.80f), new Vector3(1.30f, 0.035f, 0.02f), chromeMat, false, lod0Exterior);
            AddPart(visual.transform, "RearVentSlat2", PrimitiveType.Cube, new Vector3(0f, 1.18f, -5.80f), new Vector3(1.30f, 0.035f, 0.02f), chromeMat, false, lod0Exterior);
            AddPart(visual.transform, "RearVentSlat3", PrimitiveType.Cube, new Vector3(0f, 1.08f, -5.80f), new Vector3(1.30f, 0.035f, 0.02f), chromeMat, false, lod0Exterior);
            AddPart(visual.transform, "RearSpoiler", PrimitiveType.Cube, new Vector3(0f, 3.04f, -5.76f), new Vector3(2.42f, 0.13f, 0.28f), accentGold, false, lod0Exterior);
            AddPart(visual.transform, "RearCenterBrakeBar", PrimitiveType.Cube, new Vector3(0f, 2.92f, -5.80f), new Vector3(0.84f, 0.08f, 0.04f), MakeEmissiveMat(new Color(0.6f, 0.05f, 0.05f), new Color(1f, 0.10f, 0.06f) * 2.4f), false, lod0Exterior);
            AddPart(visual.transform, "ExhaustL", PrimitiveType.Cylinder, new Vector3(-0.72f, 0.42f, -5.86f), new Vector3(0.11f, 0.18f, 0.11f), chromeMat, false, lod0Exterior, Quaternion.Euler(90f, 0f, 0f));
            AddPart(visual.transform, "ExhaustR", PrimitiveType.Cylinder, new Vector3(-0.56f, 0.42f, -5.86f), new Vector3(0.11f, 0.18f, 0.11f), chromeMat, false, lod0Exterior, Quaternion.Euler(90f, 0f, 0f));

            // Crisp IND transit number plates (front & rear)
            AddPart(visual.transform, "FrontPlate", PrimitiveType.Cube, new Vector3(0f, 0.66f, 5.89f), new Vector3(0.58f, 0.145f, 0.03f), plateMat, false, lod0Exterior);
            AddPart(visual.transform, "RearPlate", PrimitiveType.Cube, new Vector3(0f, 0.78f, -5.82f), new Vector3(0.58f, 0.145f, 0.03f), plateMat, false, lod0Exterior);

            // ------------------------------------------------------------
            // 2. CURVED PANORAMIC WINDSCREEN, SIDE GLASS & PILLARS
            // ------------------------------------------------------------
            Mesh windshieldMesh = BusMeshPrimitives.CreateCurvedGlassPanel("PanoramicWindshield", 2.38f, 1.32f, 0.16f, 10f, 12);
            AddMeshNoShadow(visual.transform, "WindshieldGlass", windshieldMesh, new Vector3(0f, 2.04f, 5.66f), Quaternion.identity, glassClear, lod0Exterior);

            // Rear smoked curved window + chrome bezel
            AddPart(visual.transform, "RearWindowFrame", PrimitiveType.Cube, new Vector3(0f, 2.24f, -5.77f), new Vector3(2.08f, 0.98f, 0.04f), darkTrim, false, lod0Exterior);
            AddPart(visual.transform, "RearSmokedGlass", PrimitiveType.Cube, new Vector3(0f, 2.24f, -5.79f), new Vector3(1.90f, 0.84f, 0.03f), glassSmoked, false, lod0Exterior);

            // Window pillars & clear side glass (no shadows cast so Cabin View stays bright!)
            float[] pillarZ = { -5.56f, -3.55f, -1.45f, 0.65f, 2.75f, 3.65f, 5.00f, 5.62f };
            for (int i = 0; i < pillarZ.Length; i++)
            {
                AddPart(visual.transform, $"PillarL_{i}", PrimitiveType.Cube, new Vector3(-1.22f, 2.22f, pillarZ[i]), new Vector3(0.09f, 1.54f, 0.14f), darkTrim, false, lod0Exterior);
                if (i != 4 && i != 5 && i != 6)
                    AddPart(visual.transform, $"PillarR_{i}", PrimitiveType.Cube, new Vector3(1.22f, 2.22f, pillarZ[i]), new Vector3(0.09f, 1.54f, 0.14f), darkTrim, false, lod0Exterior);
            }
            AddPart(visual.transform, "DoorFrameR_Rear", PrimitiveType.Cube, new Vector3(1.22f, 1.76f, 3.65f), new Vector3(0.09f, 2.48f, 0.10f), darkTrim, false, lod0Exterior);
            AddPart(visual.transform, "DoorFrameR_Front", PrimitiveType.Cube, new Vector3(1.22f, 1.76f, 5.00f), new Vector3(0.09f, 2.48f, 0.10f), darkTrim, false, lod0Exterior);

            AddPartNoShadow(visual.transform, "LeftGlass", new Vector3(-1.22f, 2.22f, -0.02f), new Vector3(0.03f, 1.38f, 11.1f), glassClear, lod0Exterior);
            AddPartNoShadow(visual.transform, "RightGlassMain", new Vector3(1.22f, 2.22f, -0.96f), new Vector3(0.03f, 1.38f, 9.15f), glassClear, lod0Exterior);
            AddPartNoShadow(visual.transform, "RightGlassFront", new Vector3(1.22f, 2.22f, 5.31f), new Vector3(0.03f, 1.38f, 0.60f), glassClear, lod0Exterior);

            // Wing mirrors on sculpted gooseneck arms with reflective glass facing the driver
            BuildWingMirror(visual.transform, "MirrorL", -1.24f, -1f, darkTrim, mirrorGlassMat, lod0Exterior);
            BuildWingMirror(visual.transform, "MirrorR",  1.24f,  1f, darkTrim, mirrorGlassMat, lod0Exterior);

            // ------------------------------------------------------------
            // 3. ROUNDED WHEEL ARCHES & LATHED ROTATING WHEELS
            // ------------------------------------------------------------
            Mesh archMesh = BusMeshPrimitives.CreateWheelArchFlare("WheelArch", 0.57f, 0.10f, 0.14f, 14);
            AddMesh(visual.transform, "ArchFL", archMesh, new Vector3(-1.22f, 0.52f,  3.20f), Quaternion.identity, darkTrim, lod0Exterior);
            AddMesh(visual.transform, "ArchFR", archMesh, new Vector3( 1.22f, 0.52f,  3.20f), Quaternion.identity, darkTrim, lod0Exterior);
            AddMesh(visual.transform, "ArchRL", archMesh, new Vector3(-1.22f, 0.52f, -2.60f), Quaternion.identity, darkTrim, lod0Exterior);
            AddMesh(visual.transform, "ArchRR", archMesh, new Vector3( 1.22f, 0.52f, -2.60f), Quaternion.identity, darkTrim, lod0Exterior);

            // Opening twin bi-fold glass passenger doors (front right bay Z = 3.65..5.00)
            GameObject doorA = new GameObject("FrontDoorLeafA");
            doorA.transform.SetParent(visual.transform, false);
            doorA.transform.localPosition = new Vector3(1.22f, 1.72f, 3.99f);
            AddPartNoShadow(doorA.transform, "LeafGlassA", Vector3.zero, new Vector3(0.04f, 2.02f, 0.62f), glassClear, lod0Exterior);
            AddPart(doorA.transform, "LeafBotA", PrimitiveType.Cube, new Vector3(0f, -0.78f, 0f), new Vector3(0.06f, 0.48f, 0.64f), paintBlue, false, lod0Exterior);
            AddPart(doorA.transform, "LeafRailA", PrimitiveType.Cube, new Vector3(-0.04f, 0.0f, 0.24f), new Vector3(0.03f, 1.4f, 0.03f), railYellow, false, lod0Exterior);

            GameObject doorB = new GameObject("FrontDoorLeafB");
            doorB.transform.SetParent(visual.transform, false);
            doorB.transform.localPosition = new Vector3(1.22f, 1.72f, 4.66f);
            AddPartNoShadow(doorB.transform, "LeafGlassB", Vector3.zero, new Vector3(0.04f, 2.02f, 0.62f), glassClear, lod0Exterior);
            AddPart(doorB.transform, "LeafBotB", PrimitiveType.Cube, new Vector3(0f, -0.78f, 0f), new Vector3(0.06f, 0.48f, 0.64f), paintBlue, false, lod0Exterior);
            AddPart(doorB.transform, "LeafRailB", PrimitiveType.Cube, new Vector3(-0.04f, 0.0f, -0.24f), new Vector3(0.03f, 1.4f, 0.03f), railYellow, false, lod0Exterior);

            // ------------------------------------------------------------
            // 4. INTERIOR: CURVED DASHBOARD, WORKING DIALS, TORUS WHEEL, SEATS, HANDRAILS & WIPERS
            // ------------------------------------------------------------
            // Curved wrap-around dashboard shell
            var dashRings = new Vector2[][]
            {
                BusMeshPrimitives.RoundedRectProfile(2.26f, 0.52f, 0.16f, 1.32f, 3),
                BusMeshPrimitives.RoundedRectProfile(2.36f, 0.58f, 0.18f, 1.36f, 3),
                BusMeshPrimitives.RoundedRectProfile(2.18f, 0.46f, 0.16f, 1.30f, 3)
            };
            AddMesh(visual.transform, "CurvedDashboard", BusMeshPrimitives.CreateLoftedBody("DashboardMesh", dashRings, new[] { 4.92f, 5.26f, 5.56f }), Vector3.zero, Quaternion.identity, dashMat, lod0Interior);
            // Instrument binnacle hood over gauges (clear of sightline and above curved dashboard top y=1.65)
            AddPart(visual.transform, "GaugeHood", PrimitiveType.Cube, new Vector3(-0.66f, 1.77f, 5.02f), new Vector3(0.64f, 0.06f, 0.24f), dashMat, false, lod0Interior, Quaternion.Euler(-10f, 0f, 0f));

            // LIVE working analog Speedometer & RPM tachometer gauges (proud of dash face z=4.92 & clear above wheel rim)
            Transform spdNeedle = BuildAnalogGauge(visual.transform, "SpeedGauge", new Vector3(-0.80f, 1.65f, 4.90f), spdDialMat, redNeedleMat, lod0Interior);
            Transform rpmNeedle = BuildAnalogGauge(visual.transform, "RpmGauge",   new Vector3(-0.52f, 1.65f, 4.90f), rpmDialMat, redNeedleMat, lod0Interior);

            // Round tubular 3-spoke steering wheel (turns smoothly with BusController!)
            GameObject steerPivot = new GameObject("SteeringWheelPivot");
            steerPivot.transform.SetParent(visual.transform, false);
            steerPivot.transform.localPosition = new Vector3(-0.66f, 1.46f, 4.74f);
            steerPivot.transform.localRotation = Quaternion.Euler(26f, 0f, 0f);
            AddPart(steerPivot.transform, "SteerCol", PrimitiveType.Cylinder, new Vector3(0f, 0f, 0.12f), new Vector3(0.08f, 0.18f, 0.08f), darkTrim, false, lod0Interior, Quaternion.Euler(90f, 0f, 0f));
            AddMesh(steerPivot.transform, "SteerRimTorus", BusMeshPrimitives.CreateTorusRing("SteerTorus", 0.22f, 0.024f, 28, 10), Vector3.zero, Quaternion.identity, darkRubber, lod0Interior);
            AddPart(steerPivot.transform, "SteerHub", PrimitiveType.Cylinder, new Vector3(0f, 0f, 0.0f), new Vector3(0.11f, 0.03f, 0.11f), dashMat, false, lod0Interior, Quaternion.Euler(90f, 0f, 0f));
            AddPart(steerPivot.transform, "SteerSpokeL", PrimitiveType.Cube, new Vector3(-0.12f, -0.02f, 0f), new Vector3(0.20f, 0.045f, 0.025f), chromeMat, false, lod0Interior);
            AddPart(steerPivot.transform, "SteerSpokeR", PrimitiveType.Cube, new Vector3( 0.12f, -0.02f, 0f), new Vector3(0.20f, 0.045f, 0.025f), chromeMat, false, lod0Interior);
            AddPart(steerPivot.transform, "SteerSpokeB", PrimitiveType.Cube, new Vector3(0f, -0.12f, 0f), new Vector3(0.05f, 0.20f, 0.025f), chromeMat, false, lod0Interior);

            // Twin articulated windshield wipers seated tightly on the curved outer windscreen glass surface
            Transform wiperL = BuildWiperPivot(visual.transform, "WiperPivotL", new Vector3(-0.82f, 1.44f, 5.755f), darkTrim, lod0Exterior);
            Transform wiperR = BuildWiperPivot(visual.transform, "WiperPivotR", new Vector3( 0.18f, 1.44f, 5.825f), darkTrim, lod0Exterior);

            // Sculpted driver seat
            BuildSeat(visual.transform, "DriverSeat", new Vector3(-0.66f, 0.86f, 4.26f), 0.54f, seatFabric, seatHeadrest, darkTrim, lod0Interior);

            // Sculpted 2+2 passenger seats + overhead handrails + vertical stanchions
            for (int row = 0; row < 6; row++)
            {
                float z = 2.65f - row * 1.28f;
                BuildSeat(visual.transform, $"SeatL1_{row}", new Vector3(-0.92f, 0.86f, z), 0.44f, seatFabric, seatHeadrest, darkTrim, lod0Interior);
                BuildSeat(visual.transform, $"SeatL2_{row}", new Vector3(-0.46f, 0.86f, z), 0.44f, seatFabric, seatHeadrest, darkTrim, lod0Interior);
                BuildSeat(visual.transform, $"SeatR1_{row}", new Vector3( 0.46f, 0.86f, z), 0.44f, seatFabric, seatHeadrest, darkTrim, lod0Interior);
                BuildSeat(visual.transform, $"SeatR2_{row}", new Vector3( 0.92f, 0.86f, z), 0.44f, seatFabric, seatHeadrest, darkTrim, lod0Interior);
            }
            AddPart(visual.transform, "HandrailTopL", PrimitiveType.Cylinder, new Vector3(-0.34f, 2.52f, -0.5f), new Vector3(0.036f, 4.0f, 0.036f), railYellow, false, lod0Interior, Quaternion.Euler(90f, 0f, 0f));
            AddPart(visual.transform, "HandrailTopR", PrimitiveType.Cylinder, new Vector3( 0.34f, 2.52f, -0.5f), new Vector3(0.036f, 4.0f, 0.036f), railYellow, false, lod0Interior, Quaternion.Euler(90f, 0f, 0f));
            for (int sp = 0; sp < 4; sp++)
            {
                float sz = 2.6f - sp * 2.4f;
                AddPart(visual.transform, $"StanchionL_{sp}", PrimitiveType.Cylinder, new Vector3(-0.34f, 1.82f, sz), new Vector3(0.04f, 1.05f, 0.04f), railYellow, false, lod0Interior);
                AddPart(visual.transform, $"StanchionR_{sp}", PrimitiveType.Cylinder, new Vector3( 0.34f, 1.82f, sz), new Vector3(0.04f, 1.05f, 0.04f), railYellow, false, lod0Interior);
                // Hanging grab loops
                AddPart(visual.transform, $"StrapL_{sp}", PrimitiveType.Cube, new Vector3(-0.34f, 2.30f, sz - 0.8f), new Vector3(0.02f, 0.28f, 0.06f), darkTrim, false, lod0Interior);
                AddPart(visual.transform, $"StrapR_{sp}", PrimitiveType.Cube, new Vector3( 0.34f, 2.30f, sz - 0.8f), new Vector3(0.02f, 0.28f, 0.06f), darkTrim, false, lod0Interior);
            }

            // ------------------------------------------------------------
            // 5. LAMPS (2 real headlamp Spot lights — ZERO fake beam cones!)
            // ------------------------------------------------------------
            Renderer headL = AddPart(visual.transform, "HeadlightL", PrimitiveType.Cube, new Vector3(-0.92f, 0.96f, 5.79f), new Vector3(0.38f, 0.16f, 0.06f), MakeMat(new Color(0.92f, 0.95f, 0.98f), 0.92f, 0.1f), false, lod0Exterior).GetComponent<Renderer>();
            Renderer headR = AddPart(visual.transform, "HeadlightR", PrimitiveType.Cube, new Vector3( 0.92f, 0.96f, 5.79f), new Vector3(0.38f, 0.16f, 0.06f), MakeMat(new Color(0.92f, 0.95f, 0.98f), 0.92f, 0.1f), false, lod0Exterior).GetComponent<Renderer>();
            AddPart(visual.transform, "DrlStripL", PrimitiveType.Cube, new Vector3(-0.92f, 0.82f, 5.81f), new Vector3(0.40f, 0.045f, 0.04f), drlMat, false, lod0Exterior);
            AddPart(visual.transform, "DrlStripR", PrimitiveType.Cube, new Vector3( 0.92f, 0.82f, 5.81f), new Vector3(0.40f, 0.045f, 0.04f), drlMat, false, lod0Exterior);
            AddPart(visual.transform, "FogLampL", PrimitiveType.Cylinder, new Vector3(-0.92f, 0.64f, 5.88f), new Vector3(0.14f, 0.03f, 0.14f), drlMat, false, lod0Exterior, Quaternion.Euler(90f, 0f, 0f));
            AddPart(visual.transform, "FogLampR", PrimitiveType.Cylinder, new Vector3( 0.92f, 0.64f, 5.88f), new Vector3(0.14f, 0.03f, 0.14f), drlMat, false, lod0Exterior, Quaternion.Euler(90f, 0f, 0f));

            Light spotL = CreateSpotLight(visual.transform, "HeadSpotL", new Vector3(-0.92f, 0.96f, 5.86f));
            Light spotR = CreateSpotLight(visual.transform, "HeadSpotR", new Vector3( 0.92f, 0.96f, 5.86f));
            Light domeLight = CreatePointLight(visual.transform, "CabinDomeLight", new Vector3(-0.15f, 2.75f, 3.2f));
            domeLight.enabled = true;

            Light brakeGlow = CreateColoredPointLight(visual.transform, "BrakeGlowLight", new Vector3(0f, 1.0f, -6.2f), new Color(1f, 0.08f, 0.05f), 10f, 6.5f);
            Light leftIndGlow = CreateColoredPointLight(visual.transform, "LeftIndGlow", new Vector3(-1.65f, 1.1f, -4.4f), new Color(1f, 0.55f, 0.04f), 8f, 4.8f);
            Light rightIndGlow = CreateColoredPointLight(visual.transform, "RightIndGlow", new Vector3( 1.65f, 1.1f, -4.4f), new Color(1f, 0.55f, 0.04f), 8f, 4.8f);

            Renderer brakeL = AddPart(visual.transform, "BrakeLightL", PrimitiveType.Cube, new Vector3(-0.98f, 1.05f, -5.77f), new Vector3(0.30f, 0.16f, 0.05f), MakeMat(new Color(0.55f, 0.05f, 0.05f), 0.7f, 0f), false, lod0Exterior).GetComponent<Renderer>();
            Renderer brakeR = AddPart(visual.transform, "BrakeLightR", PrimitiveType.Cube, new Vector3( 0.98f, 1.05f, -5.77f), new Vector3(0.30f, 0.16f, 0.05f), MakeMat(new Color(0.55f, 0.05f, 0.05f), 0.7f, 0f), false, lod0Exterior).GetComponent<Renderer>();
            Renderer revL = AddPart(visual.transform, "ReverseLightL", PrimitiveType.Cube, new Vector3(-0.66f, 1.05f, -5.77f), new Vector3(0.18f, 0.14f, 0.05f), MakeMat(new Color(0.8f, 0.8f, 0.75f), 0.7f, 0f), false, lod0Exterior).GetComponent<Renderer>();
            Renderer revR = AddPart(visual.transform, "ReverseLightR", PrimitiveType.Cube, new Vector3( 0.66f, 1.05f, -5.77f), new Vector3(0.18f, 0.14f, 0.05f), MakeMat(new Color(0.8f, 0.8f, 0.75f), 0.7f, 0f), false, lod0Exterior).GetComponent<Renderer>();

            Renderer indFL = AddPart(visual.transform, "IndFL", PrimitiveType.Cube, new Vector3(-1.14f, 0.96f, 5.79f), new Vector3(0.22f, 0.16f, 0.06f), MakeMat(new Color(0.55f, 0.30f, 0.04f), 0.7f, 0f), false, lod0Exterior).GetComponent<Renderer>();
            Renderer indRL = AddPart(visual.transform, "IndRL", PrimitiveType.Cube, new Vector3(-1.10f, 1.32f, -5.78f), new Vector3(0.28f, 0.16f, 0.06f), MakeMat(new Color(0.55f, 0.30f, 0.04f), 0.7f, 0f), false, lod0Exterior).GetComponent<Renderer>();
            Renderer indSL1 = AddPart(visual.transform, "IndSideL1", PrimitiveType.Cube, new Vector3(-1.28f, 1.02f, 4.45f), new Vector3(0.05f, 0.11f, 0.24f), MakeMat(new Color(0.55f, 0.30f, 0.04f), 0.7f, 0f), false, lod0Exterior).GetComponent<Renderer>();
            Renderer indSL2 = AddPart(visual.transform, "IndSideL2", PrimitiveType.Cube, new Vector3(-1.28f, 1.02f, -0.4f), new Vector3(0.05f, 0.11f, 0.24f), MakeMat(new Color(0.55f, 0.30f, 0.04f), 0.7f, 0f), false, lod0Exterior).GetComponent<Renderer>();
            Renderer indSL3 = AddPart(visual.transform, "IndSideL3", PrimitiveType.Cube, new Vector3(-1.28f, 1.02f, -4.6f), new Vector3(0.05f, 0.11f, 0.24f), MakeMat(new Color(0.55f, 0.30f, 0.04f), 0.7f, 0f), false, lod0Exterior).GetComponent<Renderer>();

            Renderer indFR = AddPart(visual.transform, "IndFR", PrimitiveType.Cube, new Vector3( 1.14f, 0.96f, 5.79f), new Vector3(0.22f, 0.16f, 0.06f), MakeMat(new Color(0.55f, 0.30f, 0.04f), 0.7f, 0f), false, lod0Exterior).GetComponent<Renderer>();
            Renderer indRR = AddPart(visual.transform, "IndRR", PrimitiveType.Cube, new Vector3( 1.10f, 1.32f, -5.78f), new Vector3(0.28f, 0.16f, 0.06f), MakeMat(new Color(0.55f, 0.30f, 0.04f), 0.7f, 0f), false, lod0Exterior).GetComponent<Renderer>();
            Renderer indSR1 = AddPart(visual.transform, "IndSideR1", PrimitiveType.Cube, new Vector3( 1.28f, 1.02f, 3.35f), new Vector3(0.05f, 0.11f, 0.24f), MakeMat(new Color(0.55f, 0.30f, 0.04f), 0.7f, 0f), false, lod0Exterior).GetComponent<Renderer>();
            Renderer indSR2 = AddPart(visual.transform, "IndSideR2", PrimitiveType.Cube, new Vector3( 1.28f, 1.02f, -0.4f), new Vector3(0.05f, 0.11f, 0.24f), MakeMat(new Color(0.55f, 0.30f, 0.04f), 0.7f, 0f), false, lod0Exterior).GetComponent<Renderer>();
            Renderer indSR3 = AddPart(visual.transform, "IndSideR3", PrimitiveType.Cube, new Vector3( 1.28f, 1.02f, -4.6f), new Vector3(0.05f, 0.11f, 0.24f), MakeMat(new Color(0.55f, 0.30f, 0.04f), 0.7f, 0f), false, lod0Exterior).GetComponent<Renderer>();

            // ------------------------------------------------------------
            // 6. WHEEL COLLIDERS, LATHED ROUND WHEELS & ANTI-ROLL BARS
            // ------------------------------------------------------------
            GameObject wheelColRoot = new GameObject("WheelColliders");
            wheelColRoot.transform.SetParent(root.transform, false);

            WheelCollider wcFL = CreateWheelCollider(wheelColRoot.transform, "WC_FL", new Vector3(-1.05f, 0.52f,  3.20f));
            WheelCollider wcFR = CreateWheelCollider(wheelColRoot.transform, "WC_FR", new Vector3( 1.05f, 0.52f,  3.20f));
            WheelCollider wcRL = CreateWheelCollider(wheelColRoot.transform, "WC_RL", new Vector3(-1.02f, 0.52f, -2.60f));
            WheelCollider wcRR = CreateWheelCollider(wheelColRoot.transform, "WC_RR", new Vector3( 1.02f, 0.52f, -2.60f));

            Transform visFL = CreateLathedWheelVisual(visual.transform, "WheelVis_FL", new Vector3(-1.05f, 0.52f,  3.20f), false, darkRubber, chromeMat, lod0Exterior);
            Transform visFR = CreateLathedWheelVisual(visual.transform, "WheelVis_FR", new Vector3( 1.05f, 0.52f,  3.20f), false, darkRubber, chromeMat, lod0Exterior);
            Transform visRL = CreateLathedWheelVisual(visual.transform, "WheelVis_RL", new Vector3(-1.02f, 0.52f, -2.60f), true,  darkRubber, chromeMat, lod0Exterior);
            Transform visRR = CreateLathedWheelVisual(visual.transform, "WheelVis_RR", new Vector3( 1.02f, 0.52f, -2.60f), true,  darkRubber, chromeMat, lod0Exterior);

            wheelColRoot.AddComponent<AntiRollBar>().Configure(wcFL, wcFR, 24000f);
            wheelColRoot.AddComponent<AntiRollBar>().Configure(wcRL, wcRR, 32000f);

            // Anchors for Driver & Cabin Camera
            GameObject driverAnchor = new GameObject("DriverSeatAnchor");
            driverAnchor.transform.SetParent(visual.transform, false);
            driverAnchor.transform.localPosition = new Vector3(-0.66f, 1.24f, 4.26f);

            GameObject cabinCamAnchor = new GameObject("CabinCameraAnchor");
            cabinCamAnchor.transform.SetParent(visual.transform, false);
            cabinCamAnchor.transform.localPosition = new Vector3(-0.66f, 2.02f, 4.54f);

            // ------------------------------------------------------------
            // 7. REAL 3-LEVEL LOD GROUP (Full -> Exterior -> Proxy Shell)
            // ------------------------------------------------------------
            var lod0All = new List<Renderer>(lod0Exterior.Count + lod0Interior.Count);
            lod0All.AddRange(lod0Exterior);
            lod0All.AddRange(lod0Interior);

            var lod2Rings = new Vector2[][]
            {
                BusMeshPrimitives.RoundedRectProfile(2.48f, 2.52f, 0.22f, 1.84f, 3),
                BusMeshPrimitives.RoundedRectProfile(2.50f, 2.56f, 0.24f, 1.86f, 3)
            };
            Mesh lod2Mesh = BusMeshPrimitives.CreateLoftedBody("BusProxyLOD2", lod2Rings, new[] { -5.72f, 5.72f });
            Renderer lod2Ren = AddMesh(visual.transform, "BusLOD2Proxy", lod2Mesh, Vector3.zero, Quaternion.identity, paintBlue, null).GetComponent<Renderer>();

            LODGroup lodGroup = root.AddComponent<LODGroup>();
            lodGroup.SetLODs(new[]
            {
                new LOD(0.16f, lod0All.ToArray()),
                new LOD(0.05f, lod0Exterior.ToArray()),
                new LOD(0.015f, new[] { lod2Ren })
            });
            lodGroup.RecalculateBounds();

            // ------------------------------------------------------------
            // 8. WIRE COMPONENTS (Physics, Lights, Audio, Live Dials & Wipers)
            // ------------------------------------------------------------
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
            lights.BindGlowExtras(null, brakeGlow, leftIndGlow, rightIndGlow);

            BusController controller = root.AddComponent<BusController>();
            controller.BindParts(
                wcFL, wcFR, wcRL, wcRR,
                visFL, visFR, visRL, visRR,
                steerPivot.transform,
                input,
                lights);

            BusDashboardDials dials = root.AddComponent<BusDashboardDials>();
            dials.Bind(controller, spdNeedle, rpmNeedle, wiperL, wiperR);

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

        private static Transform BuildAnalogGauge(Transform parent, string name, Vector3 pos, Material dialMat, Material needleMat, List<Renderer> renderers)
        {
            GameObject face = GameObject.CreatePrimitive(PrimitiveType.Quad);
            face.name = name;
            face.transform.SetParent(parent, false);
            face.transform.localPosition = pos;
            face.transform.localRotation = Quaternion.Euler(22f, 0f, 0f); // angled cleanly toward driver eyes
            face.transform.localScale = new Vector3(0.18f, 0.18f, 1f);
            Object.Destroy(face.GetComponent<Collider>());
            Renderer fr = face.GetComponent<Renderer>();
            fr.sharedMaterial = dialMat;
            renderers.Add(fr);

            GameObject pivot = new GameObject(name + "_NeedlePivot");
            pivot.transform.SetParent(face.transform, false);
            pivot.transform.localPosition = new Vector3(0f, 0f, -0.015f);
            AddPart(pivot.transform, "Needle", PrimitiveType.Cube, new Vector3(0f, 0.18f, 0f), new Vector3(0.05f, 0.36f, 0.02f), needleMat, false, renderers);
            return pivot.transform;
        }

        private static Transform BuildWiperPivot(Transform parent, string name, Vector3 pos, Material trimMat, List<Renderer> renderers)
        {
            GameObject pivot = new GameObject(name);
            pivot.transform.SetParent(parent, false);
            pivot.transform.localPosition = pos;
            // Also match BuildWiperPivot rest tilt to the 10° curved windscreen slope
            pivot.transform.localRotation = Quaternion.Euler(10f, 0f, -8f);
            AddPart(pivot.transform, "Arm", PrimitiveType.Cube, new Vector3(0.28f, 0.02f, 0.02f), new Vector3(0.56f, 0.028f, 0.028f), trimMat, false, renderers);
            AddPart(pivot.transform, "Blade", PrimitiveType.Cube, new Vector3(0.56f, 0.04f, 0.015f), new Vector3(0.68f, 0.032f, 0.022f), trimMat, false, renderers);
            return pivot.transform;
        }

        private static void BuildWingMirror(Transform parent, string name, float sideX, float sideSign, Material armMat, Material mirrorMat, List<Renderer> renderers)
        {
            AddPart(parent, name + "_ArmTop", PrimitiveType.Cube, new Vector3(sideX + sideSign * 0.18f, 2.34f, 5.56f), new Vector3(0.36f, 0.05f, 0.06f), armMat, false, renderers, Quaternion.Euler(0f, sideSign * -12f, 0f));
            AddPart(parent, name + "_ArmBot", PrimitiveType.Cube, new Vector3(sideX + sideSign * 0.18f, 2.02f, 5.56f), new Vector3(0.34f, 0.05f, 0.06f), armMat, false, renderers, Quaternion.Euler(0f, sideSign * -12f, 0f));
            AddPart(parent, name + "_Housing", PrimitiveType.Cube, new Vector3(sideX + sideSign * 0.34f, 2.16f, 5.58f), new Vector3(0.11f, 0.42f, 0.20f), armMat, false, renderers);
            AddPart(parent, name + "_Glass", PrimitiveType.Cube, new Vector3(sideX + sideSign * 0.34f, 2.16f, 5.475f), new Vector3(0.09f, 0.36f, 0.02f), mirrorMat, false, renderers);
        }

        private static void BuildSeat(Transform parent, string name, Vector3 basePos, float width, Material fabricMat, Material headrestMat, Material frameMat, List<Renderer> renderers)
        {
            GameObject s = new GameObject(name);
            s.transform.SetParent(parent, false);
            s.transform.localPosition = basePos;
            AddPart(s.transform, "Pedestal", PrimitiveType.Cube, new Vector3(0f, 0.14f, 0f), new Vector3(width * 0.45f, 0.28f, 0.26f), frameMat, false, renderers);
            AddPart(s.transform, "Cushion", PrimitiveType.Cube, new Vector3(0f, 0.31f, 0.04f), new Vector3(width, 0.12f, 0.46f), fabricMat, false, renderers);
            AddPart(s.transform, "Back", PrimitiveType.Cube, new Vector3(0f, 0.64f, -0.18f), new Vector3(width * 0.96f, 0.56f, 0.11f), fabricMat, false, renderers, Quaternion.Euler(-10f, 0f, 0f));
            AddPart(s.transform, "Headrest", PrimitiveType.Cube, new Vector3(0f, 0.96f, -0.24f), new Vector3(width * 0.72f, 0.16f, 0.10f), headrestMat, false, renderers, Quaternion.Euler(-8f, 0f, 0f));
        }

        private static Transform CreateLathedWheelVisual(Transform parent, string name, Vector3 localPos, bool dualTire, Material tireMat, Material rimMat, List<Renderer> renderers)
        {
            GameObject pivot = new GameObject(name);
            pivot.transform.SetParent(parent, false);
            pivot.transform.localPosition = localPos;

            float hw = dualTire ? 0.24f : 0.15f;
            Vector2[] tireProfile =
            {
                new Vector2(-hw, 0.31f),
                new Vector2(-hw - 0.02f, 0.41f),
                new Vector2(-hw + 0.02f, 0.51f),
                new Vector2(-hw + 0.06f, 0.52f),
                new Vector2( hw - 0.06f, 0.52f),
                new Vector2( hw - 0.02f, 0.51f),
                new Vector2( hw + 0.02f, 0.41f),
                new Vector2( hw, 0.31f)
            };
            Mesh tireMesh = BusMeshPrimitives.CreateLathedWheel(name + "_TireMesh", tireProfile, 24);
            AddMesh(pivot.transform, "Tire", tireMesh, Vector3.zero, Quaternion.identity, tireMat, renderers);

            Vector2[] rimProfile =
            {
                new Vector2(-hw + 0.02f, 0.04f),
                new Vector2(-hw + 0.02f, 0.24f),
                new Vector2(-hw + 0.06f, 0.32f),
                new Vector2( hw - 0.06f, 0.32f),
                new Vector2( hw - 0.02f, 0.24f),
                new Vector2( hw - 0.02f, 0.04f)
            };
            Mesh rimMesh = BusMeshPrimitives.CreateLathedWheel(name + "_RimMesh", rimProfile, 20);
            AddMesh(pivot.transform, "Rim", rimMesh, Vector3.zero, Quaternion.identity, rimMat, renderers);

            return pivot.transform;
        }

        private static GameObject AddMesh(Transform parent, string name, Mesh mesh, Vector3 pos, Quaternion rot, Material mat, List<Renderer> renderers)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = rot;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            renderers?.Add(r);
            return go;
        }

        private static void AddMeshNoShadow(Transform parent, string name, Mesh mesh, Vector3 pos, Quaternion rot, Material mat, List<Renderer> renderers)
        {
            GameObject go = AddMesh(parent, name, mesh, pos, rot, mat, renderers);
            Renderer r = go.GetComponent<Renderer>();
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
        }

        private static void AddPartNoShadow(Transform parent, string name, Vector3 pos, Vector3 scale, Material mat, List<Renderer> renderers)
        {
            GameObject go = AddPart(parent, name, PrimitiveType.Cube, pos, scale, mat, false, renderers);
            Renderer r = go.GetComponent<Renderer>();
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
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
                renderers?.Add(r);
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

        private static Light CreateSpotLight(Transform parent, string name, Vector3 localPos)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.Euler(10f, 0f, 0f);
            Light l = go.AddComponent<Light>();
            l.type = LightType.Spot;
            l.range = 75f;
            l.spotAngle = 66f;
            l.innerSpotAngle = 36f;
            l.intensity = 18f;
            l.color = new Color(1f, 0.96f, 0.86f);
            l.shadows = LightShadows.None;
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

        private static Material MakeMat(Color color, float smoothness, float metallic)
        {
            return UnityCompat.CreateSafeLitMaterial(color, smoothness, metallic, instancing: true);
        }

        private static Material MakeTexturedMat(Texture2D tex, float smoothness, float metallic)
        {
            Material m = MakeMat(Color.white, smoothness, metallic);
            m.mainTexture = tex;
            return m;
        }

        private static Material MakeEmissiveMat(Color baseColor, Color emission)
        {
            Material m = MakeMat(baseColor, 0.4f, 0f);
            m.EnableKeyword("_EMISSION");
            if (m.HasProperty("_EmissionColor")) m.SetColor("_EmissionColor", emission);
            return m;
        }

        private static Material MakeGlassMat(Color tint)
        {
            Material m = UnityCompat.CreateSafeMaterial(UrpLit);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", tint);
            m.color = tint;
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.95f);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0.08f);
            if (m.HasProperty("_Surface")) m.SetFloat("_Surface", 1f);
            if (m.HasProperty("_Blend")) m.SetFloat("_Blend", 0f);
            if (m.HasProperty("_ZWrite")) m.SetFloat("_ZWrite", 0f);
            if (m.HasProperty("_Cull")) m.SetInt("_Cull", (int)CullMode.Off);
            if (m.HasProperty("_AlphaClip")) m.SetFloat("_AlphaClip", 0f);
            if (m.HasProperty("_SrcBlend")) m.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            if (m.HasProperty("_DstBlend")) m.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
            m.SetOverrideTag("RenderType", "Transparent");
            m.DisableKeyword("_ALPHATEST_ON");
            m.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.renderQueue = (int)RenderQueue.Transparent;
            return m;
        }
    }
}
