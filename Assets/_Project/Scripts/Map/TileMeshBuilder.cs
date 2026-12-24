using System.Collections.Generic;
using UnityEngine;

namespace BusGame.Map
{
    /// <summary>
    /// Converts parsed OSM data + smoothed Elevation grids into solid, optimized meshes per 500m tile:
    /// - Priority-layered asphalt roads with circular unmarked junction aprons (zero Z-fighting!)
    /// - Aligned raised concrete curbs and paved sidewalks
    /// - Properly wound (outward-facing!) 3D buildings with plinth bases, roof parapets & rooftop penthouses
    /// - Dead-end striped concrete Jersey barricades with warning beacons & solid colliders
    /// - Strict intersection-free streetlights with night Point lights + golden ground glow pools
    /// - Parks, reflective water, and multi-tier shade trees clear of all roads
    /// </summary>
    public static class TileMeshBuilder
    {
        public static GameObject BuildTileObject(
            MapTileData tile,
            ElevationGridData elevation,
            ElevationService elevationService,
            float tileSizeMeters,
            MapMaterialLibrary materials)
        {
            GameObject root = new GameObject($"MapTile_{tile.Coord.x}_{tile.Coord.z}");

            // Precompute node degrees and positions for clean junctions, barricades, and obstacle-free streetlights
            var nodeDegrees = ComputeNodeDegrees(tile.Roads, out var nodePositions, out var nodeDirections);

            BuildGroundMesh(root.transform, tile.Coord, elevation, tileSizeMeters, materials.GroundMaterial);
            BuildRoadsAndJunctions(root.transform, tile.Roads, nodeDegrees, nodePositions, elevationService, tileSizeMeters, materials);
            BuildDeadEndBarricades(root.transform, tile.Coord, tileSizeMeters, nodeDegrees, nodePositions, nodeDirections, elevationService, materials);
            BuildStreetFurniture(root.transform, tile.Roads, nodeDegrees, nodePositions, elevationService, tileSizeMeters, materials);
            BuildAreasMesh(root.transform, tile.Areas, tile.Roads, elevationService, tileSizeMeters, materials);
            BuildBuildingsBatched(root.transform, tile.Buildings, tile.Roads, elevationService, tileSizeMeters, materials);

            return root;
        }

        private static Dictionary<long, int> ComputeNodeDegrees(
            List<OsmRoad> roads,
            out Dictionary<long, Vector3> nodePositions,
            out Dictionary<long, Vector3> nodeInDirections)
        {
            var degrees = new Dictionary<long, int>();
            nodePositions = new Dictionary<long, Vector3>();
            nodeInDirections = new Dictionary<long, Vector3>();
            if (roads == null) return degrees;

            for (int r = 0; r < roads.Count; r++)
            {
                OsmRoad road = roads[r];
                if (road.Points.Count < 2 || road.NodeIds.Count != road.Points.Count) continue;

                for (int i = 0; i < road.Points.Count; i++)
                {
                    long nid = road.NodeIds[i];
                    nodePositions[nid] = road.Points[i];
                    if (!degrees.ContainsKey(nid)) degrees[nid] = 0;

                    if (i > 0)
                    {
                        degrees[nid]++;
                        Vector3 d = road.Points[i] - road.Points[i - 1];
                        d.y = 0f;
                        if (d.sqrMagnitude > 0.01f) nodeInDirections[nid] = d.normalized;
                    }
                    if (i < road.Points.Count - 1)
                    {
                        degrees[nid]++;
                        if (!nodeInDirections.ContainsKey(nid))
                        {
                            Vector3 d = road.Points[i] - road.Points[i + 1];
                            d.y = 0f;
                            if (d.sqrMagnitude > 0.01f) nodeInDirections[nid] = d.normalized;
                        }
                    }
                }
            }
            return degrees;
        }

        private static float GetRoadPriorityOffset(string hwType)
        {
            if (string.IsNullOrEmpty(hwType)) return 0f;
            if (hwType.StartsWith("motorway")) return 0.055f;
            if (hwType.StartsWith("trunk")) return 0.045f;
            if (hwType.StartsWith("primary")) return 0.035f;
            if (hwType.StartsWith("secondary")) return 0.025f;
            if (hwType.StartsWith("tertiary")) return 0.015f;
            if (hwType == "residential" || hwType == "unclassified") return 0.005f;
            return -0.005f;
        }

        private static void BuildGroundMesh(
            Transform parent, TileCoord coord, ElevationGridData elev, float tileSize, Material mat)
        {
            int n = elev != null ? elev.gridSize : 11;
            float minX = (coord.x - 0.5f) * tileSize;
            float minZ = (coord.z - 0.5f) * tileSize;
            float step = tileSize / (n - 1);

            Vector3[] verts = new Vector3[n * n];
            Vector2[] uvs = new Vector2[n * n];
            int[] tris = new int[(n - 1) * (n - 1) * 6];

            for (int gz = 0; gz < n; gz++)
            {
                for (int gx = 0; gx < n; gx++)
                {
                    int idx = gz * n + gx;
                    float h = (elev != null && elev.heightsMeters != null && idx < elev.heightsMeters.Length)
                        ? elev.heightsMeters[idx]
                        : 0f;
                    verts[idx] = new Vector3(minX + gx * step, h - 0.30f, minZ + gz * step);
                    uvs[idx] = new Vector2(gx / (float)(n - 1), gz / (float)(n - 1));
                }
            }

            int ti = 0;
            for (int gz = 0; gz < n - 1; gz++)
            {
                for (int gx = 0; gx < n - 1; gx++)
                {
                    int i0 = gz * n + gx;
                    int i1 = i0 + 1;
                    int i2 = i0 + n;
                    int i3 = i2 + 1;

                    tris[ti++] = i0; tris[ti++] = i2; tris[ti++] = i1;
                    tris[ti++] = i1; tris[ti++] = i2; tris[ti++] = i3;
                }
            }

            Mesh mesh = new Mesh { name = "TerrainGround" };
            mesh.vertices = verts;
            mesh.uv = uvs;
            mesh.triangles = tris;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();

            var go = new GameObject("Ground");
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = mat;
            go.AddComponent<MeshCollider>().sharedMesh = mesh;
        }

        public static Dictionary<long, int> ComputeBridgeNodeCounts(List<OsmRoad> roads)
        {
            var counts = new Dictionary<long, int>();
            if (roads == null) return counts;
            for (int r = 0; r < roads.Count; r++)
            {
                OsmRoad road = roads[r];
                if (!road.IsBridge || road.NodeIds == null) continue;
                for (int i = 0; i < road.NodeIds.Count; i++)
                {
                    long nid = road.NodeIds[i];
                    counts[nid] = counts.TryGetValue(nid, out int c) ? c + 1 : 1;
                }
            }
            return counts;
        }

