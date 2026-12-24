using System.Collections.Generic;
using BusGame.Utils;
using UnityEngine;

namespace BusGame.Map
{
    /// <summary>
    /// Converts parsed OSM data + smoothed Elevation grids into clean, layer-isolated meshes per 500m tile:
    /// - True merged unmarked junction polygons (no overlapping road meshes, crossing lane lines, gaps, or Z-fighting!)
    /// - Layer-aware NodeLayerKey so bridge/flyover roads NEVER merge with ground-level roads
    /// - Roundabout unmarked surfaces + raised central islands for junction=roundabout
    /// - Smooth-ramped 3D bridges with underside box girders, solid parapet guardrails & twin-column piers
    /// - Dead-end striped concrete Jersey barricades placed at exact deck/ground height
    /// - Footpath-only streetlights (arm facing road) & trees, plus optional broken-junction debug markers
    /// </summary>
    public static class TileMeshBuilder
    {
        /// <summary>Toggle ON to display tall glowing debug markers on suspicious/broken junctions.</summary>
        public static bool EnableJunctionDebug = false;

        /// <summary>
        /// Single-area realism preview (Task 5): upgrades ONLY the starting center tile (0,0) with
        /// varied shopfronts/awnings, organic multi-lobe trees, bus stop shelters, benches, bollards,
        /// and rooftop water tanks before rolling out across all tiles.
        /// </summary>
        public static bool EnableHeroAreaUpgrade = true;

        private const float FootpathWidth = 2.4f;
        private const float RoadBaseOffset = 0.16f;
        private const float SidewalkBaseOffset = 0.08f;

        private struct JunctionArm
        {
            public OsmRoad Road;
            public int NodeIdx;
            public int NeighborIdx;
            public bool IsStart;
            public Vector3 DirOut;
            public float Angle;
            public float HalfWidth;
            public float SegLen;
            public float TrimDist;
            public bool TrimClamped;
            public Vector3 RightOut;
            public Vector3 LeftCorner;
            public Vector3 RightCorner;
        }

        public static GameObject BuildTileObject(
            MapTileData tile,
            ElevationGridData elevation,
            ElevationService elevationService,
            float tileSizeMeters,
            MapMaterialLibrary materials)
        {
            GameObject root = new GameObject($"MapTile_{tile.Coord.x}_{tile.Coord.z}");
            tile.DebugIssues.Clear();

            var preBridgeCounts = ComputeBridgeNodeCounts(tile.Roads);
            var preDegrees = ComputeLayerNodeDegrees(tile.Roads, out _, out _, out _, preBridgeCounts);
            var splitRoads = SplitRoadsAtInteriorJunctions(tile.Roads, preDegrees);

            var bridgeNodeCounts = ComputeBridgeNodeCounts(splitRoads);
            var layerNodeDegrees = ComputeLayerNodeDegrees(splitRoads, out var layerNodePositions, out var layerNodeDirections, out var layerNodeBridgeOffset, bridgeNodeCounts);

            bool isHeroTile = EnableHeroAreaUpgrade && tile.Coord.x == 0 && tile.Coord.z == 0;

            BuildGroundMesh(root.transform, tile.Coord, elevation, tileSizeMeters, materials.GroundMaterial);
            BuildRoadsAndJunctions(
                root.transform, tile, splitRoads, bridgeNodeCounts,
                layerNodeDegrees, layerNodePositions, layerNodeBridgeOffset,
                elevationService, tileSizeMeters, materials,
                out var junctionTrimZones);

            BuildDeadEndBarricades(
                root.transform, tile, tileSizeMeters,
                layerNodeDegrees, layerNodePositions, layerNodeDirections, layerNodeBridgeOffset,
                elevationService, materials);

            BuildStreetFurniture(
                root.transform, splitRoads,
                layerNodeDegrees, layerNodePositions, junctionTrimZones,
                elevationService, tileSizeMeters, materials, isHeroTile);

            BuildAreasMesh(root.transform, tile.Areas, splitRoads, elevationService, tileSizeMeters, materials, isHeroTile);
            BuildBuildingsBatched(root.transform, tile.Buildings, splitRoads, elevationService, tileSizeMeters, materials, isHeroTile);

            // Detect multi-layer bridge crossings and broken dead-end connections for debug diagnostics
            AnalyzeMultiLayerAndDeadEnds(tile, splitRoads, layerNodeDegrees, layerNodePositions, layerNodeBridgeOffset, elevationService, tileSizeMeters);

            if (EnableJunctionDebug && tile.DebugIssues.Count > 0)
            {
                BuildDebugMarkers(root.transform, tile.DebugIssues);
            }

            return root;
        }

        /// <summary>
        /// Splits multi-segment ways at any interior vertex with degree >= 3 on the same layer
        /// so T-junctions, 4/5-way crossings, and roundabout entries always merge cleanly into
        /// unified junction polygons without crossing lane lines.
        /// </summary>
        private static List<OsmRoad> SplitRoadsAtInteriorJunctions(List<OsmRoad> roads, Dictionary<NodeLayerKey, int> degrees)
        {
            var result = new List<OsmRoad>(roads != null ? roads.Count : 0);
            if (roads == null) return result;

            for (int r = 0; r < roads.Count; r++)
            {
                OsmRoad rd = roads[r];
                int n = rd.Points.Count;
                if (n < 3 || rd.NodeIds.Count != n)
                {
                    result.Add(rd);
                    continue;
                }

                int segStart = 0;
                for (int i = 1; i < n - 1; i++)
                {
                    var key = new NodeLayerKey(rd.NodeIds[i], rd.Layer);
                    if (degrees.TryGetValue(key, out int deg) && deg >= 3)
                    {
                        result.Add(CloneSubRoad(rd, segStart, i));
                        segStart = i;
                    }
                }

                if (segStart == 0) result.Add(rd);
                else result.Add(CloneSubRoad(rd, segStart, n - 1));
            }
            return result;
        }

        private static OsmRoad CloneSubRoad(OsmRoad src, int fromIdx, int toIdx)
        {
            int count = toIdx - fromIdx + 1;
            return new OsmRoad
            {
                WayId = src.WayId,
                Name = src.Name,
                HighwayType = src.HighwayType,
                WidthMeters = src.WidthMeters,
                HasExplicitWidth = src.HasExplicitWidth,
                SpeedLimitKmh = src.SpeedLimitKmh,
                IsOneWay = src.IsOneWay,
                IsRoundabout = src.IsRoundabout,
                Lanes = src.Lanes,
                IsBridge = src.IsBridge,
                Layer = src.Layer,
                Points = src.Points.GetRange(fromIdx, count),
                NodeIds = src.NodeIds.GetRange(fromIdx, count)
            };
        }

        public static Dictionary<NodeLayerKey, int> ComputeBridgeNodeCounts(List<OsmRoad> roads)
        {
            var counts = new Dictionary<NodeLayerKey, int>();
            if (roads == null) return counts;
            for (int r = 0; r < roads.Count; r++)
            {
                OsmRoad road = roads[r];
                if (!road.IsBridge || road.NodeIds == null) continue;
                int layer = road.Layer;
                for (int i = 0; i < road.NodeIds.Count; i++)
                {
                    var key = new NodeLayerKey(road.NodeIds[i], layer);
                    counts[key] = counts.TryGetValue(key, out int c) ? c + 1 : 1;
                }
            }
            return counts;
        }

        /// <summary>
        /// Computes smooth elevated deck heights above terrain/water for OSM bridge ways.
        /// Keeps seamless full height across consecutive same-layer bridge spans and smooth
        /// cosine approach ramps where a bridge meets ground-level roads.
        /// </summary>
        public static float[] ComputeBridgeOffsets(OsmRoad road, Dictionary<NodeLayerKey, int> bridgeNodeCounts)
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
            float peakHeight = Mathf.Min(layer * 4.8f, Mathf.Max(1.6f, totalLen * 0.16f));
            float rampLen = Mathf.Min(26f, totalLen * 0.32f);

            bool startIsBridgeCont = bridgeNodeCounts != null && road.NodeIds.Count == n &&
                bridgeNodeCounts.TryGetValue(new NodeLayerKey(road.NodeIds[0], road.Layer), out int sc) && sc >= 2;
            bool endIsBridgeCont = bridgeNodeCounts != null && road.NodeIds.Count == n &&
                bridgeNodeCounts.TryGetValue(new NodeLayerKey(road.NodeIds[n - 1], road.Layer), out int ec) && ec >= 2;

            for (int i = 0; i < n; i++)
            {
                float tStart = (startIsBridgeCont || rampLen < 0.5f) ? 1f : Mathf.Clamp01(cumDist[i] / rampLen);
                float tEnd = (endIsBridgeCont || rampLen < 0.5f) ? 1f : Mathf.Clamp01((totalLen - cumDist[i]) / rampLen);

                float sStart = 0.5f - 0.5f * Mathf.Cos(tStart * Mathf.PI);
                float sEnd = 0.5f - 0.5f * Mathf.Cos(tEnd * Mathf.PI);
                offsets[i] = peakHeight * Mathf.Min(sStart, sEnd);
            }
            return offsets;
        }