        /// <summary>
        /// Computes a smooth elevated deck height above terrain/water for OSM bridge ways.
        /// Keeps seamless full height across consecutive bridge spans and smooth cosine ramps
        /// where a bridge meets ground-level roads.
        /// </summary>
        public static float[] ComputeBridgeOffsets(OsmRoad road, Dictionary<long, int> bridgeNodeCounts)
        {
            int n = road.Points.Count;
            var offsets = new float[n];
            if (!road.IsBridge || n < 2) return offsets;

            var cumDist = new float[n];
            for (int i = 1; i < n; i++)
            {
                Vector3 d = road.Points[i] - road.Points[i - 1];
                d.y = 0f;
                cumDist[i] = cumDist[i - 1] + d.magnitude;
            }
            float totalLen = cumDist[n - 1];
            if (totalLen < 2f) return offsets;

            int layer = Mathf.Clamp(road.Layer > 0 ? road.Layer : 1, 1, 3);
            // Keep approach grade climbable for a 12-ton bus even on short canal bridges
            float peakHeight = Mathf.Min(layer * 4.8f, Mathf.Max(1.6f, totalLen * 0.16f));
            float rampLen = Mathf.Min(26f, totalLen * 0.32f);

            bool startIsBridgeCont = bridgeNodeCounts != null && road.NodeIds.Count == n &&
                bridgeNodeCounts.TryGetValue(road.NodeIds[0], out int sc) && sc >= 2;
            bool endIsBridgeCont = bridgeNodeCounts != null && road.NodeIds.Count == n &&
                bridgeNodeCounts.TryGetValue(road.NodeIds[n - 1], out int ec) && ec >= 2;

            for (int i = 0; i < n; i++)
            {
                float dStart = cumDist[i];
                float dEnd = totalLen - cumDist[i];

                float tStart = (startIsBridgeCont || rampLen < 0.5f) ? 1f : Mathf.Clamp01(dStart / rampLen);
                float tEnd = (endIsBridgeCont || rampLen < 0.5f) ? 1f : Mathf.Clamp01(dEnd / rampLen);

                // Smoothstep cosine profile for gentle bus suspension climb/descent
                float sStart = 0.5f - 0.5f * Mathf.Cos(tStart * Mathf.PI);
                float sEnd = 0.5f - 0.5f * Mathf.Cos(tEnd * Mathf.PI);
                offsets[i] = peakHeight * Mathf.Min(sStart, sEnd);
            }
            return offsets;
        }

        private static void BuildRoadsAndJunctions(
            Transform parent,
            List<OsmRoad> roads,
            Dictionary<long, int> nodeDegrees,
            Dictionary<long, Vector3> nodePositions,
            ElevationService elev,
            float tileSize,
            MapMaterialLibrary mats)
        {
            if (roads == null || roads.Count == 0) return;

            var roadVerts = new List<Vector3>();
            var roadUvs = new List<Vector2>();
            var roadTris = new List<int>();

            var swVerts = new List<Vector3>();
            var swUvs = new List<Vector2>();
            var swTris = new List<int>();

            var curbVerts = new List<Vector3>();
            var curbUvs = new List<Vector2>();
            var curbTris = new List<int>();

            var brDeckVerts = new List<Vector3>();
            var brDeckUvs = new List<Vector2>();
            var brDeckTris = new List<int>();

            var brParaVerts = new List<Vector3>();
            var brParaUvs = new List<Vector2>();
            var brParaTris = new List<int>();

            var brPierVerts = new List<Vector3>();
            var brPierUvs = new List<Vector2>();
            var brPierTris = new List<int>();

            var bridgeNodeCounts = ComputeBridgeNodeCounts(roads);
            var junctionRadius = new Dictionary<long, float>();
            var junctionBridgeOffset = new Dictionary<long, float>();

            for (int r = 0; r < roads.Count; r++)
            {
                OsmRoad road = roads[r];
                if (road.Points.Count < 2) continue;

                float halfW = road.WidthMeters * 0.5f;
                float swHalfW = halfW + 2.0f;
                float layerY = 0.16f + GetRoadPriorityOffset(road.HighwayType);
                float[] brOffsets = road.IsBridge ? ComputeBridgeOffsets(road, bridgeNodeCounts) : null;
                float distAccum = 0f;
                float nextPierDist = 18f;

                int baseRoadIdx = roadVerts.Count;
                int baseSwIdx = swVerts.Count;

                for (int i = 0; i < road.Points.Count; i++)
                {
                    Vector3 p = road.Points[i];
                    float brY = brOffsets != null ? brOffsets[i] : 0f;
                    float y = elev.SampleHeight(p.x, p.z, tileSize) + brY;

                    if (road.NodeIds.Count == road.Points.Count)
                    {
                        long nid = road.NodeIds[i];
                        if (nodeDegrees.TryGetValue(nid, out int deg) && deg >= 3)
                        {
                            float existingR = junctionRadius.TryGetValue(nid, out float er) ? er : 0f;
                            junctionRadius[nid] = Mathf.Max(existingR, halfW + 0.6f);
                            if (brY > 0.01f)
                            {
                                float existingBr = junctionBridgeOffset.TryGetValue(nid, out float ebr) ? ebr : 0f;
                                junctionBridgeOffset[nid] = Mathf.Max(existingBr, brY);
                            }
                        }
                    }

                    Vector3 tangent;
                    if (i == 0) tangent = road.Points[1] - p;
                    else if (i == road.Points.Count - 1) tangent = p - road.Points[i - 1];
                    else
                    {
                        Vector3 d1 = (p - road.Points[i - 1]); d1.y = 0f;
                        Vector3 d2 = (road.Points[i + 1] - p); d2.y = 0f;
                        tangent = (d1.sqrMagnitude > 1e-4f ? d1.normalized : Vector3.forward) +
                                  (d2.sqrMagnitude > 1e-4f ? d2.normalized : Vector3.forward);
                    }

                    tangent.y = 0f;
                    if (tangent.sqrMagnitude < 1e-5f) tangent = Vector3.forward;
                    tangent.Normalize();

                    Vector3 right = new Vector3(tangent.z, 0f, -tangent.x);

                    if (i > 0) distAccum += Vector3.Distance(road.Points[i - 1], p);
                    float v = distAccum * 0.12f;

                    roadVerts.Add(new Vector3(p.x, y + layerY, p.z) - right * halfW);
                    roadVerts.Add(new Vector3(p.x, y + layerY, p.z) + right * halfW);
                    roadUvs.Add(new Vector2(0f, v));
                    roadUvs.Add(new Vector2(1f, v));

                    if (!road.IsBridge)
                    {
                        swVerts.Add(new Vector3(p.x, y + 0.08f, p.z) - right * swHalfW);
                        swVerts.Add(new Vector3(p.x, y + 0.08f, p.z) + right * swHalfW);
                        swUvs.Add(new Vector2(0f, v));
                        swUvs.Add(new Vector2(1f, v));
                    }

                    if (i > 0)
                    {
                        int ri = baseRoadIdx + (i - 1) * 2;
                        roadTris.Add(ri); roadTris.Add(ri + 2); roadTris.Add(ri + 1);
                        roadTris.Add(ri + 1); roadTris.Add(ri + 2); roadTris.Add(ri + 3);

                        Vector3 prevPt = road.Points[i - 1];
                        float prevBrY = brOffsets != null ? brOffsets[i - 1] : 0f;
                        float prevGroundY = elev.SampleHeight(prevPt.x, prevPt.z, tileSize);
                        float prevY = prevGroundY + prevBrY;
                        Vector3 segDir = p - prevPt; segDir.y = 0f;
                        float segLen = segDir.magnitude;

                        if (!road.IsBridge)
                        {
                            int si = baseSwIdx + (i - 1) * 2;
                            swTris.Add(si); swTris.Add(si + 2); swTris.Add(si + 1);
                            swTris.Add(si + 1); swTris.Add(si + 2); swTris.Add(si + 3);

                            // Raised curbs only when edge does NOT lie inside another intersecting road
                            Vector3 midPt = (prevPt + p) * 0.5f;
                            if (segLen > 2f)
                            {
                                Vector3 segRight = new Vector3(segDir.normalized.z, 0f, -segDir.normalized.x);
                                Vector3 leftCheck = midPt - segRight * (halfW + 0.35f);
                                Vector3 rightCheck = midPt + segRight * (halfW + 0.35f);
                                if (!IsPointNearAnyOtherRoad(leftCheck, roads, road, extraMargin: 0.25f))
                                    AddAlignedCurb(curbVerts, curbUvs, curbTris, new Vector3(prevPt.x, prevY + 0.02f, prevPt.z), new Vector3(p.x, y + 0.02f, p.z), segRight, -(halfW + 0.04f), -0.24f);
                                if (!IsPointNearAnyOtherRoad(rightCheck, roads, road, extraMargin: 0.25f))
                                    AddAlignedCurb(curbVerts, curbUvs, curbTris, new Vector3(prevPt.x, prevY + 0.02f, prevPt.z), new Vector3(p.x, y + 0.02f, p.z), segRight, (halfW + 0.04f), 0.24f);
                            }
                        }
                        else if (segLen > 0.5f)
                        {
                            // Real 3D bridge deck slab, side concrete parapet guardrails (with collider), and support piers!
                            Vector3 segRight = new Vector3(segDir.normalized.z, 0f, -segDir.normalized.x);
                            Vector3 d0 = new Vector3(prevPt.x, prevY + layerY, prevPt.z);
                            Vector3 d1 = new Vector3(p.x, y + layerY, p.z);

                            // Underside concrete box girder slab (width = road + 0.9m parapet flanges, depth = 0.95m)
                            AddExtrudedBeamSegment(brDeckVerts, brDeckUvs, brDeckTris, d0 + Vector3.down * 0.48f, d1 + Vector3.down * 0.48f, segRight, halfW + 0.48f, 0.95f);

                            // Solid left & right parapet guardrails (1.15m tall, 0.42m wide) so the bus cannot fall off
                            AddExtrudedBeamSegment(brParaVerts, brParaUvs, brParaTris,
                                d0 - segRight * (halfW + 0.22f) + Vector3.up * 0.58f,
                                d1 - segRight * (halfW + 0.22f) + Vector3.up * 0.58f,
                                segRight, 0.21f, 1.15f);
                            AddExtrudedBeamSegment(brParaVerts, brParaUvs, brParaTris,
                                d0 + segRight * (halfW + 0.22f) + Vector3.up * 0.58f,
                                d1 + segRight * (halfW + 0.22f) + Vector3.up * 0.58f,
                                segRight, 0.21f, 1.15f);

                            // Support piers spaced every 24m whenever deck is elevated > 1.8m above terrain/water
                            float segStartDist = distAccum - segLen;
                            while (nextPierDist < distAccum)
                            {
                                float t = Mathf.Clamp01((nextPierDist - segStartDist) / segLen);
                                Vector3 pierXZ = Vector3.Lerp(prevPt, p, t);
                                float pierBrY = Mathf.Lerp(prevBrY, brY, t);
                                if (pierBrY > 1.8f)
                                {
                                    float groundY = elev.SampleHeight(pierXZ.x, pierXZ.z, tileSize);
                                    float topY = groundY + pierBrY + layerY - 0.85f;
                                    float botY = groundY - 2.0f;
                                    float pierH = Mathf.Max(1.0f, topY - botY);
                                    float colOffset = Mathf.Max(1.8f, halfW * 0.58f);

                                    // Twin cylindrical-feel square concrete columns + wide pier cap beam
                                    AddBox(brPierVerts, brPierUvs, brPierTris,
                                        new Vector3(pierXZ.x, (topY + botY) * 0.5f, pierXZ.z) - segRight * colOffset,
                                        new Vector3(1.15f, pierH, 1.15f));
                                    AddBox(brPierVerts, brPierUvs, brPierTris,
                                        new Vector3(pierXZ.x, (topY + botY) * 0.5f, pierXZ.z) + segRight * colOffset,
                                        new Vector3(1.15f, pierH, 1.15f));
                                    AddExtrudedBeamSegment(brPierVerts, brPierUvs, brPierTris,
                                        new Vector3(pierXZ.x, topY - 0.35f, pierXZ.z) - segDir.normalized * 0.75f,
                                        new Vector3(pierXZ.x, topY - 0.35f, pierXZ.z) + segDir.normalized * 0.75f,
                                        segRight, halfW + 0.15f, 0.80f);
                                }
                                nextPierDist += 24f;
                            }
                        }
                    }
                }
            }

            CreateBatchedMeshObject(parent, "Roads", roadVerts, roadUvs, roadTris, mats.RoadMaterial, addCollider: true);
            CreateBatchedMeshObject(parent, "Sidewalks", swVerts, swUvs, swTris, mats.SidewalkMaterial, addCollider: true);
            if (curbVerts.Count > 0)
                CreateBatchedMeshObject(parent, "RoadCurbs", curbVerts, curbUvs, curbTris, mats.SidewalkMaterial, addCollider: false);
            if (brDeckVerts.Count > 0)
                CreateBatchedMeshObject(parent, "BridgeDecks", brDeckVerts, brDeckUvs, brDeckTris, mats.BuildingPlinthMaterial, addCollider: false);
            if (brParaVerts.Count > 0)
                CreateBatchedMeshObject(parent, "BridgeParapets", brParaVerts, brParaUvs, brParaTris, mats.BuildingParapetMaterial, addCollider: true);
            if (brPierVerts.Count > 0)
                CreateBatchedMeshObject(parent, "BridgePiers", brPierVerts, brPierUvs, brPierTris, mats.BuildingPlinthMaterial, addCollider: true);

            // Smooth unmarked asphalt discs over multi-way intersections (removes overlapping lane dashes & gaps!)
            if (junctionRadius.Count > 0)
            {
                var jVerts = new List<Vector3>();
                var jUvs = new List<Vector2>();
                var jTris = new List<int>();
                const int segments = 14;

                foreach (var kvp in junctionRadius)
                {
                    if (!nodePositions.TryGetValue(kvp.Key, out Vector3 center)) continue;
                    float brOff = junctionBridgeOffset.TryGetValue(kvp.Key, out float bo) ? bo : 0f;
                    float y = elev.SampleHeight(center.x, center.z, tileSize) + brOff + 0.22f;
                    float radius = kvp.Value;

                    int centerIdx = jVerts.Count;
                    jVerts.Add(new Vector3(center.x, y, center.z));
                    jUvs.Add(new Vector2(0.5f, 0.5f));

                    for (int s = 0; s <= segments; s++)
                    {
                        float a = (s / (float)segments) * Mathf.PI * 2f;
                        jVerts.Add(new Vector3(center.x + Mathf.Cos(a) * radius, y, center.z + Mathf.Sin(a) * radius));
                        jUvs.Add(new Vector2(0.5f + Mathf.Cos(a) * 0.5f, 0.5f + Mathf.Sin(a) * 0.5f));
                    }

                    for (int s = 0; s < segments; s++)
                    {
                        jTris.Add(centerIdx);
                        jTris.Add(centerIdx + s + 2);
                        jTris.Add(centerIdx + s + 1);
                    }
                }

                CreateBatchedMeshObject(parent, "RoadJunctionCaps", jVerts, jUvs, jTris, mats.JunctionAsphaltMaterial, addCollider: true);
            }
        }