        private static Dictionary<NodeLayerKey, int> ComputeLayerNodeDegrees(
            List<OsmRoad> roads,
            out Dictionary<NodeLayerKey, Vector3> nodePositions,
            out Dictionary<NodeLayerKey, Vector3> nodeInDirections,
            out Dictionary<NodeLayerKey, float> nodeBridgeOffset,
            Dictionary<NodeLayerKey, int> bridgeNodeCounts)
        {
            var degrees = new Dictionary<NodeLayerKey, int>();
            nodePositions = new Dictionary<NodeLayerKey, Vector3>();
            nodeInDirections = new Dictionary<NodeLayerKey, Vector3>();
            nodeBridgeOffset = new Dictionary<NodeLayerKey, float>();
            if (roads == null) return degrees;

            for (int r = 0; r < roads.Count; r++)
            {
                OsmRoad road = roads[r];
                if (road.Points.Count < 2 || road.NodeIds.Count != road.Points.Count) continue;

                float[] brOff = road.IsBridge ? ComputeBridgeOffsets(road, bridgeNodeCounts) : null;

                for (int i = 0; i < road.Points.Count; i++)
                {
                    var key = new NodeLayerKey(road.NodeIds[i], road.Layer);
                    nodePositions[key] = road.Points[i];
                    if (!degrees.ContainsKey(key)) degrees[key] = 0;

                    float b = brOff != null ? brOff[i] : 0f;
                    if (!nodeBridgeOffset.TryGetValue(key, out float prevB) || b > prevB)
                        nodeBridgeOffset[key] = b;

                    if (i > 0)
                    {
                        degrees[key]++;
                        Vector3 d = road.Points[i] - road.Points[i - 1];
                        d.y = 0f;
                        if (d.sqrMagnitude > 0.01f) nodeInDirections[key] = d.normalized;
                    }
                    if (i < road.Points.Count - 1)
                    {
                        degrees[key]++;
                        if (!nodeInDirections.ContainsKey(key))
                        {
                            Vector3 d = road.Points[i] - road.Points[i + 1];
                            d.y = 0f;
                            if (d.sqrMagnitude > 0.01f) nodeInDirections[key] = d.normalized;
                        }
                    }
                }
            }
            return degrees;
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

        private static void BuildRoadsAndJunctions(
            Transform parent,
            MapTileData tile,
            List<OsmRoad> roads,
            Dictionary<NodeLayerKey, int> bridgeNodeCounts,
            Dictionary<NodeLayerKey, int> layerNodeDegrees,
            Dictionary<NodeLayerKey, Vector3> layerNodePositions,
            Dictionary<NodeLayerKey, float> layerNodeBridgeOffset,
            ElevationService elev,
            float tileSize,
            MapMaterialLibrary mats,
            out List<(Vector2 center, float radius, int layer)> junctionTrimZones)
        {
            junctionTrimZones = new List<(Vector2, float, int)>();
            if (roads == null || roads.Count == 0) return;

            // 1. Collect all road arms meeting at same-layer junctions (degree >= 3)
            var junctionArms = new Dictionary<NodeLayerKey, List<JunctionArm>>();
            var roadStartTrim = new float[roads.Count];
            var roadEndTrim = new float[roads.Count];
            var roadBrOffsets = new float[roads.Count][];

            for (int r = 0; r < roads.Count; r++)
            {
                OsmRoad road = roads[r];
                if (road.Points.Count < 2) continue;
                roadBrOffsets[r] = road.IsBridge ? ComputeBridgeOffsets(road, bridgeNodeCounts) : null;

                if (road.NodeIds.Count != road.Points.Count) continue;
                int n = road.Points.Count;

                RegisterArmIfJunction(junctionArms, layerNodeDegrees, road, 0, 1, isStart: true);
                RegisterArmIfJunction(junctionArms, layerNodeDegrees, road, n - 1, n - 2, isStart: false);
            }

            // 2. Build one unified fan-triangulated asphalt polygon per same-layer junction
            //    and record exact mouth trim distances so road ribbons stop cleanly at the mouth!
            var jVerts = new List<Vector3>();
            var jUvs = new List<Vector2>();
            var jTris = new List<int>();
            var jCurbVerts = new List<Vector3>();
            var jCurbUvs = new List<Vector2>();
            var jCurbTris = new List<int>();

            var roadIndexLookup = new Dictionary<OsmRoad, int>(roads.Count);
            for (int r = 0; r < roads.Count; r++) roadIndexLookup[roads[r]] = r;

            foreach (var kvp in junctionArms)
            {
                NodeLayerKey key = kvp.Key;
                List<JunctionArm> arms = kvp.Value;
                if (arms.Count < 3) continue;

                Vector3 centerXZ = layerNodePositions[key];
                float brY = layerNodeBridgeOffset.TryGetValue(key, out float bo) ? bo : 0f;
                float jY = elev.SampleHeight(centerXZ.x, centerXZ.z, tileSize) + brY + RoadBaseOffset;
                Vector3 center = new Vector3(centerXZ.x, jY, centerXZ.z);

                // Sort arms counter-clockwise around junction center by outward angle
                arms.Sort((a, b) => a.Angle.CompareTo(b.Angle));

                float maxHalfW = 0f;
                bool anyAcuteOrClamp = false;
                for (int i = 0; i < arms.Count; i++) maxHalfW = Mathf.Max(maxHalfW, arms[i].HalfWidth);

                // Compute exact trim distance for each arm so edges meet adjacent arms cleanly without overlap
                for (int i = 0; i < arms.Count; i++)
                {
                    JunctionArm arm = arms[i];
                    float neededTrim = maxHalfW * 0.75f;

                    for (int j = 0; j < arms.Count; j++)
                    {
                        if (i == j) continue;
                        float cosT = Vector3.Dot(arm.DirOut, arms[j].DirOut);
                        float sinT = Mathf.Sqrt(Mathf.Max(0f, 1f - cosT * cosT));

                        if (cosT > 0.92f) // < ~23 deg acute angle
                        {
                            anyAcuteOrClamp = true;
                            neededTrim = Mathf.Max(neededTrim, Mathf.Max(arm.HalfWidth, arms[j].HalfWidth) * 1.9f);
                        }
                        else if (sinT > 0.22f)
                        {
                            float d = (arms[j].HalfWidth + arm.HalfWidth * Mathf.Max(0f, cosT)) / sinT;
                            neededTrim = Mathf.Max(neededTrim, d);
                        }
                    }

                    float maxAllowed = Mathf.Min(arm.SegLen * 0.44f, 16f);
                    if (neededTrim > maxAllowed)
                    {
                        arm.TrimDist = Mathf.Max(0.5f, maxAllowed);
                        arm.TrimClamped = true;
                        anyAcuteOrClamp = true;
                    }
                    else
                    {
                        arm.TrimDist = neededTrim;
                    }

                    Vector3 mouthCenter = center + arm.DirOut * arm.TrimDist;
                    arm.RightCorner = mouthCenter + arm.RightOut * arm.HalfWidth;
                    arm.LeftCorner = mouthCenter - arm.RightOut * arm.HalfWidth;
                    arms[i] = arm;

                    // Apply trim back to the road ribbon array
                    if (roadIndexLookup.TryGetValue(arm.Road, out int rIdx))
                    {
                        if (arm.IsStart) roadStartTrim[rIdx] = Mathf.Max(roadStartTrim[rIdx], arm.TrimDist);
                        else roadEndTrim[rIdx] = Mathf.Max(roadEndTrim[rIdx], arm.TrimDist);
                    }
                }

                // Collect boundary ring CCW: RightCorner -> LeftCorner for each arm, plus rounded corner filler
                var ring = new List<Vector3>(arms.Count * 3);
                float maxTrim = 0f;
                for (int i = 0; i < arms.Count; i++)
                {
                    maxTrim = Mathf.Max(maxTrim, arms[i].TrimDist);
                    ring.Add(arms[i].RightCorner);
                    ring.Add(arms[i].LeftCorner);

                    // Connect LeftCorner of arm i to RightCorner of next CCW arm with a smooth curved corner fillet
                    JunctionArm next = arms[(i + 1) % arms.Count];
                    float gap = Vector3.Distance(arms[i].LeftCorner, next.RightCorner);
                    if (gap > 0.5f)
                    {
                        Vector3 cornerMid = (arms[i].LeftCorner + next.RightCorner) * 0.5f;
                        Vector3 toMid = cornerMid - center; toMid.y = 0f;
                        if (toMid.sqrMagnitude > 0.01f)
                        {
                            float maxR = Mathf.Max((arms[i].LeftCorner - center).magnitude, (next.RightCorner - center).magnitude);
                            float curR = toMid.magnitude;
                            // Pull arc gently outward for natural rounded curb fillet
                            Vector3 fillet = center + toMid.normalized * Mathf.Lerp(curR, maxR * 0.92f, 0.35f);
                            fillet.y = jY;
                            ring.Add(fillet);

                            if (!arms[i].Road.IsBridge && !next.Road.IsBridge)
                            {
                                AddSimpleCurbEdge(jCurbVerts, jCurbUvs, jCurbTris, arms[i].LeftCorner, fillet, center);
                                AddSimpleCurbEdge(jCurbVerts, jCurbUvs, jCurbTris, fillet, next.RightCorner, center);
                            }
                        }
                    }
                }

                junctionTrimZones.Add((new Vector2(center.x, center.z), maxTrim + 2.6f, key.Layer));

                // Unified CCW fan around center at EXACT jY (zero Z-fighting with trimmed roads!)
                int cIdx = jVerts.Count;
                jVerts.Add(center);
                jUvs.Add(new Vector2(center.x * 0.1f, center.z * 0.1f));
                for (int i = 0; i < ring.Count; i++)
                {
                    jVerts.Add(ring[i]);
                    jUvs.Add(new Vector2(ring[i].x * 0.1f, ring[i].z * 0.1f));
                }
                for (int i = 0; i < ring.Count; i++)
                {
                    int nextIdx = (i + 1) % ring.Count;
                    jTris.Add(cIdx);
                    jTris.Add(cIdx + 1 + nextIdx);
                    jTris.Add(cIdx + 1 + i);
                }

                if (anyAcuteOrClamp || arms.Count >= 5)
                {
                    tile.DebugIssues.Add(new RoadDebugIssue
                    {
                        Position = center + Vector3.up * 0.5f,
                        Reason = arms.Count >= 5 ? $"{arms.Count}-way junction" : "Acute/clamped junction trim",
                        Color = anyAcuteOrClamp ? new Color(1f, 0.22f, 0.18f) : new Color(1f, 0.82f, 0.15f)
                    });
                }
            }

            // 3. Emit trimmed asphalt road ribbons (marked roads vs unmarked roundabout rings)
            var roadVerts = new List<Vector3>();
            var roadUvs = new List<Vector2>();
            var roadTris = new List<int>();

            var unmarkedVerts = new List<Vector3>();
            var unmarkedUvs = new List<Vector2>();
            var unmarkedTris = new List<int>();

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

            var islandVerts = new List<Vector3>();
            var islandUvs = new List<Vector2>();
            var islandTris = new List<int>();

            for (int r = 0; r < roads.Count; r++)
            {
                OsmRoad road = roads[r];
                if (road.Points.Count < 2) continue;

                List<Vector3> pts = BuildTrimmedPolyline(road.Points, roadStartTrim[r], roadEndTrim[r], roadBrOffsets[r], out float[] trimmedBr);
                if (pts.Count < 2) continue;

                float halfW = road.WidthMeters * 0.5f;
                float swHalfW = halfW + FootpathWidth;
                float layerY = RoadBaseOffset;
                float distAccum = 0f;
                float nextPierDist = 18f;

                bool useUnmarked = road.IsRoundabout || (road.IsOneWay && road.Lanes <= 1);
                var rv = useUnmarked ? unmarkedVerts : roadVerts;
                var ru = useUnmarked ? unmarkedUvs : roadUvs;
                var rt = useUnmarked ? unmarkedTris : roadTris;

                int baseRoadIdx = rv.Count;
                int baseSwIdx = swVerts.Count;

                for (int i = 0; i < pts.Count; i++)
                {
                    Vector3 p = pts[i];
                    float brY = trimmedBr != null ? trimmedBr[i] : 0f;

                    // Lock exact start/end Y to connected junction height when trimmed
                    float y = elev.SampleHeight(p.x, p.z, tileSize) + brY;
                    if (road.NodeIds.Count == road.Points.Count)
                    {
                        if (i == 0 && roadStartTrim[r] > 0.01f)
                        {
                            var sk = new NodeLayerKey(road.NodeIds[0], road.Layer);
                            if (layerNodePositions.TryGetValue(sk, out Vector3 jc))
                                y = elev.SampleHeight(jc.x, jc.z, tileSize) + (layerNodeBridgeOffset.TryGetValue(sk, out float sbo) ? sbo : 0f);
                        }
                        else if (i == pts.Count - 1 && roadEndTrim[r] > 0.01f)
                        {
                            var ek = new NodeLayerKey(road.NodeIds[road.NodeIds.Count - 1], road.Layer);
                            if (layerNodePositions.TryGetValue(ek, out Vector3 jc))
                                y = elev.SampleHeight(jc.x, jc.z, tileSize) + (layerNodeBridgeOffset.TryGetValue(ek, out float ebo) ? ebo : 0f);
                        }
                    }

                    Vector3 tangent;
                    if (i == 0) tangent = pts[1] - p;
                    else if (i == pts.Count - 1) tangent = p - pts[i - 1];
                    else
                    {
                        Vector3 d1 = p - pts[i - 1]; d1.y = 0f;
                        Vector3 d2 = pts[i + 1] - p; d2.y = 0f;
                        tangent = (d1.sqrMagnitude > 1e-4f ? d1.normalized : Vector3.forward) +
                                  (d2.sqrMagnitude > 1e-4f ? d2.normalized : Vector3.forward);
                    }
                    tangent.y = 0f;
                    if (tangent.sqrMagnitude < 1e-5f) tangent = Vector3.forward;
                    tangent.Normalize();
                    Vector3 right = new Vector3(tangent.z, 0f, -tangent.x);

                    if (i > 0) distAccum += Vector3.Distance(pts[i - 1], p);
                    float v = distAccum * 0.12f;

                    rv.Add(new Vector3(p.x, y + layerY, p.z) - right * halfW);
                    rv.Add(new Vector3(p.x, y + layerY, p.z) + right * halfW);
                    ru.Add(new Vector2(0f, v));
                    ru.Add(new Vector2(1f, v));

                    if (!road.IsBridge)
                    {
                        swVerts.Add(new Vector3(p.x, y + SidewalkBaseOffset, p.z) - right * swHalfW);
                        swVerts.Add(new Vector3(p.x, y + SidewalkBaseOffset, p.z) + right * swHalfW);
                        swUvs.Add(new Vector2(0f, v));
                        swUvs.Add(new Vector2(1f, v));
                    }

                    if (i > 0)
                    {
                        int ri = baseRoadIdx + (i - 1) * 2;
                        rt.Add(ri); rt.Add(ri + 2); rt.Add(ri + 1);
                        rt.Add(ri + 1); rt.Add(ri + 2); rt.Add(ri + 3);

                        Vector3 prevPt = pts[i - 1];
                        float prevBrY = trimmedBr != null ? trimmedBr[i - 1] : 0f;
                        float prevGroundY = elev.SampleHeight(prevPt.x, prevPt.z, tileSize);
                        float prevY = prevGroundY + prevBrY;
                        Vector3 segDir = p - prevPt; segDir.y = 0f;
                        float segLen = segDir.magnitude;

                        if (!road.IsBridge)
                        {
                            int si = baseSwIdx + (i - 1) * 2;
                            swTris.Add(si); swTris.Add(si + 2); swTris.Add(si + 1);
                            swTris.Add(si + 1); swTris.Add(si + 2); swTris.Add(si + 3);

                            if (segLen > 1.5f)
                            {
                                Vector3 segRight = new Vector3(segDir.normalized.z, 0f, -segDir.normalized.x);
                                Vector3 midPt = (prevPt + p) * 0.5f;
                                Vector3 leftCheck = midPt - segRight * (halfW + 0.45f);
                                Vector3 rightCheck = midPt + segRight * (halfW + 0.45f);

                                // Layer-isolated curb suppression: ground roads keep curbs even beneath overhead bridges!
                                if (!IsPointNearAnySameLayerRoad(leftCheck, roads, road, extraMargin: 0.25f) &&
                                    !IsInsideAnyJunction(leftCheck, junctionTrimZones, road.Layer))
                                    AddAlignedCurb(curbVerts, curbUvs, curbTris, new Vector3(prevPt.x, prevY + 0.02f, prevPt.z), new Vector3(p.x, y + 0.02f, p.z), segRight, -(halfW + 0.04f), -0.24f);
                                if (!IsPointNearAnySameLayerRoad(rightCheck, roads, road, extraMargin: 0.25f) &&
                                    !IsInsideAnyJunction(rightCheck, junctionTrimZones, road.Layer))
                                    AddAlignedCurb(curbVerts, curbUvs, curbTris, new Vector3(prevPt.x, prevY + 0.02f, prevPt.z), new Vector3(p.x, y + 0.02f, p.z), segRight, (halfW + 0.04f), 0.24f);
                            }
                        }
                        else if (segLen > 0.5f)
                        {
                            Vector3 segRight = new Vector3(segDir.normalized.z, 0f, -segDir.normalized.x);
                            Vector3 d0 = new Vector3(prevPt.x, prevY + layerY, prevPt.z);
                            Vector3 d1 = new Vector3(p.x, y + layerY, p.z);

                            AddExtrudedBeamSegment(brDeckVerts, brDeckUvs, brDeckTris, d0 + Vector3.down * 0.48f, d1 + Vector3.down * 0.48f, segRight, halfW + 0.48f, 0.95f);
                            AddExtrudedBeamSegment(brParaVerts, brParaUvs, brParaTris,
                                d0 - segRight * (halfW + 0.22f) + Vector3.up * 0.58f,
                                d1 - segRight * (halfW + 0.22f) + Vector3.up * 0.58f,
                                segRight, 0.21f, 1.15f);
                            AddExtrudedBeamSegment(brParaVerts, brParaUvs, brParaTris,
                                d0 + segRight * (halfW + 0.22f) + Vector3.up * 0.58f,
                                d1 + segRight * (halfW + 0.22f) + Vector3.up * 0.58f,
                                segRight, 0.21f, 1.15f);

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

            // Raised central grass islands inside closed OSM roundabout loops (read from unsplit tile.Roads)
            if (tile.Roads != null)
            {
                for (int r = 0; r < tile.Roads.Count; r++)
                {
                    OsmRoad orig = tile.Roads[r];
                    if (!orig.IsRoundabout || orig.Points.Count < 6) continue;

                    float closeDist = Vector2.Distance(
                        new Vector2(orig.Points[0].x, orig.Points[0].z),
                        new Vector2(orig.Points[orig.Points.Count - 1].x, orig.Points[orig.Points.Count - 1].z));
                    if (closeDist >= 8f) continue;

                    Vector2 centroid = Vector2.zero;
                    for (int i = 0; i < orig.Points.Count; i++)
                        centroid += new Vector2(orig.Points[i].x, orig.Points[i].z);
                    centroid /= orig.Points.Count;

                    float avgR = 0f;
                    for (int i = 0; i < orig.Points.Count; i++)
                        avgR += Vector2.Distance(centroid, new Vector2(orig.Points[i].x, orig.Points[i].z));
                    avgR /= orig.Points.Count;

                    float islandR = avgR - orig.WidthMeters * 0.5f - 0.25f;
                    if (islandR > 2.2f)
                    {
                        float iy = elev.SampleHeight(centroid.x, centroid.y, tileSize) + 0.26f;
                        AddFilledDisc(islandVerts, islandUvs, islandTris, new Vector3(centroid.x, iy, centroid.y), islandR, 18);
                    }
                }
            }

            CreateBatchedMeshObject(parent, "Roads", roadVerts, roadUvs, roadTris, mats.RoadMaterial, addCollider: true);
            CreateBatchedMeshObject(parent, "RoadsUnmarked", unmarkedVerts, unmarkedUvs, unmarkedTris, mats.JunctionAsphaltMaterial, addCollider: true);
            CreateBatchedMeshObject(parent, "RoadJunctions", jVerts, jUvs, jTris, mats.JunctionAsphaltMaterial, addCollider: true);
            CreateBatchedMeshObject(parent, "Sidewalks", swVerts, swUvs, swTris, mats.SidewalkMaterial, addCollider: true);
            if (curbVerts.Count > 0)
                CreateBatchedMeshObject(parent, "RoadCurbs", curbVerts, curbUvs, curbTris, mats.SidewalkMaterial, addCollider: false);
            if (jCurbVerts.Count > 0)
                CreateBatchedMeshObject(parent, "JunctionCurbs", jCurbVerts, jCurbUvs, jCurbTris, mats.SidewalkMaterial, addCollider: false);
            if (islandVerts.Count > 0)
                CreateBatchedMeshObject(parent, "RoundaboutIslands", islandVerts, islandUvs, islandTris, mats.ParkMaterial, addCollider: true);
            if (brDeckVerts.Count > 0)
                CreateBatchedMeshObject(parent, "BridgeDecks", brDeckVerts, brDeckUvs, brDeckTris, mats.BuildingPlinthMaterial, addCollider: false);
            if (brParaVerts.Count > 0)
                CreateBatchedMeshObject(parent, "BridgeParapets", brParaVerts, brParaUvs, brParaTris, mats.BuildingParapetMaterial, addCollider: true);
            if (brPierVerts.Count > 0)
                CreateBatchedMeshObject(parent, "BridgePiers", brPierVerts, brPierUvs, brPierTris, mats.BuildingPlinthMaterial, addCollider: true);
        }

        private static void RegisterArmIfJunction(
            Dictionary<NodeLayerKey, List<JunctionArm>> junctionArms,
            Dictionary<NodeLayerKey, int> layerNodeDegrees,
            OsmRoad road, int nodeIdx, int neighborIdx, bool isStart)
        {
            var key = new NodeLayerKey(road.NodeIds[nodeIdx], road.Layer);
            if (!layerNodeDegrees.TryGetValue(key, out int deg) || deg < 3) return;

            Vector3 dir = road.Points[neighborIdx] - road.Points[nodeIdx];
            dir.y = 0f;
            float segLen = dir.magnitude;
            if (segLen < 0.25f) return;
            dir /= segLen;

            if (!junctionArms.TryGetValue(key, out var list))
            {
                list = new List<JunctionArm>(4);
                junctionArms[key] = list;
            }

            list.Add(new JunctionArm
            {
                Road = road,
                NodeIdx = nodeIdx,
                NeighborIdx = neighborIdx,
                IsStart = isStart,
                DirOut = dir,
                Angle = Mathf.Atan2(dir.z, dir.x),
                HalfWidth = road.WidthMeters * 0.5f,
                SegLen = segLen,
                RightOut = new Vector3(dir.z, 0f, -dir.x)
            });
        }

        private static List<Vector3> BuildTrimmedPolyline(
            List<Vector3> src, float startTrim, float endTrim, float[] srcBr, out float[] dstBr)
        {
            dstBr = null;
            int n = src.Count;
            if (n < 2 || (startTrim <= 0.01f && endTrim <= 0.01f))
            {
                if (srcBr != null) dstBr = srcBr;
                return src;
            }

            var cum = new float[n];
            for (int i = 1; i < n; i++)
            {
                Vector3 d = src[i] - src[i - 1];
                d.y = 0f;
                cum[i] = cum[i - 1] + d.magnitude;
            }
            float total = cum[n - 1];
            float sDist = Mathf.Clamp(startTrim, 0f, total * 0.45f);
            float eDist = Mathf.Clamp(total - endTrim, sDist + 0.5f, total);
            if (eDist <= sDist + 0.4f) return new List<Vector3>();

            var res = new List<Vector3>(n);
            var brRes = srcBr != null ? new List<float>(n) : null;

            SamplePolylineAt(src, srcBr, cum, sDist, out Vector3 pStart, out float bStart);
            res.Add(pStart);
            brRes?.Add(bStart);

            for (int i = 1; i < n - 1; i++)
            {
                if (cum[i] > sDist + 0.1f && cum[i] < eDist - 0.1f)
                {
                    res.Add(src[i]);
                    brRes?.Add(srcBr != null ? srcBr[i] : 0f);
                }
            }

            SamplePolylineAt(src, srcBr, cum, eDist, out Vector3 pEnd, out float bEnd);
            res.Add(pEnd);
            brRes?.Add(bEnd);

            if (brRes != null) dstBr = brRes.ToArray();
            return res;
        }

        private static void SamplePolylineAt(List<Vector3> pts, float[] br, float[] cum, float dist, out Vector3 pos, out float brY)
        {
            for (int i = 0; i < pts.Count - 1; i++)
            {
                if (dist <= cum[i + 1] || i == pts.Count - 2)
                {
                    float span = Mathf.Max(0.001f, cum[i + 1] - cum[i]);
                    float t = Mathf.Clamp01((dist - cum[i]) / span);
                    pos = Vector3.Lerp(pts[i], pts[i + 1], t);
                    brY = br != null ? Mathf.Lerp(br[i], br[i + 1], t) : 0f;
                    return;
                }
            }
            pos = pts[pts.Count - 1];
            brY = br != null ? br[br.Length - 1] : 0f;
        }

        private static void BuildDeadEndBarricades(
            Transform parent,
            MapTileData tile,
            float tileSize,
            Dictionary<NodeLayerKey, int> layerNodeDegrees,
            Dictionary<NodeLayerKey, Vector3> layerNodePositions,
            Dictionary<NodeLayerKey, Vector3> layerNodeDirections,
            Dictionary<NodeLayerKey, float> layerNodeBridgeOffset,
            ElevationService elev,
            MapMaterialLibrary mats)
        {
            float cx = tile.Coord.x * tileSize;
            float cz = tile.Coord.z * tileSize;
            float edgeCutoff = tileSize * 0.5f - 24f;

            GameObject barRoot = null;
            int placed = 0;

            foreach (var kvp in layerNodeDegrees)
            {
                if (kvp.Value != 1) continue;
                if (!layerNodePositions.TryGetValue(kvp.Key, out Vector3 endPos)) continue;
                if (Mathf.Abs(endPos.x - cx) >= edgeCutoff || Mathf.Abs(endPos.z - cz) >= edgeCutoff)
                    continue;

                if (barRoot == null)
                {
                    barRoot = new GameObject("DeadEndBarricades");
                    barRoot.transform.SetParent(parent, false);
                }

                Vector3 dir = layerNodeDirections.TryGetValue(kvp.Key, out Vector3 d) ? d : Vector3.forward;
                float brY = layerNodeBridgeOffset.TryGetValue(kvp.Key, out float bo) ? bo : 0f;
                float y = elev.SampleHeight(endPos.x, endPos.z, tileSize) + brY + RoadBaseOffset;

                GameObject barrierGo = new GameObject($"Barricade_{kvp.Key.NodeId}_L{kvp.Key.Layer}");
                barrierGo.transform.SetParent(barRoot.transform, false);
                barrierGo.transform.position = new Vector3(endPos.x, y, endPos.z);
                barrierGo.transform.rotation = Quaternion.LookRotation(dir, Vector3.up);

                GameObject wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
                wall.name = "ConcreteBarrier";
                wall.transform.SetParent(barrierGo.transform, false);
                wall.transform.localPosition = new Vector3(0f, 0.55f, 0f);
                wall.transform.localScale = new Vector3(6.4f, 1.1f, 0.65f);
                wall.GetComponent<Renderer>().sharedMaterial = mats.BarricadeMaterial;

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

        private static void AnalyzeMultiLayerAndDeadEnds(
            MapTileData tile,
            List<OsmRoad> roads,
            Dictionary<NodeLayerKey, int> layerNodeDegrees,
            Dictionary<NodeLayerKey, Vector3> layerNodePositions,
            Dictionary<NodeLayerKey, float> layerNodeBridgeOffset,
            ElevationService elev,
            float tileSize)
        {
            if (roads == null) return;

            // Detect unmerged dead ends sitting close to another same-layer road
            float cx = tile.Coord.x * tileSize;
            float cz = tile.Coord.z * tileSize;
            float edgeCutoff = tileSize * 0.5f - 24f;

            foreach (var kvp in layerNodeDegrees)
            {
                if (kvp.Value != 1) continue;
                Vector3 endPos = layerNodePositions[kvp.Key];
                if (Mathf.Abs(endPos.x - cx) >= edgeCutoff || Mathf.Abs(endPos.z - cz) >= edgeCutoff)
                    continue;

                Vector2 ep = new Vector2(endPos.x, endPos.z);
                for (int r = 0; r < roads.Count; r++)
                {
                    OsmRoad rd = roads[r];
                    if (rd.Layer != kvp.Key.Layer) continue;
                    if (rd.NodeIds.Count > 0 && (rd.NodeIds[0] == kvp.Key.NodeId || rd.NodeIds[rd.NodeIds.Count - 1] == kvp.Key.NodeId))
                        continue;

                    for (int i = 0; i < rd.Points.Count - 1; i++)
                    {
                        float dSq = DistanceSqToSegmentXZ(ep, new Vector2(rd.Points[i].x, rd.Points[i].z), new Vector2(rd.Points[i + 1].x, rd.Points[i + 1].z));
                        if (dSq < 64f) // within 8m of another same-layer road!
                        {
                            float brY = layerNodeBridgeOffset.TryGetValue(kvp.Key, out float bo) ? bo : 0f;
                            float y = elev.SampleHeight(endPos.x, endPos.z, tileSize) + brY + 0.5f;
                            tile.DebugIssues.Add(new RoadDebugIssue
                            {
                                Position = new Vector3(endPos.x, y, endPos.z),
                                Reason = "Unmerged dead-end near same-layer road",
                                Color = new Color(1f, 0.15f, 0.85f)
                            });
                            break;
                        }
                    }
                }
            }
        }

        private static void BuildDebugMarkers(Transform parent, List<RoadDebugIssue> issues)
        {
            GameObject dbgRoot = new GameObject("RoadDebugMarkers");
            dbgRoot.transform.SetParent(parent, false);

            for (int i = 0; i < issues.Count && i < 64; i++)
            {
                RoadDebugIssue issue = issues[i];
                GameObject col = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                col.name = $"DebugIssue_{i}_{issue.Reason}";
                col.transform.SetParent(dbgRoot.transform, false);
                col.transform.position = issue.Position + Vector3.up * 6f;
                col.transform.localScale = new Vector3(0.8f, 6f, 0.8f);
                Object.Destroy(col.GetComponent<Collider>());
                Material m = UnityCompat.CreateSafeLitMaterial(issue.Color, 0.5f, 0f, instancing: false);
                m.EnableKeyword("_EMISSION");
                if (m.HasProperty("_EmissionColor")) m.SetColor("_EmissionColor", issue.Color * 2.5f);
                col.GetComponent<Renderer>().sharedMaterial = m;
            }
        }

        private static void BuildAreasMesh(
            Transform parent,
            List<OsmPolygonArea> areas,
            List<OsmRoad> roads,
            ElevationService elev,
            float tileSize,
            MapMaterialLibrary mats,
            bool isHeroTile = false)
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
                    targetTris.Add(vOffset + polyTris[t]);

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
                        if (roads == null || !IsPointNearAnyGroundRoad(tp, roads, extraMargin: 3.0f))
                            treePositions.Add(tp);
                    }
                }
            }

            if (waterVerts.Count > 0)
                CreateBatchedMeshObject(parent, "Water", waterVerts, waterUvs, waterTris, mats.WaterMaterial, addCollider: false);
            if (parkVerts.Count > 0)
                CreateBatchedMeshObject(parent, "Parks", parkVerts, parkUvs, parkTris, mats.ParkMaterial, addCollider: false);
            if (treePositions.Count > 0)
                BuildBatchedTrees(parent, treePositions, mats, "Park", isHeroTile);
        }

        private static void BuildStreetFurniture(
            Transform parent,
            List<OsmRoad> roads,
            Dictionary<NodeLayerKey, int> layerNodeDegrees,
            Dictionary<NodeLayerKey, Vector3> layerNodePositions,
            List<(Vector2 center, float radius, int layer)> junctionTrimZones,
            ElevationService elev,
            float tileSize,
            MapMaterialLibrary mats,
            bool isHeroTile = false)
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

            for (int r = 0; r < roads.Count; r++)
            {
                OsmRoad road = roads[r];
                if (road.IsBridge || road.Layer != 0 || road.Points.Count < 2 || road.WidthMeters < 6.0f) continue;

                // Pole sits dead-center on the footpath (halfW + 1.15m inside 2.4m footpath!)
                float poleFootpathOffset = road.WidthMeters * 0.5f + 1.15f;
                float treeFootpathOffset = road.WidthMeters * 0.5f + 1.75f;
                float distAccum = 0f;
                float nextLamp = 18f;
                float nextTree = 34f;

                for (int i = 0; i < road.Points.Count - 1; i++)
                {
                    Vector3 a = road.Points[i];
                    Vector3 b = road.Points[i + 1];
                    Vector3 seg = b - a;
                    seg.y = 0f;
                    float segLen = seg.magnitude;
                    if (segLen < 1f) { distAccum += segLen; continue; }

                    Vector3 dir = seg / segLen;
                    Vector3 right = new Vector3(dir.z, 0f, -dir.x);

                    while (nextLamp < distAccum + segLen)
                    {
                        float t = (nextLamp - distAccum) / segLen;
                        Vector3 p = Vector3.Lerp(a, b, t);
                        float y = elev.SampleHeight(p.x, p.z, tileSize);
                        Vector3 poleBase = new Vector3(p.x, y + SidewalkBaseOffset, p.z) + right * poleFootpathOffset;

                        // Strictly clear of every ground-layer road carriageway & junction mouth
                        if (!IsPointNearAnyGroundRoad(poleBase, roads, extraMargin: 0.65f) &&
                            !IsInsideAnyJunction(poleBase, junctionTrimZones, 0))
                        {
                            AddBox(poleVerts, poleUvs, poleTris, poleBase + new Vector3(0f, 3.25f, 0f), new Vector3(0.20f, 6.5f, 0.20f));
                            // Arm faces straight INWARD toward the road carriageway
                            Vector3 armCenter = poleBase + new Vector3(0f, 6.4f, 0f) - right * 1.15f;
                            AddBox(poleVerts, poleUvs, poleTris, armCenter, new Vector3(2.3f, 0.16f, 0.20f));
                            Vector3 lampPos = armCenter - right * 0.85f + new Vector3(0f, -0.14f, 0f);
                            AddBox(lampVerts, lampUvs, lampTris, lampPos, new Vector3(0.75f, 0.18f, 0.36f));

                            if (nightGlowPositions.Count < 42)
                                nightGlowPositions.Add(new Vector3(lampPos.x, y + RoadBaseOffset + 0.03f, lampPos.z));
                            if (road.WidthMeters >= 6.5f && nightLightPositions.Count < 32)
                                nightLightPositions.Add(lampPos + new Vector3(0f, -0.45f, 0f));
                        }
                        nextLamp += 30f;
                    }

                    if (road.WidthMeters >= 7.5f)
                    {
                        while (nextTree < distAccum + segLen)
                        {
                            float t = (nextTree - distAccum) / segLen;
                            Vector3 p = Vector3.Lerp(a, b, t);
                            float y = elev.SampleHeight(p.x, p.z, tileSize);
                            Vector3 treePos = new Vector3(p.x, y + SidewalkBaseOffset, p.z) - right * treeFootpathOffset;
                            if (!IsPointNearAnyGroundRoad(treePos, roads, extraMargin: 1.05f) &&
                                !IsInsideAnyJunction(treePos, junctionTrimZones, 0))
                            {
                                roadsideTrees.Add(treePos);
                            }
                            nextTree += 48f;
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
                BuildBatchedTrees(parent, roadsideTrees, mats, "Roadside", isHeroTile);

            if (isHeroTile)
                BuildHeroStreetProps(parent, roads, junctionTrimZones, elev, tileSize, mats);
        }

        /// <summary>
        /// Single-area realism preview props placed strictly on ground-layer footpaths of tile (0,0):
        /// bus stop shelters, benches, bollards, and grouped under an LODGroup for >= 30 FPS mobile.
        /// </summary>
        private static void BuildHeroStreetProps(
            Transform parent,
            List<OsmRoad> roads,
            List<(Vector2 center, float radius, int layer)> junctionTrimZones,
            ElevationService elev,
            float tileSize,
            MapMaterialLibrary mats)
        {
            var propsRoot = new GameObject("HeroStreetProps_Tile00");
            propsRoot.transform.SetParent(parent, false);
            var renderers = new List<Renderer>();
            int busStops = 0;
            int benches = 0;
            int bollards = 0;

            for (int r = 0; r < roads.Count && busStops < 4; r++)
            {
                OsmRoad rd = roads[r];
                if (rd.IsBridge || rd.Layer != 0 || rd.Points.Count < 2 || rd.WidthMeters < 7.0f) continue;

                float footCenter = rd.WidthMeters * 0.5f + 1.45f;
                Vector3 a = rd.Points[0];
                Vector3 b = rd.Points[1];
                Vector3 seg = b - a; seg.y = 0f;
                float len = seg.magnitude;
                if (len < 36f) continue;

                Vector3 dir = seg / len;
                Vector3 right = new Vector3(dir.z, 0f, -dir.x);
                Vector3 mid = Vector3.Lerp(a, b, 0.5f);
                float y = elev.SampleHeight(mid.x, mid.z, tileSize) + SidewalkBaseOffset;

                Vector3 stopPos = new Vector3(mid.x, y, mid.z) + right * footCenter;
                if (!IsPointNearAnyGroundRoad(stopPos, roads, extraMargin: 0.75f) &&
                    !IsInsideAnyJunction(stopPos, junctionTrimZones, 0))
                {
                    GameObject shelter = new GameObject($"BusStopShelter_{busStops}");
                    shelter.transform.SetParent(propsRoot.transform, false);
                    shelter.transform.position = stopPos;
                    shelter.transform.rotation = Quaternion.LookRotation(-right, Vector3.up); // faces road

                    AddPropBox(shelter.transform, "Roof", new Vector3(0f, 2.55f, 0f), new Vector3(4.2f, 0.14f, 1.5f), mats.BusStopCanopyMaterial, renderers);
                    AddPropBox(shelter.transform, "BackPanel", new Vector3(0f, 1.32f, -0.66f), new Vector3(3.9f, 2.2f, 0.08f), mats.ShopGlassMaterial, renderers);
                    AddPropBox(shelter.transform, "PostL", new Vector3(-1.9f, 1.25f, -0.62f), new Vector3(0.12f, 2.5f, 0.12f), mats.PropMetalMaterial, renderers);
                    AddPropBox(shelter.transform, "PostR", new Vector3( 1.9f, 1.25f, -0.62f), new Vector3(0.12f, 2.5f, 0.12f), mats.PropMetalMaterial, renderers);
                    AddPropBox(shelter.transform, "BenchSeat", new Vector3(0f, 0.52f, -0.25f), new Vector3(2.8f, 0.10f, 0.45f), mats.PropWoodMaterial, renderers);
                    busStops++;
                }

                // Sidewalk bench + bollards on opposite side
                if (benches < 8)
                {
                    Vector3 benchPos = new Vector3(mid.x, y, mid.z) - right * footCenter;
                    if (!IsPointNearAnyGroundRoad(benchPos, roads, extraMargin: 0.75f) &&
                        !IsInsideAnyJunction(benchPos, junctionTrimZones, 0))
                    {
                        GameObject bench = new GameObject($"Bench_{benches}");
                        bench.transform.SetParent(propsRoot.transform, false);
                        bench.transform.position = benchPos;
                        bench.transform.rotation = Quaternion.LookRotation(right, Vector3.up);
                        AddPropBox(bench.transform, "Seat", new Vector3(0f, 0.48f, 0f), new Vector3(1.8f, 0.09f, 0.48f), mats.PropWoodMaterial, renderers);
                        AddPropBox(bench.transform, "LegL", new Vector3(-0.72f, 0.24f, 0f), new Vector3(0.10f, 0.48f, 0.42f), mats.PropMetalMaterial, renderers);
                        AddPropBox(bench.transform, "LegR", new Vector3( 0.72f, 0.24f, 0f), new Vector3(0.10f, 0.48f, 0.42f), mats.PropMetalMaterial, renderers);
                        benches++;
                    }
                }

                for (int bi = -1; bi <= 1 && bollards < 18; bi += 2)
                {
                    Vector3 bollPos = new Vector3(mid.x, y, mid.z) + dir * (bi * 6f) + right * (rd.WidthMeters * 0.5f + 0.55f);
                    if (!IsPointNearAnyGroundRoad(bollPos, roads, extraMargin: 0.35f) &&
                        !IsInsideAnyJunction(bollPos, junctionTrimZones, 0))
                    {
                        GameObject bol = new GameObject($"Bollard_{bollards}");
                        bol.transform.SetParent(propsRoot.transform, false);
                        bol.transform.position = bollPos;
                        AddPropBox(bol.transform, "Post", new Vector3(0f, 0.42f, 0f), new Vector3(0.14f, 0.84f, 0.14f), mats.PropMetalMaterial, renderers);
                        bollards++;
                    }
                }
            }

            if (renderers.Count > 0)
            {
                LODGroup lod = propsRoot.AddComponent<LODGroup>();
                lod.SetLODs(new[] { new LOD(0.06f, renderers.ToArray()) });
                lod.RecalculateBounds();
            }
        }

        private static void AddPropBox(Transform parent, string name, Vector3 pos, Vector3 scale, Material mat, List<Renderer> renderers)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = scale;
            Object.Destroy(go.GetComponent<Collider>());
            Renderer r = go.GetComponent<Renderer>();
            r.sharedMaterial = mat;
            renderers.Add(r);
        }

        /// <summary>
        /// Finds a valid ground-layer footpath corner near a junction for placing a traffic signal
        /// so signal poles NEVER stand on road asphalt or interfere with bridges.
        /// </summary>
        public static bool TryFindFootpathCorner(Vector3 junctionPos, List<OsmRoad> roads, out Vector3 cornerPos)
        {
            if (roads == null || roads.Count == 0)
            {
                cornerPos = junctionPos;
                return false;
            }

            Vector2 j2 = new Vector2(junctionPos.x, junctionPos.z);
            float maxHalfW = 4.5f;
            for (int r = 0; r < roads.Count; r++)
            {
                OsmRoad rd = roads[r];
                if (rd.Layer != 0 || rd.IsBridge) continue;
                for (int i = 0; i < rd.Points.Count - 1; i++)
                {
                    float dSq = DistanceSqToSegmentXZ(j2, new Vector2(rd.Points[i].x, rd.Points[i].z), new Vector2(rd.Points[i + 1].x, rd.Points[i + 1].z));
                    if (dSq < 16f) maxHalfW = Mathf.Max(maxHalfW, rd.WidthMeters * 0.5f);
                }
            }

            float dist = maxHalfW + 1.25f;
            float[] radii = { dist, dist + 2.0f, dist + 4.0f };
            for (int ri = 0; ri < radii.Length; ri++)
            {
                float d = radii[ri];
                for (int a = 0; a < 8; a++)
                {
                    float ang = (a * 45f + 45f) * Mathf.Deg2Rad;
                    Vector3 cand = new Vector3(junctionPos.x + Mathf.Cos(ang) * d, junctionPos.y + SidewalkBaseOffset, junctionPos.z + Mathf.Sin(ang) * d);
                    if (!IsPointNearAnyGroundRoad(cand, roads, extraMargin: 0.75f))
                    {
                        cornerPos = cand;
                        return true;
                    }
                }
            }

            cornerPos = junctionPos;
            return false;
        }

        private static bool IsInsideAnyJunction(Vector3 pt, List<(Vector2 center, float radius, int layer)> zones, int layer)
        {
            Vector2 p = new Vector2(pt.x, pt.z);
            for (int i = 0; i < zones.Count; i++)
            {
                if (zones[i].layer != layer) continue;
                float r = zones[i].radius;
                if ((p - zones[i].center).sqrMagnitude < r * r) return true;
            }
            return false;
        }

        public static bool IsPointNearAnyRoad(Vector3 pt, List<OsmRoad> roads, float extraMargin)
        {
            return IsPointNearAnyGroundRoad(pt, roads, extraMargin);
        }

        public static bool IsPointNearAnyGroundRoad(Vector3 pt, List<OsmRoad> roads, float extraMargin)
        {
            if (roads == null) return false;
            Vector2 p = new Vector2(pt.x, pt.z);
            for (int r = 0; r < roads.Count; r++)
            {
                OsmRoad road = roads[r];
                if (road.Layer != 0 || road.IsBridge) continue;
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

        private static bool IsPointNearAnySameLayerRoad(Vector3 pt, List<OsmRoad> roads, OsmRoad ignoreRoad, float extraMargin)
        {
            Vector2 p = new Vector2(pt.x, pt.z);
            int targetLayer = ignoreRoad.Layer;
            for (int r = 0; r < roads.Count; r++)
            {
                OsmRoad road = roads[r];
                if (road == ignoreRoad || road.Layer != targetLayer) continue;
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
            return (p - (a + ab * t)).sqrMagnitude;
        }

        private static void BuildBatchedTrees(Transform parent, List<Vector3> positions, MapMaterialLibrary mats, string prefix = "Park", bool organicHero = false)
        {
            var trunkVerts = new List<Vector3>();
            var trunkUvs = new List<Vector2>();
            var trunkTris = new List<int>();

            var crownVerts = new List<Vector3>();
            var crownUvs = new List<Vector2>();
            var crownTris = new List<int>();

            var lightVerts = new List<Vector3>();
            var lightUvs = new List<Vector2>();
            var lightTris = new List<int>();

            for (int i = 0; i < positions.Count; i++)
            {
                Vector3 p = positions[i];
                if (!organicHero)
                {
                    AddBox(trunkVerts, trunkUvs, trunkTris, p + new Vector3(0f, 1.55f, 0f), new Vector3(0.46f, 3.1f, 0.46f));
                    AddBox(crownVerts, crownUvs, crownTris, p + new Vector3(0f, 3.85f, 0f), new Vector3(3.4f, 2.2f, 3.4f));
                    AddBox(crownVerts, crownUvs, crownTris, p + new Vector3(0f, 5.35f, 0f), new Vector3(2.2f, 1.6f, 2.2f));
                }
                else
                {
                    // Multi-tier organic canopy clusters (tapered trunk + 5 offset sunlit/shaded clusters)
                    float scale = 0.88f + ((i * 37) % 10) * 0.032f;
                    AddBox(trunkVerts, trunkUvs, trunkTris, p + new Vector3(0f, 1.7f * scale, 0f), new Vector3(0.44f, 3.4f * scale, 0.44f));
                    AddBox(trunkVerts, trunkUvs, trunkTris, p + new Vector3(0.28f, 2.9f * scale, 0.16f), new Vector3(0.22f, 1.2f * scale, 0.22f));
                    AddOctaSphere(crownVerts, crownUvs, crownTris, p + new Vector3(0f, 4.1f * scale, 0f), 2.15f * scale, 1.55f * scale);
                    AddOctaSphere(crownVerts, crownUvs, crownTris, p + new Vector3(1.1f * scale, 3.8f * scale, 0.6f * scale), 1.45f * scale, 1.20f * scale);
                    AddOctaSphere(crownVerts, crownUvs, crownTris, p + new Vector3(-1.0f * scale, 3.9f * scale, -0.5f * scale), 1.50f * scale, 1.22f * scale);
                    AddOctaSphere(lightVerts, lightUvs, lightTris, p + new Vector3(0.35f * scale, 5.15f * scale, 0.25f * scale), 1.65f * scale, 1.25f * scale);
                    AddOctaSphere(lightVerts, lightUvs, lightTris, p + new Vector3(-0.6f * scale, 4.85f * scale, 0.75f * scale), 1.25f * scale, 0.95f * scale);
                }
            }

            CreateBatchedMeshObject(parent, $"{prefix}TreeTrunks", trunkVerts, trunkUvs, trunkTris, mats.TreeTrunkMaterial, addCollider: true);
            CreateBatchedMeshObject(parent, $"{prefix}TreeFoliage", crownVerts, crownUvs, crownTris, mats.TreeFoliageMaterial, addCollider: false);
            if (lightVerts.Count > 0)
                CreateBatchedMeshObject(parent, $"{prefix}TreeFoliageLit", lightVerts, lightUvs, lightTris, mats.TreeFoliageLightMaterial, addCollider: false);
        }

        private static void AddOctaSphere(List<Vector3> verts, List<Vector2> uvs, List<int> tris, Vector3 center, float radiusXZ, float radiusY)
        {
            const int rings = 2;
            const int segs = 8;
            Vector3 top = center + new Vector3(0f, radiusY, 0f);
            Vector3 bot = center + new Vector3(0f, -radiusY * 0.78f, 0f);
            int baseIdx = verts.Count;

            verts.Add(top); uvs.Add(new Vector2(0.5f, 1f));
            for (int r = 1; r <= rings; r++)
            {
                float phi = (r / (float)(rings + 1)) * Mathf.PI;
                float y = Mathf.Cos(phi) * radiusY;
                float rad = Mathf.Sin(phi) * radiusXZ;
                for (int s = 0; s < segs; s++)
                {
                    float a = (s / (float)segs) * Mathf.PI * 2f;
                    verts.Add(center + new Vector3(Mathf.Cos(a) * rad, y, Mathf.Sin(a) * rad));
                    uvs.Add(new Vector2(s / (float)segs, 1f - r / (float)(rings + 1)));
                }
            }
            int botIdx = verts.Count;
            verts.Add(bot); uvs.Add(new Vector2(0.5f, 0f));

            // Top cap
            for (int s = 0; s < segs; s++)
            {
                int n = (s + 1) % segs;
                tris.Add(baseIdx);
                tris.Add(baseIdx + 1 + n);
                tris.Add(baseIdx + 1 + s);
            }
            // Middle band
            for (int s = 0; s < segs; s++)
            {
                int n = (s + 1) % segs;
                int a0 = baseIdx + 1 + s;
                int a1 = baseIdx + 1 + n;
                int b0 = baseIdx + 1 + segs + s;
                int b1 = baseIdx + 1 + segs + n;
                tris.Add(a0); tris.Add(a1); tris.Add(b0);
                tris.Add(a1); tris.Add(b1); tris.Add(b0);
            }
            // Bottom cap
            int lastRing = baseIdx + 1 + segs;
            for (int s = 0; s < segs; s++)
            {
                int n = (s + 1) % segs;
                tris.Add(botIdx);
                tris.Add(lastRing + s);
                tris.Add(lastRing + n);
            }
        }

        private static void BuildBuildingsBatched(
            Transform parent,
            List<OsmBuilding> buildings,
            List<OsmRoad> roads,
            ElevationService elev,
            float tileSize,
            MapMaterialLibrary mats,
            bool isHeroTile = false)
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

            var awningAVerts = new List<Vector3>();
            var awningAUvs = new List<Vector2>();
            var awningATris = new List<int>();

            var awningBVerts = new List<Vector3>();
            var awningBUvs = new List<Vector2>();
            var awningBTris = new List<int>();

            for (int b = 0; b < buildings.Count; b++)
            {
                OsmBuilding bld = buildings[b];
                if (bld.FootprintXZ.Count < 3) continue;

                EnsureCounterClockwise(bld.FootprintXZ);
                int variant = Mathf.Clamp(bld.ColorVariant, 0, variantCount - 1);

                Vector2 centroid = Vector2.zero;
                for (int i = 0; i < bld.FootprintXZ.Count; i++) centroid += bld.FootprintXZ[i];
                centroid /= bld.FootprintXZ.Count;
                if (roads != null && IsPointNearAnyGroundRoad(new Vector3(centroid.x, 0f, centroid.y), roads, extraMargin: 1.5f))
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

                    AddOutwardWallQuad(plinthVerts, plinthUvs, plinthTris, a, c, groundY, plinthTop, uScale, 1f);
                    AddOutwardWallQuad(wv, wu, wt, a, c, plinthTop, topY, uScale, vScale);
                    AddOutwardWallQuad(parapetVerts, parapetUvs, parapetTris, a, c, topY, parapetTop, uScale, 0.3f);

                    // Hero area (0,0) shopfront fabric awnings on lower street-facing edges
                    if (isHeroTile && edgeLen >= 6f && b % 2 == 0)
                    {
                        Vector2 ed = (c - a).normalized;
                        Vector2 outN = new Vector2(ed.y, -ed.x); // outward normal for CCW footprint
                        Vector3 a3 = new Vector3(a.x, plinthTop + 0.35f, a.y);
                        Vector3 c3 = new Vector3(c.x, plinthTop + 0.35f, c.y);
                        Vector3 out3 = new Vector3(outN.x, 0f, outN.y);
                        var av = (b % 4 == 0) ? awningAVerts : awningBVerts;
                        var au = (b % 4 == 0) ? awningAUvs : awningBUvs;
                        var at = (b % 4 == 0) ? awningATris : awningBTris;
                        Vector3 aOut = a3 + out3 * 1.15f + Vector3.down * 0.32f;
                        Vector3 cOut = c3 + out3 * 1.15f + Vector3.down * 0.32f;
                        AddQuad(av, au, at, c3, a3, aOut, cOut); // Top surface
                        AddQuad(av, au, at, a3, c3, cOut, aOut); // Underside visible from Cabin View
                    }
                }

                List<int> rTris = TriangulatePolygon(bld.FootprintXZ);
                int rOffset = roofVerts.Count;
                for (int i = 0; i < n; i++)
                {
                    Vector2 p = bld.FootprintXZ[i];
                    roofVerts.Add(new Vector3(p.x, topY, p.y));
                    roofUvs.Add(p * 0.1f);
                }
                for (int t = 0; t < rTris.Count; t++)
                    roofTris.Add(rOffset + rTris[t]);

                if (bld.HeightMeters >= 11f)
                {
                    float phH = 2.4f;
                    AddBox(parapetVerts, parapetUvs, parapetTris,
                        new Vector3(centroid.x, topY + phH * 0.5f, centroid.y),
                        new Vector3(3.4f, phH, 2.8f));
                    if (isHeroTile)
                    {
                        // Rooftop water tank + AC unit typical of Indian city buildings
                        AddBox(plinthVerts, plinthUvs, plinthTris,
                            new Vector3(centroid.x + 2.4f, topY + 0.9f, centroid.y - 1.8f),
                            new Vector3(1.5f, 1.8f, 1.5f));
                        AddBox(parapetVerts, parapetUvs, parapetTris,
                            new Vector3(centroid.x - 2.6f, topY + 0.65f, centroid.y + 1.9f),
                            new Vector3(1.8f, 1.3f, 1.2f));
                    }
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

            if (awningAVerts.Count > 0)
            {
                GameObject awnA = CreateBatchedMeshObject(buildingsRoot.transform, "ShopAwningsA", awningAVerts, awningAUvs, awningATris, mats.ShopAwningMaterialA, addCollider: false);
                if (awnA != null) renderers.Add(awnA.GetComponent<Renderer>());
            }

            if (awningBVerts.Count > 0)
            {
                GameObject awnB = CreateBatchedMeshObject(buildingsRoot.transform, "ShopAwningsB", awningBVerts, awningBUvs, awningBTris, mats.ShopAwningMaterialB, addCollider: false);
                if (awnB != null) renderers.Add(awnB.GetComponent<Renderer>());
            }

            if (renderers.Count > 0)
            {
                LODGroup lod = buildingsRoot.AddComponent<LODGroup>();
                lod.SetLODs(new[] { new LOD(0.03f, renderers.ToArray()) });
                lod.RecalculateBounds();
            }
        }

        /// <summary>
        /// Synthesizes a test MapTileData containing a roundabout, a 5-way junction, and a
        /// 2-layer bridge flyover crossing a ground road for automated inspection.
        /// </summary>
        public static MapTileData CreateRoadTestTile()
        {
            var tile = new MapTileData { Coord = new TileCoord(0, 0), IsFallbackSynthetic = true };

            // 1. 5-way junction centered at (-90, 0)
            long j5 = 9001;
            Vector3 c5 = new Vector3(-90f, 0f, 0f);
            for (int a = 0; a < 5; a++)
            {
                float ang = a * (Mathf.PI * 2f / 5f);
                Vector3 end = c5 + new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang)) * 65f;
                tile.Roads.Add(new OsmRoad
                {
                    WayId = 500 + a, HighwayType = "secondary", WidthMeters = a == 0 ? 11f : 8f, Lanes = 2, Layer = 0,
                    Points = new List<Vector3> { c5, end },
                    NodeIds = new List<long> { j5, 9100 + a }
                });
            }

            // 2. Roundabout centered at (90, 0) with 4 approach roads
            Vector3 cr = new Vector3(90f, 0f, 0f);
            const int ringSegs = 12;
            const float ringR = 22f;
            var rPts = new List<Vector3>();
            var rIds = new List<long>();
            for (int i = 0; i <= ringSegs; i++)
            {
                float ang = (i % ringSegs) * (Mathf.PI * 2f / ringSegs);
                rPts.Add(cr + new Vector3(Mathf.Cos(ang) * ringR, 0f, Mathf.Sin(ang) * ringR));
                rIds.Add(8000 + (i % ringSegs));
            }
            tile.Roads.Add(new OsmRoad
            {
                WayId = 600, HighwayType = "primary", WidthMeters = 9f, Lanes = 2, IsOneWay = true, IsRoundabout = true, Layer = 0,
                Points = rPts, NodeIds = rIds
            });
            for (int k = 0; k < 4; k++)
            {
                int idx = k * 3;
                float ang = idx * (Mathf.PI * 2f / ringSegs);
                Vector3 outPt = cr + new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang)) * 75f;
                tile.Roads.Add(new OsmRoad
                {
                    WayId = 610 + k, HighwayType = "primary", WidthMeters = 10f, Lanes = 2, Layer = 0,
                    Points = new List<Vector3> { rPts[idx], outPt },
                    NodeIds = new List<long> { rIds[idx], 8100 + k }
                });
            }

            // 3. 2-layer bridge flyover (Layer = 1) crossing cleanly over ground road (Layer = 0) at (0, 120)
            tile.Roads.Add(new OsmRoad
            {
                WayId = 700, HighwayType = "secondary", WidthMeters = 10f, Lanes = 2, Layer = 0,
                Points = new List<Vector3> { new Vector3(-80f, 0f, 120f), new Vector3(0f, 0f, 120f), new Vector3(80f, 0f, 120f) },
                NodeIds = new List<long> { 7001, 7002, 7003 }
            });
            tile.Roads.Add(new OsmRoad
            {
                WayId = 701, HighwayType = "trunk", WidthMeters = 12f, Lanes = 4, IsBridge = true, Layer = 1,
                Points = new List<Vector3> { new Vector3(0f, 0f, 40f), new Vector3(0f, 0f, 120f), new Vector3(0f, 0f, 200f) },
                NodeIds = new List<long> { 7101, 7002, 7103 } // Intentionally reuses 7002 to prove Layer=0 and Layer=1 stay isolated!
            });

            return tile;
        }

        private static void AddSimpleCurbEdge(List<Vector3> verts, List<Vector2> uvs, List<int> tris, Vector3 a, Vector3 b, Vector3 center)
        {
            Vector3 mid = (a + b) * 0.5f;
            Vector3 outward = mid - center; outward.y = 0f;
            if (outward.sqrMagnitude < 0.01f) return;
            outward.Normalize();
            Vector3 d = b - a; d.y = 0f;
            if (d.magnitude < 0.25f) return;
            AddQuad(verts, uvs, tris, a, b, b + Vector3.up * 0.14f, a + Vector3.up * 0.14f);
            AddQuad(verts, uvs, tris, a + Vector3.up * 0.14f, b + Vector3.up * 0.14f, b + outward * 0.24f + Vector3.up * 0.14f, a + outward * 0.24f + Vector3.up * 0.14f);
        }

        private static void AddFilledDisc(List<Vector3> verts, List<Vector2> uvs, List<int> tris, Vector3 center, float radius, int segs)
        {
            int cIdx = verts.Count;
            verts.Add(center);
            uvs.Add(new Vector2(0.5f, 0.5f));
            for (int i = 0; i <= segs; i++)
            {
                float a = (i / (float)segs) * Mathf.PI * 2f;
                verts.Add(new Vector3(center.x + Mathf.Cos(a) * radius, center.y, center.z + Mathf.Sin(a) * radius));
                uvs.Add(new Vector2(0.5f + Mathf.Cos(a) * 0.5f, 0.5f + Mathf.Sin(a) * 0.5f));
            }
            for (int i = 0; i < segs; i++)
            {
                tris.Add(cIdx);
                tris.Add(cIdx + i + 2);
                tris.Add(cIdx + i + 1);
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

            tris.Add(vi); tris.Add(vi + 2); tris.Add(vi + 1);
            tris.Add(vi); tris.Add(vi + 3); tris.Add(vi + 2);
        }

        private static GameObject CreateBatchedMeshObject(
            Transform parent, string name, List<Vector3> verts, List<Vector2> uvs, List<int> tris, Material mat, bool addCollider)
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
            if (addCollider) go.AddComponent<MeshCollider>().sharedMesh = mesh;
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

            AddQuad(verts, uvs, tris, l0t, r0t, r1t, l1t);
            AddQuad(verts, uvs, tris, r0b, l0b, l1b, r1b);
            AddQuad(verts, uvs, tris, l0b, l0t, l1t, l1b);
            AddQuad(verts, uvs, tris, r0t, r0b, r1b, r1t);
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
                3, 7, 6, 2,
                4, 0, 1, 5
            };

            for (int f = 0; f < 6; f++)
            {
                int vi = verts.Count;
                for (int c = 0; c < 4; c++) verts.Add(corners[faceIdx[f * 4 + c]]);
                uvs.Add(new Vector2(0, 0)); uvs.Add(new Vector2(0, 1)); uvs.Add(new Vector2(1, 1)); uvs.Add(new Vector2(1, 0));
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
            if (Mathf.Epsilon > (((B.x - A.x) * (C.y - A.y)) - ((B.y - A.y) * (C.x - A.x)))) return false;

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

            return ((ax * bpy - ay * bpx) >= 0f) && ((cx * apy - cy * apx) >= 0f) && ((bx * cpy - by * cpx) >= 0f);
        }
    }
}