        private static void BuildDeadEndBarricades(
            Transform parent,
            TileCoord coord,
            float tileSize,
            Dictionary<long, int> nodeDegrees,
            Dictionary<long, Vector3> nodePositions,
            Dictionary<long, Vector3> nodeDirections,
            ElevationService elev,
            MapMaterialLibrary mats)
        {
            float cx = coord.x * tileSize;
            float cz = coord.z * tileSize;
            float edgeCutoff = tileSize * 0.5f - 24f;

            GameObject barRoot = null;
            int placed = 0;

            foreach (var kvp in nodeDegrees)
            {
                if (kvp.Value != 1) continue; // Only true dead-end road tips
                if (!nodePositions.TryGetValue(kvp.Key, out Vector3 endPos)) continue;

                // Skip endpoints near tile borders because the road continues into the neighboring chunk
                if (Mathf.Abs(endPos.x - cx) >= edgeCutoff || Mathf.Abs(endPos.z - cz) >= edgeCutoff)
                    continue;

                if (barRoot == null)
                {
                    barRoot = new GameObject("DeadEndBarricades");
                    barRoot.transform.SetParent(parent, false);
                }

                Vector3 dir = nodeDirections.TryGetValue(kvp.Key, out Vector3 d) ? d : Vector3.forward;
                float y = elev.SampleHeight(endPos.x, endPos.z, tileSize) + 0.16f;

                GameObject barrierGo = new GameObject($"Barricade_{kvp.Key}");
                barrierGo.transform.SetParent(barRoot.transform, false);
                barrierGo.transform.position = new Vector3(endPos.x, y, endPos.z);
                barrierGo.transform.rotation = Quaternion.LookRotation(dir, Vector3.up);

                // Solid concrete Jersey barrier across the road end
                GameObject wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
                wall.name = "ConcreteBarrier";
                wall.transform.SetParent(barrierGo.transform, false);
                wall.transform.localPosition = new Vector3(0f, 0.55f, 0f);
                wall.transform.localScale = new Vector3(6.4f, 1.1f, 0.65f);
                wall.GetComponent<Renderer>().sharedMaterial = mats.BarricadeMaterial;

                // Two glowing warning beacons on top of the barrier
                for (int b = -1; b <= 1; b += 2)
                {
                    GameObject beacon = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                    beacon.name = b < 0 ? "BeaconL" : "BeaconR";
                    beacon.transform.SetParent(barrierGo.transform, false);
                    beacon.transform.localPosition = new Vector3(b * 2.4f, 1.25f, 0f);
                    beacon.transform.localScale = new Vector3(0.28f, 0.28f, 0.28f);
                    Object.Destroy(beacon.GetComponent<Collider>());
                    beacon.GetComponent<Renderer>().sharedMaterial = mats.BarricadeBeaconMaterial;
                }

                placed++;
                if (placed >= 24) break;
            }
        }

        private static void BuildAreasMesh(
            Transform parent,
            List<OsmPolygonArea> areas,
            List<OsmRoad> roads,
            ElevationService elev,
            float tileSize,
            MapMaterialLibrary mats)
        {
            if (areas == null || areas.Count == 0) return;

            var waterVerts = new List<Vector3>();
            var waterUvs = new List<Vector2>();
            var waterTris = new List<int>();

            var parkVerts = new List<Vector3>();
            var parkUvs = new List<Vector2>();
            var parkTris = new List<int>();

            var treePositions = new List<Vector3>();

            for (int a = 0; a < areas.Count; a++)
            {
                OsmPolygonArea area = areas[a];
                if (area.FootprintXZ.Count < 3) continue;

                List<int> polyTris = TriangulatePolygon(area.FootprintXZ);
                if (polyTris.Count < 3) continue;

                var targetVerts = area.IsWater ? waterVerts : parkVerts;
                var targetUvs = area.IsWater ? waterUvs : parkUvs;
                var targetTris = area.IsWater ? waterTris : parkTris;

                int vOffset = targetVerts.Count;
                float yOffset = area.IsWater ? -0.05f : 0.02f;

                for (int i = 0; i < area.FootprintXZ.Count; i++)
                {
                    Vector2 pt = area.FootprintXZ[i];
                    float y = elev.SampleHeight(pt.x, pt.y, tileSize) + yOffset;
                    targetVerts.Add(new Vector3(pt.x, y, pt.y));
                    targetUvs.Add(pt * 0.05f);
                }

                for (int t = 0; t < polyTris.Count; t++)
                {
                    targetTris.Add(vOffset + polyTris[t]);
                }

                if (!area.IsWater && area.FootprintXZ.Count >= 3)
                {
                    Vector2 centroid = Vector2.zero;
                    for (int i = 0; i < area.FootprintXZ.Count; i++) centroid += area.FootprintXZ[i];
                    centroid /= area.FootprintXZ.Count;

                    for (int i = 0; i < area.FootprintXZ.Count && i < 6; i++)
                    {
                        Vector2 pos2 = Vector2.Lerp(centroid, area.FootprintXZ[i], 0.55f);
                        float ty = elev.SampleHeight(pos2.x, pos2.y, tileSize);
                        Vector3 tp = new Vector3(pos2.x, ty, pos2.y);
                        if (roads == null || !IsPointNearAnyRoad(tp, roads, extraMargin: 3.4f))
                            treePositions.Add(tp);
                    }
                }
            }

            if (waterVerts.Count > 0)
                CreateBatchedMeshObject(parent, "Water", waterVerts, waterUvs, waterTris, mats.WaterMaterial, addCollider: false);
            if (parkVerts.Count > 0)
                CreateBatchedMeshObject(parent, "Parks", parkVerts, parkUvs, parkTris, mats.ParkMaterial, addCollider: false);
            if (treePositions.Count > 0)
                BuildBatchedTrees(parent, treePositions, mats);
        }

        private static void BuildStreetFurniture(
            Transform parent,
            List<OsmRoad> roads,
            Dictionary<long, int> nodeDegrees,
            Dictionary<long, Vector3> nodePositions,
            ElevationService elev,
            float tileSize,
            MapMaterialLibrary mats)
        {
            if (roads == null || roads.Count == 0) return;

            var poleVerts = new List<Vector3>();
            var poleUvs = new List<Vector2>();
            var poleTris = new List<int>();

            var lampVerts = new List<Vector3>();
            var lampUvs = new List<Vector2>();
            var lampTris = new List<int>();

            var roadsideTrees = new List<Vector3>();
            var nightLightPositions = new List<Vector3>();
            var nightGlowPositions = new List<Vector3>();
            const int maxPointLightsPerTile = 16;

            var junctionPts = new List<Vector2>();
            foreach (var kvp in nodeDegrees)
            {
                if (kvp.Value >= 3 && nodePositions.TryGetValue(kvp.Key, out Vector3 jp))
                    junctionPts.Add(new Vector2(jp.x, jp.z));
            }

            for (int r = 0; r < roads.Count; r++)
            {
                OsmRoad road = roads[r];
                if (road.IsBridge || road.Points.Count < 2 || road.WidthMeters < 6.5f) continue;

                float sideOffset = road.WidthMeters * 0.5f + 2.6f;
                float distAccum = 0f;
                float nextLamp = 20f;
                float nextTree = 36f;

                for (int i = 0; i < road.Points.Count - 1; i++)
                {
                    Vector3 a = road.Points[i];
                    Vector3 b = road.Points[i + 1];
                    Vector3 seg = b - a;
                    seg.y = 0f;
                    float segLen = seg.magnitude;
                    if (segLen < 6f) { distAccum += segLen; continue; }

                    Vector3 dir = seg / segLen;
                    Vector3 right = new Vector3(dir.z, 0f, -dir.x);

                    while (nextLamp < distAccum + segLen)
                    {
                        float t = (nextLamp - distAccum) / segLen;
                        Vector3 p = Vector3.Lerp(a, b, t);
                        float y = elev.SampleHeight(p.x, p.z, tileSize);
                        Vector3 poleBase = new Vector3(p.x, y, p.z) + right * sideOffset;

                        // Keep pole strictly off EVERY road and away from EVERY intersection corner
                        bool clearOfRoads = !IsPointNearAnyRoad(poleBase, roads, extraMargin: 2.3f);
                        bool clearOfJunctions = !IsNearAnyJunction(poleBase, junctionPts, 11.5f);
                        if (clearOfRoads && clearOfJunctions)
                        {
                            AddBox(poleVerts, poleUvs, poleTris, poleBase + new Vector3(0f, 3.25f, 0f), new Vector3(0.20f, 6.5f, 0.20f));
                            Vector3 armCenter = poleBase + new Vector3(0f, 6.4f, 0f) - right * 1.15f;
                            AddBox(poleVerts, poleUvs, poleTris, armCenter, new Vector3(2.3f, 0.16f, 0.20f));
                            Vector3 lampPos = armCenter - right * 0.85f + new Vector3(0f, -0.14f, 0f);
                            AddBox(lampVerts, lampUvs, lampTris, lampPos, new Vector3(0.75f, 0.18f, 0.36f));

                            if (nightGlowPositions.Count < 28)
                            {
                                nightGlowPositions.Add(new Vector3(lampPos.x, y + 0.28f, lampPos.z));
                            }
                            if (road.WidthMeters >= 7.5f && nightLightPositions.Count < maxPointLightsPerTile)
                            {
                                nightLightPositions.Add(lampPos + new Vector3(0f, -0.45f, 0f));
                            }
                        }
                        nextLamp += 42f;
                    }

                    if (road.WidthMeters >= 8f)
                    {
                        while (nextTree < distAccum + segLen)
                        {
                            float t = (nextTree - distAccum) / segLen;
                            Vector3 p = Vector3.Lerp(a, b, t);
                            float y = elev.SampleHeight(p.x, p.z, tileSize);
                            Vector3 treePos = new Vector3(p.x, y, p.z) - right * (sideOffset + 2.0f);
                            if (!IsPointNearAnyRoad(treePos, roads, extraMargin: 3.4f) &&
                                !IsNearAnyJunction(treePos, junctionPts, 13f))
                            {
                                roadsideTrees.Add(treePos);
                            }
                            nextTree += 52f;
                        }
                    }

                    distAccum += segLen;
                }
            }

            if (poleVerts.Count > 0)
                CreateBatchedMeshObject(parent, "StreetLightPoles", poleVerts, poleUvs, poleTris, mats.StreetPoleMaterial, addCollider: true);
            if (lampVerts.Count > 0)
                CreateBatchedMeshObject(parent, "StreetLightLamps", lampVerts, lampUvs, lampTris, mats.StreetLampMaterial, addCollider: false);

            if (nightLightPositions.Count > 0 || nightGlowPositions.Count > 0)
            {
                GameObject lightsRoot = new GameObject("StreetNightLights");
                lightsRoot.transform.SetParent(parent, false);
                var switcher = lightsRoot.AddComponent<NightStreetLightGroup>();

                var lightList = new List<Light>(nightLightPositions.Count);
                for (int i = 0; i < nightLightPositions.Count; i++)
                {
                    GameObject lg = new GameObject($"SLight_{i}");
                    lg.transform.SetParent(lightsRoot.transform, false);
                    lg.transform.localPosition = nightLightPositions[i];
                    Light pl = lg.AddComponent<Light>();
                    pl.type = LightType.Point;
                    pl.color = new Color(1f, 0.86f, 0.56f);
                    pl.range = 30f;
                    pl.intensity = 6.5f;
                    pl.enabled = false;
                    lightList.Add(pl);
                }

                var glowList = new List<GameObject>(nightGlowPositions.Count);
                for (int i = 0; i < nightGlowPositions.Count; i++)
                {
                    GameObject pool = GameObject.CreatePrimitive(PrimitiveType.Quad);
                    pool.name = $"LightPool_{i}";
                    pool.transform.SetParent(lightsRoot.transform, false);
                    pool.transform.localPosition = nightGlowPositions[i];
                    pool.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                    pool.transform.localScale = new Vector3(14f, 14f, 1f);
                    Object.Destroy(pool.GetComponent<Collider>());
                    Renderer pr = pool.GetComponent<Renderer>();
                    pr.sharedMaterial = mats.StreetLightPoolMaterial;
                    pr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    pool.SetActive(false);
                    glowList.Add(pool);
                }

                switcher.Bind(lightList.ToArray(), glowList.ToArray());
            }

            if (roadsideTrees.Count > 0)
                BuildBatchedTrees(parent, roadsideTrees, mats, "Roadside");
        }

        private static bool IsNearAnyJunction(Vector3 pt, List<Vector2> junctions, float minRadius)
        {
            Vector2 p = new Vector2(pt.x, pt.z);
            float rSq = minRadius * minRadius;
            for (int i = 0; i < junctions.Count; i++)
            {
                if ((p - junctions[i]).sqrMagnitude < rSq) return true;
            }
            return false;
        }

        public static bool IsPointNearAnyRoad(Vector3 pt, List<OsmRoad> roads, float extraMargin)
        {
            Vector2 p = new Vector2(pt.x, pt.z);
            for (int r = 0; r < roads.Count; r++)
            {
                OsmRoad road = roads[r];
                float clearDist = road.WidthMeters * 0.5f + extraMargin;
                float clearSq = clearDist * clearDist;
                for (int i = 0; i < road.Points.Count - 1; i++)
                {
                    Vector2 a = new Vector2(road.Points[i].x, road.Points[i].z);
                    Vector2 b = new Vector2(road.Points[i + 1].x, road.Points[i + 1].z);
                    if (DistanceSqToSegmentXZ(p, a, b) < clearSq) return true;
                }
            }
            return false;
        }

        private static bool IsPointNearAnyOtherRoad(Vector3 pt, List<OsmRoad> roads, OsmRoad ignoreRoad, float extraMargin)
        {
            Vector2 p = new Vector2(pt.x, pt.z);
            for (int r = 0; r < roads.Count; r++)
            {
                OsmRoad road = roads[r];
                if (road == ignoreRoad) continue;
                float clearDist = road.WidthMeters * 0.5f + extraMargin;
                float clearSq = clearDist * clearDist;
                for (int i = 0; i < road.Points.Count - 1; i++)
                {
                    Vector2 a = new Vector2(road.Points[i].x, road.Points[i].z);
                    Vector2 b = new Vector2(road.Points[i + 1].x, road.Points[i + 1].z);
                    if (DistanceSqToSegmentXZ(p, a, b) < clearSq) return true;
                }
            }
            return false;
        }

        private static float DistanceSqToSegmentXZ(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float lenSq = ab.sqrMagnitude;
            if (lenSq < 1e-4f) return (p - a).sqrMagnitude;
            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / lenSq);
            Vector2 closest = a + ab * t;
            return (p - closest).sqrMagnitude;
        }

        private static void BuildBatchedTrees(Transform parent, List<Vector3> positions, MapMaterialLibrary mats, string prefix = "Park")
        {
            var trunkVerts = new List<Vector3>();
            var trunkUvs = new List<Vector2>();
            var trunkTris = new List<int>();

            var crownVerts = new List<Vector3>();
            var crownUvs = new List<Vector2>();
            var crownTris = new List<int>();

            for (int i = 0; i < positions.Count; i++)
            {
                Vector3 p = positions[i];
                AddBox(trunkVerts, trunkUvs, trunkTris, p + new Vector3(0f, 1.55f, 0f), new Vector3(0.46f, 3.1f, 0.46f));
                AddBox(crownVerts, crownUvs, crownTris, p + new Vector3(0f, 3.85f, 0f), new Vector3(3.4f, 2.2f, 3.4f));
                AddBox(crownVerts, crownUvs, crownTris, p + new Vector3(0f, 5.35f, 0f), new Vector3(2.2f, 1.6f, 2.2f));
            }

            CreateBatchedMeshObject(parent, $"{prefix}TreeTrunks", trunkVerts, trunkUvs, trunkTris, mats.TreeTrunkMaterial, addCollider: true);
            CreateBatchedMeshObject(parent, $"{prefix}TreeFoliage", crownVerts, crownUvs, crownTris, mats.TreeFoliageMaterial, addCollider: false);
        }

        private static void BuildBuildingsBatched(
            Transform parent,
            List<OsmBuilding> buildings,
            List<OsmRoad> roads,
            ElevationService elev,
            float tileSize,
            MapMaterialLibrary mats)
        {
            if (buildings == null || buildings.Count == 0) return;

            int variantCount = mats.BuildingFacadeMaterials.Length;
            var wallVerts = new List<Vector3>[variantCount];
            var wallUvs = new List<Vector2>[variantCount];
            var wallTris = new List<int>[variantCount];
            for (int v = 0; v < variantCount; v++)
            {
                wallVerts[v] = new List<Vector3>();
                wallUvs[v] = new List<Vector2>();
                wallTris[v] = new List<int>();
            }

            var plinthVerts = new List<Vector3>();
            var plinthUvs = new List<Vector2>();
            var plinthTris = new List<int>();

            var parapetVerts = new List<Vector3>();
            var parapetUvs = new List<Vector2>();
            var parapetTris = new List<int>();

            var roofVerts = new List<Vector3>();
            var roofUvs = new List<Vector2>();
            var roofTris = new List<int>();

            for (int b = 0; b < buildings.Count; b++)
            {
                OsmBuilding bld = buildings[b];
                if (bld.FootprintXZ.Count < 3) continue;

                EnsureCounterClockwise(bld.FootprintXZ);
                int variant = Mathf.Clamp(bld.ColorVariant, 0, variantCount - 1);

                Vector2 centroid = Vector2.zero;
                for (int i = 0; i < bld.FootprintXZ.Count; i++) centroid += bld.FootprintXZ[i];
                centroid /= bld.FootprintXZ.Count;
                if (roads != null && IsPointNearAnyRoad(new Vector3(centroid.x, 0f, centroid.y), roads, extraMargin: 1.5f))
                    continue;

                float groundY = elev.SampleHeight(centroid.x, centroid.y, tileSize) - 0.5f;
                float plinthH = Mathf.Min(2.4f, bld.HeightMeters * 0.25f);
                float plinthTop = groundY + plinthH + 0.5f;
                float topY = groundY + bld.HeightMeters + 0.5f;
                float parapetTop = topY + 0.75f;

                var wv = wallVerts[variant];
                var wu = wallUvs[variant];
                var wt = wallTris[variant];

                int n = bld.FootprintXZ.Count;
                for (int i = 0; i < n; i++)
                {
                    Vector2 a = bld.FootprintXZ[i];
                    Vector2 c = bld.FootprintXZ[(i + 1) % n];
                    float edgeLen = Vector2.Distance(a, c);
                    float uScale = Mathf.Max(1f, Mathf.Round(edgeLen / 5.5f));
                    float vScale = Mathf.Max(1f, Mathf.Round((topY - plinthTop) / 3.2f));

                    // Outward-facing wall winding in Unity left-handed coords: (vi, vi+2, vi+1) and (vi, vi+3, vi+2)
                    // (Previously reversed, causing backface-culled paper-thin inside-out buildings!)
                    AddOutwardWallQuad(plinthVerts, plinthUvs, plinthTris, a, c, groundY, plinthTop, uScale, 1f);
                    AddOutwardWallQuad(wv, wu, wt, a, c, plinthTop, topY, uScale, vScale);
                    AddOutwardWallQuad(parapetVerts, parapetUvs, parapetTris, a, c, topY, parapetTop, uScale, 0.3f);
                }

                // Roof surface
                List<int> rTris = TriangulatePolygon(bld.FootprintXZ);
                int rOffset = roofVerts.Count;
                for (int i = 0; i < n; i++)
                {
                    Vector2 p = bld.FootprintXZ[i];
                    roofVerts.Add(new Vector3(p.x, topY, p.y));
                    roofUvs.Add(p * 0.1f);
                }
                for (int t = 0; t < rTris.Count; t++)
                {
                    roofTris.Add(rOffset + rTris[t]);
                }

                // Rooftop mechanical/stairwell penthouse on taller buildings
                if (bld.HeightMeters >= 11f)
                {
                    float phH = 2.4f;
                    AddBox(parapetVerts, parapetUvs, parapetTris,
                        new Vector3(centroid.x, topY + phH * 0.5f, centroid.y),
                        new Vector3(3.4f, phH, 2.8f));
                }
            }

            GameObject buildingsRoot = new GameObject("Buildings");
            buildingsRoot.transform.SetParent(parent, false);

            var renderers = new List<Renderer>();
            for (int v = 0; v < variantCount; v++)
            {
                if (wallVerts[v].Count == 0) continue;
                GameObject batchGo = CreateBatchedMeshObject(
                    buildingsRoot.transform,
                    $"BuildingWalls_{v}",
                    wallVerts[v], wallUvs[v], wallTris[v],
                    mats.BuildingFacadeMaterials[v],
                    addCollider: true);
                if (batchGo != null) renderers.Add(batchGo.GetComponent<Renderer>());
            }

            if (plinthVerts.Count > 0)
            {
                GameObject plinthGo = CreateBatchedMeshObject(buildingsRoot.transform, "BuildingPlinths", plinthVerts, plinthUvs, plinthTris, mats.BuildingPlinthMaterial, addCollider: true);
                if (plinthGo != null) renderers.Add(plinthGo.GetComponent<Renderer>());
            }

            if (parapetVerts.Count > 0)
            {
                GameObject paraGo = CreateBatchedMeshObject(buildingsRoot.transform, "BuildingParapets", parapetVerts, parapetUvs, parapetTris, mats.BuildingParapetMaterial, addCollider: false);
                if (paraGo != null) renderers.Add(paraGo.GetComponent<Renderer>());
            }

            if (roofVerts.Count > 0)
            {
                GameObject roofGo = CreateBatchedMeshObject(buildingsRoot.transform, "BuildingRoofs", roofVerts, roofUvs, roofTris, mats.RoofMaterial, addCollider: false);
                if (roofGo != null) renderers.Add(roofGo.GetComponent<Renderer>());
            }

            if (renderers.Count > 0)
            {
                LODGroup lod = buildingsRoot.AddComponent<LODGroup>();
                lod.SetLODs(new[] { new LOD(0.03f, renderers.ToArray()) });
                lod.RecalculateBounds();
            }
        }

        private static void AddOutwardWallQuad(
            List<Vector3> verts, List<Vector2> uvs, List<int> tris,
            Vector2 a, Vector2 c, float bottomY, float topY, float uScale, float vScale)
        {
            int vi = verts.Count;
            verts.Add(new Vector3(a.x, bottomY, a.y));
            verts.Add(new Vector3(c.x, bottomY, c.y));
            verts.Add(new Vector3(c.x, topY, c.y));
            verts.Add(new Vector3(a.x, topY, a.y));

            uvs.Add(new Vector2(0f, 0f));
            uvs.Add(new Vector2(uScale, 0f));
            uvs.Add(new Vector2(uScale, vScale));
            uvs.Add(new Vector2(0f, vScale));

            // Proper outward-facing CW winding for CCW XZ footprint in Unity left-handed coords
            tris.Add(vi); tris.Add(vi + 2); tris.Add(vi + 1);
            tris.Add(vi); tris.Add(vi + 3); tris.Add(vi + 2);
        }

        private static GameObject CreateBatchedMeshObject(
            Transform parent,
            string name,
            List<Vector3> verts,
            List<Vector2> uvs,
            List<int> tris,
            Material mat,
            bool addCollider)
        {
            if (verts.Count == 0 || tris.Count == 0) return null;

            Mesh mesh = new Mesh { name = name };
            if (verts.Count > 65000)
                mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;

            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();

            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = mat;
            if (addCollider)
            {
                go.AddComponent<MeshCollider>().sharedMesh = mesh;
            }
            return go;
        }

        private static void AddExtrudedBeamSegment(
            List<Vector3> verts, List<Vector2> uvs, List<int> tris,
            Vector3 p0, Vector3 p1, Vector3 right, float halfWidth, float height)
        {
            float hh = height * 0.5f;
            Vector3 l0b = p0 - right * halfWidth - Vector3.up * hh;
            Vector3 r0b = p0 + right * halfWidth - Vector3.up * hh;
            Vector3 r0t = p0 + right * halfWidth + Vector3.up * hh;
            Vector3 l0t = p0 - right * halfWidth + Vector3.up * hh;
            Vector3 l1b = p1 - right * halfWidth - Vector3.up * hh;
            Vector3 r1b = p1 + right * halfWidth - Vector3.up * hh;
            Vector3 r1t = p1 + right * halfWidth + Vector3.up * hh;
            Vector3 l1t = p1 - right * halfWidth + Vector3.up * hh;

            AddQuad(verts, uvs, tris, l0t, r0t, r1t, l1t); // Top
            AddQuad(verts, uvs, tris, r0b, l0b, l1b, r1b); // Bottom
            AddQuad(verts, uvs, tris, l0b, l0t, l1t, l1b); // Left
            AddQuad(verts, uvs, tris, r0t, r0b, r1b, r1t); // Right
        }

        private static void AddQuad(
            List<Vector3> verts, List<Vector2> uvs, List<int> tris,
            Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            int vi = verts.Count;
            verts.Add(a); verts.Add(b); verts.Add(c); verts.Add(d);
            uvs.Add(new Vector2(0, 0)); uvs.Add(new Vector2(1, 0)); uvs.Add(new Vector2(1, 1)); uvs.Add(new Vector2(0, 1));
            tris.Add(vi); tris.Add(vi + 2); tris.Add(vi + 1);
            tris.Add(vi); tris.Add(vi + 3); tris.Add(vi + 2);
        }

        private static void AddAlignedCurb(
            List<Vector3> verts, List<Vector2> uvs, List<int> tris,
            Vector3 p0, Vector3 p1, Vector3 right, float innerOffset, float width)
        {
            const float curbH = 0.14f;
            Vector3 in0 = p0 + right * innerOffset;
            Vector3 in1 = p1 + right * innerOffset;
            Vector3 out0 = in0 + right * width;
            Vector3 out1 = in1 + right * width;

            int v = verts.Count;
            verts.Add(in0 + Vector3.up * curbH);
            verts.Add(out0 + Vector3.up * curbH);
            verts.Add(out1 + Vector3.up * curbH);
            verts.Add(in1 + Vector3.up * curbH);
            uvs.Add(new Vector2(0, 0)); uvs.Add(new Vector2(1, 0)); uvs.Add(new Vector2(1, 1)); uvs.Add(new Vector2(0, 1));
            tris.Add(v); tris.Add(v + 2); tris.Add(v + 1);
            tris.Add(v); tris.Add(v + 3); tris.Add(v + 2);

            int sv = verts.Count;
            verts.Add(in0);
            verts.Add(in0 + Vector3.up * curbH);
            verts.Add(in1 + Vector3.up * curbH);
            verts.Add(in1);
            uvs.Add(new Vector2(0, 0)); uvs.Add(new Vector2(0, 1)); uvs.Add(new Vector2(1, 1)); uvs.Add(new Vector2(1, 0));
            tris.Add(sv); tris.Add(sv + 1); tris.Add(sv + 2);
            tris.Add(sv); tris.Add(sv + 2); tris.Add(sv + 3);
        }

        private static void AddBox(List<Vector3> verts, List<Vector2> uvs, List<int> tris, Vector3 center, Vector3 size)
        {
            Vector3 h = size * 0.5f;
            Vector3[] corners =
            {
                center + new Vector3(-h.x, -h.y, -h.z),
                center + new Vector3( h.x, -h.y, -h.z),
                center + new Vector3( h.x,  h.y, -h.z),
                center + new Vector3(-h.x,  h.y, -h.z),
                center + new Vector3(-h.x, -h.y,  h.z),
                center + new Vector3( h.x, -h.y,  h.z),
                center + new Vector3( h.x,  h.y,  h.z),
                center + new Vector3(-h.x,  h.y,  h.z)
            };

            int[] faceIdx =
            {
                0, 3, 2, 1,
                5, 6, 7, 4,
                4, 7, 3, 0,
                1, 2, 6, 5,
                3, 7, 6, 2
            };

            for (int f = 0; f < 5; f++)
            {
                int vi = verts.Count;
                for (int c = 0; c < 4; c++)
                {
                    verts.Add(corners[faceIdx[f * 4 + c]]);
                }
                uvs.Add(new Vector2(0, 0));
                uvs.Add(new Vector2(0, 1));
                uvs.Add(new Vector2(1, 1));
                uvs.Add(new Vector2(1, 0));

                tris.Add(vi); tris.Add(vi + 1); tris.Add(vi + 2);
                tris.Add(vi); tris.Add(vi + 2); tris.Add(vi + 3);
            }
        }

        private static void EnsureCounterClockwise(List<Vector2> poly)
        {
            float area = 0f;
            for (int i = 0; i < poly.Count; i++)
            {
                Vector2 a = poly[i];
                Vector2 b = poly[(i + 1) % poly.Count];
                area += (a.x * b.y - b.x * a.y);
            }
            if (area < 0f) poly.Reverse();
        }

        private static List<int> TriangulatePolygon(List<Vector2> points)
        {
            var indices = new List<int>();
            int n = points.Count;
            if (n < 3) return indices;

            var poly = new List<Vector2>(points);
            EnsureCounterClockwise(poly);
            bool reversed = !ApproximatelySameOrder(points, poly);

            int[] V = new int[n];
            for (int i = 0; i < n; i++) V[i] = reversed ? (n - 1 - i) : i;

            int nv = n;
            int count = 2 * nv;
            for (int m = 0, v = nv - 1; nv > 2;)
            {
                if ((count--) <= 0) break;

                int u = v; if (nv <= u) u = 0;
                v = u + 1; if (nv <= v) v = 0;
                int w = v + 1; if (nv <= w) w = 0;

                if (Snip(points, u, v, w, nv, V))
                {
                    indices.Add(V[u]);
                    indices.Add(V[w]);
                    indices.Add(V[v]);
                    m++;
                    for (int s = v, t = v + 1; t < nv; s++, t++) V[s] = V[t];
                    nv--;
                    count = 2 * nv;
                }
            }
            return indices;
        }

        private static bool ApproximatelySameOrder(List<Vector2> a, List<Vector2> b)
        {
            return Vector2.SqrMagnitude(a[0] - b[0]) < 1e-6f && Vector2.SqrMagnitude(a[1] - b[1]) < 1e-6f;
        }

        private static bool Snip(List<Vector2> pts, int u, int v, int w, int n, int[] V)
        {
            Vector2 A = pts[V[u]];
            Vector2 B = pts[V[v]];
            Vector2 C = pts[V[w]];
            if (Mathf.Epsilon > (((B.x - A.x) * (C.y - A.y)) - ((B.y - A.y) * (C.x - A.x))))
                return false;

            for (int p = 0; p < n; p++)
            {
                if ((p == u) || (p == v) || (p == w)) continue;
                if (InsideTriangle(A, B, C, pts[V[p]])) return false;
            }
            return true;
        }

        private static bool InsideTriangle(Vector2 A, Vector2 B, Vector2 C, Vector2 P)
        {
            float ax = C.x - B.x, ay = C.y - B.y;
            float bx = A.x - C.x, by = A.y - C.y;
            float cx = B.x - A.x, cy = B.y - A.y;
            float apx = P.x - A.x, apy = P.y - A.y;
            float bpx = P.x - B.x, bpy = P.y - B.y;
            float cpx = P.x - C.x, cpy = P.y - C.y;

            float aCrossBP = ax * bpy - ay * bpx;
            float cCrossAP = cx * apy - cy * apx;
            float bCrossCP = bx * cpy - by * cpx;
            return (aCrossBP >= 0f) && (bCrossCP >= 0f) && (cCrossAP >= 0f);
        }
    }
}
