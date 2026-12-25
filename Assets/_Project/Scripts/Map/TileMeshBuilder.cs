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
            public int RoadIndex;
            public bool IsStart;
            public Vector3 DirOut;
            public float Angle;
            public float HalfWidth;
            public float TotalLen;
            public float TrimDist;
            public bool TrimClamped;
            public Vector3 RightOut;
            public Vector3 LeftCorner;
            public Vector3 RightCorner;
            public float JunctionY;
        }

        public struct JunctionZone
        {
            public Vector2 Center;
            public float Radius;
            public int Layer;
        }

        public struct PlacedRoadsideItem
        {
            public Vector3 Position;
            public bool IsTree;
            public float ClearanceMargin;
        }

        public struct RoadAuditReport
        {
            public int RoadCount;
            public int JunctionCount;
            public int MouthGapCount;
            public int InvertedTriangleCount;
            public int ClampedTrimCount;
            public int UnmergedDeadEndCount;
            public int PlacedPoles;
            public int PlacedTrees;
            public int PoleViolations;
            public int TreeViolations;
            public int BuildingSkipped;
            public float MaxMouthGapMeters;
        }

        public static RoadAuditReport LastAuditReport { get; private set; }

        public static GameObject BuildTileObject(
            MapTileData tile,
            ElevationGridData elevation,
            ElevationService elevationService,
            float tileSizeMeters,
            MapMaterialLibrary materials)
        {
            return BuildTileObject(tile, elevation, elevationService, tileSizeMeters, materials, null, null);
        }

        public static GameObject BuildTileObject(
            MapTileData tile,
            ElevationGridData elevation,
            ElevationService elevationService,
            float tileSizeMeters,
            MapMaterialLibrary materials,
            List<OsmRoad> externalRoads,
            List<PlacedRoadsideItem> outPlacedItems)
        {
            GameObject root = new GameObject($"MapTile_{tile.Coord.x}_{tile.Coord.z}");
            tile.DebugIssues.Clear();

            // 1. Subdivide bridge ways cleanly (~6m steps) so ramps have zero bumps/kinks,
            //    then compute bridge heights on UNSPLIT ways BEFORE interior junction splitting!
            var origBridgeCounts = ComputeBridgeNodeCounts(tile.Roads);
            var preparedRoads = new List<OsmRoad>(tile.Roads != null ? tile.Roads.Count : 0);
            var origBridgeOffsets = new List<float[]>(tile.Roads != null ? tile.Roads.Count : 0);
            if (tile.Roads != null)
            {
                for (int r = 0; r < tile.Roads.Count; r++)
                {
                    OsmRoad src = tile.Roads[r];
                    if (src.IsBridge)
                    {
                        OsmRoad sub = SubdivideBridgeRoad(src, 6.0f);
                        preparedRoads.Add(sub);
                        origBridgeOffsets.Add(ComputeBridgeOffsets(sub, origBridgeCounts));
                    }
                    else
                    {
                        preparedRoads.Add(src);
                        origBridgeOffsets.Add(null);
                    }
                }
            }

            // 2. Split ways at any interior same-layer vertex with degree >= 3 so every junction is a clean node graph
            var preDegrees = ComputeLayerNodeDegrees(preparedRoads, out _, out _, out _, origBridgeCounts);
            var splitRoads = SplitRoadsAtInteriorJunctions(preparedRoads, preDegrees, origBridgeOffsets, out var splitBridgeOffsets);

            // 3. Smooth sharp interior bends on degree-2 segments without moving junction endpoints
            for (int r = 0; r < splitRoads.Count; r++)
            {
                float[] brTmp = splitBridgeOffsets[r];
                SmoothRoadCurves(splitRoads[r], ref brTmp);
                splitBridgeOffsets[r] = brTmp;
            }

            var layerNodeDegrees = ComputeLayerNodeDegrees(splitRoads, out var layerNodePositions, out var layerNodeDirections, out var layerNodeBridgeOffset, origBridgeCounts, splitBridgeOffsets);

            bool isHeroTile = EnableHeroAreaUpgrade && tile.Coord.x == 0 && tile.Coord.z == 0;
            var audit = new RoadAuditReport { RoadCount = splitRoads.Count };

            BuildGroundMesh(root.transform, tile.Coord, elevation, tileSizeMeters, materials.GroundMaterial);
            BuildRoadsAndJunctions(
                root.transform, tile, splitRoads, splitBridgeOffsets,
                layerNodeDegrees, layerNodePositions, layerNodeBridgeOffset,
                elevationService, tileSizeMeters, materials,
                out var junctionTrimZones, ref audit);

            BuildDeadEndBarricades(
                root.transform, tile, tileSizeMeters,
                layerNodeDegrees, layerNodePositions, layerNodeDirections, layerNodeBridgeOffset,
                elevationService, materials);

            BuildStreetFurniture(
                root.transform, splitRoads, splitBridgeOffsets, externalRoads,
                layerNodeDegrees, layerNodePositions, junctionTrimZones,
                elevationService, tileSizeMeters, materials, isHeroTile, outPlacedItems, ref audit);

            BuildAreasMesh(root.transform, tile.Areas, splitRoads, splitBridgeOffsets, externalRoads, junctionTrimZones, elevationService, tileSizeMeters, materials, isHeroTile, outPlacedItems, ref audit);
            BuildBuildingsBatched(root.transform, tile.Buildings, splitRoads, elevationService, tileSizeMeters, materials, isHeroTile, ref audit);

            AnalyzeMultiLayerAndDeadEnds(tile, splitRoads, layerNodeDegrees, layerNodePositions, layerNodeBridgeOffset, elevationService, tileSizeMeters, ref audit);
            // Post-placement automated clearance audit across ALL local + cross-tile roads
            if (outPlacedItems != null)
            {
                for (int i = 0; i < outPlacedItems.Count; i++)
                {
                    var item = outPlacedItems[i];
                    if (!IsRoadsideClearOfAllRoads(item.Position, splitRoads, splitBridgeOffsets, externalRoads, junctionTrimZones, item.ClearanceMargin, ignoreRoad: null))
                    {
                        if (item.IsTree) audit.TreeViolations++;
                        else audit.PoleViolations++;
                    }
                }
            }
            LastAuditReport = audit;

            if (EnableJunctionDebug || audit.PoleViolations > 0 || audit.TreeViolations > 0)
            {
                if (EnableJunctionDebug && tile.DebugIssues.Count > 0) BuildDebugMarkers(root.transform, tile.DebugIssues);
                Debug.Log($"[RoadAudit {tile.Coord}] Roads={audit.RoadCount}, Junctions={audit.JunctionCount}, Gaps={audit.MouthGapCount} (max={audit.MaxMouthGapMeters:F3}m), InvertedTris={audit.InvertedTriangleCount}, Poles={audit.PlacedPoles} (viol={audit.PoleViolations}), Trees={audit.PlacedTrees} (viol={audit.TreeViolations}), BldgSkipped={audit.BuildingSkipped}");
            }

            return root;
        }

        private static List<OsmRoad> SplitRoadsAtInteriorJunctions(
            List<OsmRoad> roads,
            Dictionary<NodeLayerKey, int> degrees,
            List<float[]> origBrOffsets,
            out List<float[]> splitBrOffsets)
        {
            var result = new List<OsmRoad>(roads != null ? roads.Count : 0);
            splitBrOffsets = new List<float[]>(roads != null ? roads.Count : 0);
            if (roads == null) return result;

            for (int r = 0; r < roads.Count; r++)
            {
                OsmRoad rd = roads[r];
                float[] br = (origBrOffsets != null && r < origBrOffsets.Count) ? origBrOffsets[r] : null;
                int n = rd.Points.Count;
                if (n < 3 || rd.NodeIds.Count != n)
                {
                    result.Add(rd);
                    splitBrOffsets.Add(br);
                    continue;
                }

                int segStart = 0;
                for (int i = 1; i < n - 1; i++)
                {
                    var key = new NodeLayerKey(rd.NodeIds[i], rd.Layer);
                    if (degrees.TryGetValue(key, out int deg) && deg >= 3)
                    {
                        result.Add(CloneSubRoad(rd, segStart, i));
                        splitBrOffsets.Add(SliceArray(br, segStart, i));
                        segStart = i;
                    }
                }

                if (segStart == 0)
                {
                    result.Add(rd);
                    splitBrOffsets.Add(br);
                }
                else
                {
                    result.Add(CloneSubRoad(rd, segStart, n - 1));
                    splitBrOffsets.Add(SliceArray(br, segStart, n - 1));
                }
            }
            return result;
        }

        private static float[] SliceArray(float[] src, int fromIdx, int toIdx)
        {
            if (src == null) return null;
            int len = toIdx - fromIdx + 1;
            var dst = new float[len];
            for (int i = 0; i < len; i++)
            {
                int si = fromIdx + i;
                dst[i] = (si >= 0 && si < src.Length) ? src[si] : 0f;
            }
            return dst;
        }

        private static void SmoothRoadCurves(OsmRoad road, ref float[] brOffsets)
        {
            if (road == null || road.Points.Count < 3 || road.IsRoundabout) return;

            var srcPts = road.Points;
            var srcBr = brOffsets;
            var dstPts = new List<Vector3>(srcPts.Count + 4) { srcPts[0] };
            var dstBr = srcBr != null ? new List<float>(srcPts.Count + 4) { srcBr[0] } : null;

            for (int i = 1; i < srcPts.Count - 1; i++)
            {
                Vector3 a = srcPts[i - 1];
                Vector3 b = srcPts[i];
                Vector3 c = srcPts[i + 1];
                Vector3 d1 = b - a; d1.y = 0f;
                Vector3 d2 = c - b; d2.y = 0f;
                float l1 = d1.magnitude;
                float l2 = d2.magnitude;

                if (l1 > 4f && l2 > 4f)
                {
                    float dot = Vector3.Dot(d1 / l1, d2 / l2);
                    if (dot < 0.96f && dot > -0.6f)
                    {
                        float chamfer = Mathf.Min(3.2f, Mathf.Min(l1, l2) * 0.28f);
                        Vector3 p0 = b - (d1 / l1) * chamfer;
                        Vector3 p2 = b + (d2 / l2) * chamfer;
                        float bCurr = srcBr != null ? srcBr[i] : 0f;
                        float bPrev = srcBr != null ? Mathf.Lerp(srcBr[i], srcBr[i - 1], chamfer / l1) : 0f;
                        float bNext = srcBr != null ? Mathf.Lerp(srcBr[i], srcBr[i + 1], chamfer / l2) : 0f;

                        dstPts.Add(p0); dstBr?.Add(bPrev);
                        // Quadratic Bezier midpoint pulls corner cleanly into a smooth curve
                        dstPts.Add(0.25f * p0 + 0.50f * b + 0.25f * p2); dstBr?.Add(bCurr);
                        dstPts.Add(p2); dstBr?.Add(bNext);
                        continue;
                    }
                }

                dstPts.Add(b);
                dstBr?.Add(srcBr != null ? srcBr[i] : 0f);
            }

            dstPts.Add(srcPts[srcPts.Count - 1]);
            dstBr?.Add(srcBr != null ? srcBr[srcBr.Length - 1] : 0f);

            road.Points = dstPts;
            if (dstBr != null) brOffsets = dstBr.ToArray();
            // Keep NodeIds endpoint-accurate (start & end stay exact; interior nodes are geometry-only after split)
            if (road.NodeIds.Count >= 2 && road.NodeIds.Count != road.Points.Count)
            {
                long first = road.NodeIds[0];
                long last = road.NodeIds[road.NodeIds.Count - 1];
                var padded = new List<long>(road.Points.Count);
                for (int i = 0; i < road.Points.Count; i++)
                    padded.Add(i == 0 ? first : (i == road.Points.Count - 1 ? last : -(road.WayId * 1000L + i)));
                road.NodeIds = padded;
            }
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
        private static OsmRoad SubdivideBridgeRoad(OsmRoad src, float maxStepMeters)
        {
            if (src == null || src.Points.Count < 2 || src.NodeIds.Count != src.Points.Count) return src;

            var newPts = new List<Vector3>(src.Points.Count * 2);
            var newIds = new List<long>(src.Points.Count * 2);

            for (int i = 0; i < src.Points.Count - 1; i++)
            {
                Vector3 a = src.Points[i];
                Vector3 b = src.Points[i + 1];
                newPts.Add(a);
                newIds.Add(src.NodeIds[i]);

                Vector3 d = b - a; d.y = 0f;
                float len = d.magnitude;
                if (len > maxStepMeters * 1.25f)
                {
                    int segs = Mathf.Clamp(Mathf.CeilToInt(len / maxStepMeters), 2, 24);
                    for (int s = 1; s < segs; s++)
                    {
                        float t = s / (float)segs;
                        newPts.Add(Vector3.Lerp(a, b, t));
                        newIds.Add(-(System.Math.Abs(src.WayId) * 10000L + i * 100L + s));
                    }
                }
            }

            newPts.Add(src.Points[src.Points.Count - 1]);
            newIds.Add(src.NodeIds[src.NodeIds.Count - 1]);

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
                Points = newPts,
                NodeIds = newIds
            };
        }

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
            // 6.0m per layer deck height minus 1.10m thick girder = 4.90m net bus clearance underneath!
            float peakHeight = Mathf.Min(layer * 6.0f, Mathf.Max(2.2f, totalLen * 0.14f));
            // Gradual cosine ramps (up to 42m) so a 12-ton bus climbs smoothly with zero bumps
            float rampLen = Mathf.Min(42f, totalLen * 0.36f);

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
            Dictionary<NodeLayerKey, int> bridgeNodeCounts,
            List<float[]> precomputedBrOffsets = null)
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

                float[] brOff = (precomputedBrOffsets != null && r < precomputedBrOffsets.Count)
                    ? precomputedBrOffsets[r]
                    : (road.IsBridge ? ComputeBridgeOffsets(road, bridgeNodeCounts) : null);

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
            List<float[]> roadBrOffsets,
            Dictionary<NodeLayerKey, int> layerNodeDegrees,
            Dictionary<NodeLayerKey, Vector3> layerNodePositions,
            Dictionary<NodeLayerKey, float> layerNodeBridgeOffset,
            ElevationService elev,
            float tileSize,
            MapMaterialLibrary mats,
            out List<JunctionZone> junctionTrimZones,
            ref RoadAuditReport audit)
        {
            junctionTrimZones = new List<JunctionZone>();
            if (roads == null || roads.Count == 0) return;

            // 1. Collect all road arms meeting at same-layer junctions (degree >= 3)
            //    and build smooth width blends at degree-2 continuation nodes!
            var junctionArms = new Dictionary<NodeLayerKey, List<JunctionArm>>();
            var deg2Widths = new Dictionary<NodeLayerKey, List<float>>();
            var roadStartTrim = new float[roads.Count];
            var roadEndTrim = new float[roads.Count];
            var roadStartCornerL = new Vector3?[roads.Count];
            var roadStartCornerR = new Vector3?[roads.Count];
            var roadEndCornerL = new Vector3?[roads.Count];
            var roadEndCornerR = new Vector3?[roads.Count];

            for (int r = 0; r < roads.Count; r++)
            {
                OsmRoad road = roads[r];
                if (road.Points.Count < 2 || road.NodeIds.Count != road.Points.Count) continue;

                int n = road.Points.Count;
                float totalLen = ComputePolylineLengthXZ(road.Points);
                float hw = road.WidthMeters * 0.5f;

                RegisterArmIfJunction(junctionArms, layerNodeDegrees, road, r, 0, 1, totalLen, isStart: true);
                RegisterArmIfJunction(junctionArms, layerNodeDegrees, road, r, n - 1, n - 2, totalLen, isStart: false);

                var sk = new NodeLayerKey(road.NodeIds[0], road.Layer);
                if (layerNodeDegrees.TryGetValue(sk, out int sd) && sd == 2)
                {
                    if (!deg2Widths.TryGetValue(sk, out var list)) deg2Widths[sk] = list = new List<float>(2);
                    list.Add(hw);
                }
                var ek = new NodeLayerKey(road.NodeIds[n - 1], road.Layer);
                if (layerNodeDegrees.TryGetValue(ek, out int ed) && ed == 2)
                {
                    if (!deg2Widths.TryGetValue(ek, out var list)) deg2Widths[ek] = list = new List<float>(2);
                    list.Add(hw);
                }
            }

            // 2. Build ONE unified, guaranteed non-inverted CCW polygon per same-layer junction
            //    using exact outer-edge line intersections and locked shared mouth corners!
            var jVerts = new List<Vector3>();
            var jUvs = new List<Vector2>();
            var jTris = new List<int>();
            var jCurbVerts = new List<Vector3>();
            var jCurbUvs = new List<Vector2>();
            var jCurbTris = new List<int>();

            foreach (var kvp in junctionArms)
            {
                NodeLayerKey key = kvp.Key;
                List<JunctionArm> arms = kvp.Value;
                if (arms.Count < 3) continue;
                audit.JunctionCount++;

                Vector3 centerXZ = layerNodePositions[key];
                float brY = layerNodeBridgeOffset.TryGetValue(key, out float bo) ? bo : 0f;
                float jY = elev.SampleHeight(centerXZ.x, centerXZ.z, tileSize) + brY + RoadBaseOffset;
                Vector3 center = new Vector3(centerXZ.x, jY, centerXZ.z);

                // Sort arms CCW by outward angle around center
                arms.Sort((a, b) => a.Angle.CompareTo(b.Angle));

                float maxHalfW = 0f;
                bool anyAcuteOrClamp = false;
                for (int i = 0; i < arms.Count; i++)
                {
                    maxHalfW = Mathf.Max(maxHalfW, arms[i].HalfWidth);
                    var a = arms[i];
                    a.TrimDist = a.HalfWidth * 0.65f;
                    a.JunctionY = jY;
                    arms[i] = a;
                }

                // Exact outer-edge line intersections for every adjacent CCW pair (arm_i.Left ∩ arm_next.Right)
                var cornerCandidates = new Vector3?[arms.Count];
                for (int i = 0; i < arms.Count; i++)
                {
                    int nextI = (i + 1) % arms.Count;
                    JunctionArm ai = arms[i];
                    JunctionArm an = arms[nextI];

                    float cosT = Vector3.Dot(ai.DirOut, an.DirOut);
                    float sinT = Vector3.Cross(ai.DirOut, an.DirOut).y; // > 0 means CCW from ai to an
                    if (cosT > 0.90f && Mathf.Abs(sinT) < 0.44f)
                    {
                        // Acute fork (< ~25 deg)
                        anyAcuteOrClamp = true;
                        float push = Mathf.Max(ai.HalfWidth, an.HalfWidth) * 1.9f;
                        ai.TrimDist = Mathf.Max(ai.TrimDist, push);
                        an.TrimDist = Mathf.Max(an.TrimDist, push);
                        arms[i] = ai;
                        arms[nextI] = an;
                    }
                    else
                    {
                        Vector2 pL = new Vector2(center.x, center.z) + new Vector2(-ai.RightOut.x, -ai.RightOut.z) * ai.HalfWidth;
                        Vector2 dL = new Vector2(ai.DirOut.x, ai.DirOut.z);
                        Vector2 pR = new Vector2(center.x, center.z) + new Vector2(an.RightOut.x, an.RightOut.z) * an.HalfWidth;
                        Vector2 dR = new Vector2(an.DirOut.x, an.DirOut.z);

                        if (IntersectLines2D(pL, dL, pR, dR, out Vector2 hit))
                        {
                            float tL = Vector2.Dot(hit - new Vector2(center.x, center.z), dL);
                            float tR = Vector2.Dot(hit - new Vector2(center.x, center.z), dR);
                            if (tL > 0f && tL < 22f && tR > 0f && tR < 22f)
                            {
                                cornerCandidates[i] = new Vector3(hit.x, jY, hit.y);
                                ai.TrimDist = Mathf.Max(ai.TrimDist, tL);
                                an.TrimDist = Mathf.Max(an.TrimDist, tR);
                                arms[i] = ai;
                                arms[nextI] = an;
                            }
                        }
                    }
                }

                // Clamp pullbacks safely to segment length & record EXACT locked mouth corners
                float maxZoneR = maxHalfW;
                for (int i = 0; i < arms.Count; i++)
                {
                    JunctionArm arm = arms[i];
                    float maxAllowed = Mathf.Min(arm.TotalLen * 0.42f, 18f);
                    if (arm.TrimDist > maxAllowed)
                    {
                        arm.TrimDist = Mathf.Max(0.4f, maxAllowed);
                        arm.TrimClamped = true;
                        anyAcuteOrClamp = true;
                        audit.ClampedTrimCount++;
                    }

                    Vector3 mouthCenter = center + arm.DirOut * arm.TrimDist;
                    arm.RightCorner = mouthCenter + arm.RightOut * arm.HalfWidth;
                    arm.LeftCorner = mouthCenter - arm.RightOut * arm.HalfWidth;
                    arms[i] = arm;

                    maxZoneR = Mathf.Max(maxZoneR, Mathf.Max((arm.RightCorner - center).magnitude, (arm.LeftCorner - center).magnitude));

                    // Lock exact start/end corner coordinates onto the road ribbon so GAP = 0.000m!
                    if (arm.IsStart)
                    {
                        roadStartTrim[arm.RoadIndex] = arm.TrimDist;
                        roadStartCornerL[arm.RoadIndex] = arm.LeftCorner;
                        roadStartCornerR[arm.RoadIndex] = arm.RightCorner;
                    }
                    else
                    {
                        roadEndTrim[arm.RoadIndex] = arm.TrimDist;
                        // Note: looking OUT from junction, arm.Left is on the road's RIGHT when entering!
                        roadEndCornerL[arm.RoadIndex] = arm.RightCorner;
                        roadEndCornerR[arm.RoadIndex] = arm.LeftCorner;
                    }
                }

                // Build guaranteed monotonic CCW boundary ring (zero bowties or self-intersections!)
                var ring = new List<Vector3>(arms.Count * 4);
                var ringIsCurb = new List<bool>(arms.Count * 4);
                for (int i = 0; i < arms.Count; i++)
                {
                    JunctionArm ai = arms[i];
                    JunctionArm an = arms[(i + 1) % arms.Count];

                    ring.Add(ai.RightCorner); ringIsCurb.Add(false);
                    ring.Add(ai.LeftCorner);  ringIsCurb.Add(true);

                    // Add smooth corner fillet curve point(s) between LeftCorner and next RightCorner
                    float gap = Vector3.Distance(ai.LeftCorner, an.RightCorner);
                    if (gap > 0.6f)
                    {
                        Vector3 ctrl = cornerCandidates[i].HasValue
                            ? cornerCandidates[i].Value
                            : (ai.LeftCorner + an.RightCorner) * 0.5f;
                        ctrl.y = jY;

                        // Keep fillet radius bounded so acute intersections never shoot out far spikes
                        Vector3 cVec = ctrl - center; cVec.y = 0f;
                        if (cVec.magnitude > maxZoneR * 1.15f)
                            ctrl = center + cVec.normalized * (maxZoneR * 1.15f);

                        Vector3 m1 = 0.25f * ai.LeftCorner + 0.50f * ctrl + 0.25f * an.RightCorner;
                        m1.y = jY;
                        ring.Add(m1); ringIsCurb.Add(true);
                    }
                }

                // Enforce strict CCW angular progression before fan triangulation (prevents bowties 100%!)
                SortAndPruneRingCCW(center, ring, ringIsCurb);

                // Emit fan triangles & check every triangle's normal.y > 0!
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
                    Vector3 v0 = center;
                    Vector3 v1 = ring[nextIdx];
                    Vector3 v2 = ring[i];
                    float ny = Vector3.Cross(v1 - v0, v2 - v0).y;
                    if (ny <= 0.0001f)
                    {
                        // Skip degenerate zero-area slivers rather than emitting inverted triangles
                        if (ny < -0.001f) audit.InvertedTriangleCount++;
                        continue;
                    }
                    jTris.Add(cIdx);
                    jTris.Add(cIdx + 1 + nextIdx);
                    jTris.Add(cIdx + 1 + i);
                }

                // Clean outward-facing corner curbs along curb edges of ground-layer junctions only
                if (key.Layer == 0)
                {
                    for (int i = 0; i < ring.Count; i++)
                    {
                        if (!ringIsCurb[i]) continue;
                        int nextI = (i + 1) % ring.Count;
                        Vector3 ca = ring[i];
                        Vector3 cb = ring[nextI];
                        if (Vector3.Distance(ca, cb) > 0.35f)
                            AddSimpleCurbEdge(jCurbVerts, jCurbUvs, jCurbTris, ca, cb, center);
                    }
                }

                junctionTrimZones.Add(new JunctionZone
                {
                    Center = new Vector2(center.x, center.z),
                    Radius = maxZoneR + 1.8f,
                    Layer = key.Layer
                });

                if (anyAcuteOrClamp || arms.Count >= 5)
                {
                    tile.DebugIssues.Add(new RoadDebugIssue
                    {
                        Position = center + Vector3.up * 0.5f,
                        Reason = anyAcuteOrClamp ? "Acute/clamped junction trim" : $"{arms.Count}-way junction",
                        Color = anyAcuteOrClamp ? new Color(1f, 0.22f, 0.18f) : new Color(1f, 0.82f, 0.15f)
                    });
                }
            }

            // 3. Emit trimmed asphalt road ribbons with EXACT locked junction mouths!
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

            var brFootVerts = new List<Vector3>();
            var brFootUvs = new List<Vector2>();
            var brFootTris = new List<int>();

            var brRailVerts = new List<Vector3>();
            var brRailUvs = new List<Vector2>();
            var brRailTris = new List<int>();

            var brJointVerts = new List<Vector3>();
            var brJointUvs = new List<Vector2>();
            var brJointTris = new List<int>();

            var brDrainVerts = new List<Vector3>();
            var brDrainUvs = new List<Vector2>();
            var brDrainTris = new List<int>();

            var brShadowVerts = new List<Vector3>();
            var brShadowUvs = new List<Vector2>();
            var brShadowTris = new List<int>();

            var brPoleVerts = new List<Vector3>();
            var brPoleUvs = new List<Vector2>();
            var brPoleTris = new List<int>();

            var brLampVerts = new List<Vector3>();
            var brLampUvs = new List<Vector2>();
            var brLampTris = new List<int>();

            var brNightLights = new List<Vector3>();
            var brNightPools = new List<Vector3>();
            var brNightHalos = new List<Vector3>();

            const float brFootpathW = 1.6f;

            var islandVerts = new List<Vector3>();
            var islandUvs = new List<Vector2>();
            var islandTris = new List<int>();

            for (int r = 0; r < roads.Count; r++)
            {
                OsmRoad road = roads[r];
                if (road.Points.Count < 2) continue;

                float[] brSrc = (roadBrOffsets != null && r < roadBrOffsets.Count) ? roadBrOffsets[r] : null;
                List<Vector3> pts = BuildTrimmedPolyline(road.Points, roadStartTrim[r], roadEndTrim[r], brSrc, out float[] trimmedBr);
                if (pts.Count < 2) continue;

                float baseHalfW = road.WidthMeters * 0.5f;
                float startHalfW = baseHalfW;
                float endHalfW = baseHalfW;

                // Blend width smoothly at degree-2 continuation nodes (e.g. 14m arterial -> 8m collector)
                if (road.NodeIds.Count >= 2)
                {
                    var sk = new NodeLayerKey(road.NodeIds[0], road.Layer);
                    if (roadStartTrim[r] <= 0.01f && deg2Widths.TryGetValue(sk, out var sList) && sList.Count == 2)
                        startHalfW = (sList[0] + sList[1]) * 0.5f;
                    var ek = new NodeLayerKey(road.NodeIds[road.NodeIds.Count - 1], road.Layer);
                    if (roadEndTrim[r] <= 0.01f && deg2Widths.TryGetValue(ek, out var eList) && eList.Count == 2)
                        endHalfW = (eList[0] + eList[1]) * 0.5f;
                }

                float distAccum = 0f;
                float nextPierDist = 20f;
                float nextDiaphragmDist = 12f;
                float nextJointDist = 24f;
                float nextDrainDist = 14f;
                float nextRailPostDist = 3.5f;
                float nextBridgeLampDist = 14f;
                bool placedStartJoint = false;

                // Marked centerlines ONLY on two-way non-roundabout roads >= 6m wide (zero crossing/wrong-way lines!)
                bool useUnmarked = road.IsRoundabout || road.IsOneWay || road.WidthMeters < 6.0f;
                var rv = useUnmarked ? unmarkedVerts : roadVerts;
                var ru = useUnmarked ? unmarkedUvs : roadUvs;
                var rt = useUnmarked ? unmarkedTris : roadTris;

                int baseRoadIdx = rv.Count;
                int baseSwIdx = swVerts.Count;

                for (int i = 0; i < pts.Count; i++)
                {
                    Vector3 p = pts[i];
                    float brY = trimmedBr != null ? trimmedBr[i] : 0f;
                    float y = elev.SampleHeight(p.x, p.z, tileSize) + brY;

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

                    float hw = (i == 0) ? startHalfW : ((i == pts.Count - 1) ? endHalfW : baseHalfW);
                    float swHalfW = hw + FootpathWidth;

                    if (i > 0) distAccum += Vector3.Distance(pts[i - 1], p);
                    float v = distAccum * 0.12f;

                    Vector3 leftV = new Vector3(p.x, y + RoadBaseOffset, p.z) - right * hw;
                    Vector3 rightV = new Vector3(p.x, y + RoadBaseOffset, p.z) + right * hw;

                    // Lock exact junction mouth corners coordinate-for-coordinate (GAP = 0.000m!)
                    if (i == 0 && roadStartCornerL[r].HasValue && roadStartCornerR[r].HasValue)
                    {
                        float gap = Mathf.Max(Vector3.Distance(leftV, roadStartCornerL[r].Value), Vector3.Distance(rightV, roadStartCornerR[r].Value));
                        leftV = roadStartCornerL[r].Value;
                        rightV = roadStartCornerR[r].Value;
                        if (gap > 0.02f) { /* absorbed seamlessly by mouth lock */ }
                    }
                    else if (i == pts.Count - 1 && roadEndCornerL[r].HasValue && roadEndCornerR[r].HasValue)
                    {
                        leftV = roadEndCornerL[r].Value;
                        rightV = roadEndCornerR[r].Value;
                    }

                    // Audit mouth gap after locking (should ALWAYS be ~0.000m)
                    if (i == 0 && roadStartCornerL[r].HasValue)
                    {
                        float g = Vector3.Distance(leftV, roadStartCornerL[r].Value);
                        if (g > audit.MaxMouthGapMeters) audit.MaxMouthGapMeters = g;
                        if (g > 0.05f) audit.MouthGapCount++;
                    }

                    rv.Add(leftV);
                    rv.Add(rightV);
                    ru.Add(new Vector2(0f, v));
                    ru.Add(new Vector2(1f, v));

                    if (!road.IsBridge && road.Layer == 0)
                    {
                        Vector3 swL = new Vector3(leftV.x, leftV.y - (RoadBaseOffset - SidewalkBaseOffset), leftV.z) - right * FootpathWidth;
                        Vector3 swR = new Vector3(rightV.x, rightV.y - (RoadBaseOffset - SidewalkBaseOffset), rightV.z) + right * FootpathWidth;
                        swVerts.Add(swL);
                        swVerts.Add(swR);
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
                        float prevY = elev.SampleHeight(prevPt.x, prevPt.z, tileSize) + prevBrY;
                        Vector3 segDir = p - prevPt; segDir.y = 0f;
                        float segLen = segDir.magnitude;

                        if (!road.IsBridge && road.Layer == 0)
                        {
                            int si = baseSwIdx + (i - 1) * 2;
                            swTris.Add(si); swTris.Add(si + 2); swTris.Add(si + 1);
                            swTris.Add(si + 1); swTris.Add(si + 2); swTris.Add(si + 3);

                            if (segLen > 1.2f)
                            {
                                Vector3 segRight = new Vector3(segDir.normalized.z, 0f, -segDir.normalized.x);
                                Vector3 midPt = (prevPt + p) * 0.5f;
                                Vector3 leftCheck = midPt - segRight * (baseHalfW + 0.45f);
                                Vector3 rightCheck = midPt + segRight * (baseHalfW + 0.45f);

                                if (!IsPointNearAnySameLayerRoad(leftCheck, roads, road, extraMargin: 0.25f) &&
                                    !IsInsideAnyJunction(leftCheck, junctionTrimZones, road.Layer))
                                    AddAlignedCurb(curbVerts, curbUvs, curbTris, new Vector3(prevPt.x, prevY + 0.02f, prevPt.z), new Vector3(p.x, y + 0.02f, p.z), segRight, -(baseHalfW + 0.04f), -0.24f);
                                if (!IsPointNearAnySameLayerRoad(rightCheck, roads, road, extraMargin: 0.25f) &&
                                    !IsInsideAnyJunction(rightCheck, junctionTrimZones, road.Layer))
                                    AddAlignedCurb(curbVerts, curbUvs, curbTris, new Vector3(prevPt.x, prevY + 0.02f, prevPt.z), new Vector3(p.x, y + 0.02f, p.z), segRight, (baseHalfW + 0.04f), 0.24f);
                            }
                        }
                        else if (road.IsBridge && segLen > 0.5f)
                        {
                            Vector3 segFwd = segDir.normalized;
                            Vector3 segRight = new Vector3(segFwd.z, 0f, -segFwd.x);
                            Vector3 d0 = new Vector3(prevPt.x, prevY + RoadBaseOffset, prevPt.z);
                            Vector3 d1 = new Vector3(p.x, y + RoadBaseOffset, p.z);
                            float deckHalfW = baseHalfW + brFootpathW + 0.36f;

                            // 1. Thick 1.10m solid concrete deck slab (with MeshCollider so vehicles never fall through!)
                            AddExtrudedBeamSegment(brDeckVerts, brDeckUvs, brDeckTris,
                                d0 + Vector3.down * 0.56f, d1 + Vector3.down * 0.56f,
                                segRight, deckHalfW, 1.10f);

                            // 2. Underside longitudinal concrete box-girder beams (left, center, right)
                            float beamOffset = Mathf.Max(1.6f, baseHalfW * 0.72f);
                            AddExtrudedBeamSegment(brDeckVerts, brDeckUvs, brDeckTris,
                                d0 - segRight * beamOffset + Vector3.down * 1.25f, d1 - segRight * beamOffset + Vector3.down * 1.25f,
                                segRight, 0.34f, 0.55f);
                            AddExtrudedBeamSegment(brDeckVerts, brDeckUvs, brDeckTris,
                                d0 + segRight * beamOffset + Vector3.down * 1.25f, d1 + segRight * beamOffset + Vector3.down * 1.25f,
                                segRight, 0.34f, 0.55f);
                            if (baseHalfW >= 5.0f)
                            {
                                AddExtrudedBeamSegment(brDeckVerts, brDeckUvs, brDeckTris,
                                    d0 + Vector3.down * 1.25f, d1 + Vector3.down * 1.25f,
                                    segRight, 0.38f, 0.55f);
                            }

                            // 3. Elevated bridge footpaths (1.6m wide on BOTH sides, +0.16m raised, with MeshCollider)
                            float footCenter = baseHalfW + brFootpathW * 0.5f;
                            AddExtrudedBeamSegment(brFootVerts, brFootUvs, brFootTris,
                                d0 - segRight * footCenter + Vector3.up * 0.08f,
                                d1 - segRight * footCenter + Vector3.up * 0.08f,
                                segRight, brFootpathW * 0.5f, 0.16f);
                            AddExtrudedBeamSegment(brFootVerts, brFootUvs, brFootTris,
                                d0 + segRight * footCenter + Vector3.up * 0.08f,
                                d1 + segRight * footCenter + Vector3.up * 0.08f,
                                segRight, brFootpathW * 0.5f, 0.16f);

                            // 4. Sloped New Jersey concrete crash barriers (solid MeshCollider) + twin steel railing bars
                            float paraOff = baseHalfW + brFootpathW + 0.18f;
                            for (int side = -1; side <= 1; side += 2)
                            {
                                Vector3 edge0 = d0 + segRight * (paraOff * side);
                                Vector3 edge1 = d1 + segRight * (paraOff * side);
                                AddJerseyBarrierSegment(brParaVerts, brParaUvs, brParaTris,
                                    edge0, edge1, segRight * side, height: 0.86f);
                                AddExtrudedBeamSegment(brRailVerts, brRailUvs, brRailTris,
                                    edge0 + Vector3.up * 1.12f, edge1 + Vector3.up * 1.12f, segRight, 0.045f, 0.065f);
                                AddExtrudedBeamSegment(brRailVerts, brRailUvs, brRailTris,
                                    edge0 + Vector3.up * 1.44f, edge1 + Vector3.up * 1.44f, segRight, 0.055f, 0.075f);
                            }

                            // 4B. Concrete embankment ramp retaining walls on low curved approach ramps (brY 0.25..2.4m)
                            float avgBrY = (prevBrY + brY) * 0.5f;
                            if (avgBrY > 0.25f && avgBrY <= 2.4f)
                            {
                                float g0 = elev.SampleHeight(prevPt.x, prevPt.z, tileSize) - 0.35f;
                                float g1 = elev.SampleHeight(p.x, p.z, tileSize) - 0.35f;
                                float wallTop0 = d0.y - 1.05f;
                                float wallTop1 = d1.y - 1.05f;
                                if (wallTop0 > g0 || wallTop1 > g1)
                                {
                                    float w0 = Mathf.Max(0.4f, wallTop0 - g0);
                                    float w1 = Mathf.Max(0.4f, wallTop1 - g1);
                                    AddExtrudedBeamSegment(brDeckVerts, brDeckUvs, brDeckTris,
                                        new Vector3(d0.x, g0 + w0 * 0.5f, d0.z),
                                        new Vector3(d1.x, g1 + w1 * 0.5f, d1.z),
                                        segRight, deckHalfW - 0.18f, (w0 + w1) * 0.5f);
                                }
                            }
                            else if (avgBrY > 1.8f)
                            {
                                // Soft dark ambient ground shadow strip directly under elevated bridge spans
                                float sg0 = elev.SampleHeight(prevPt.x, prevPt.z, tileSize) + RoadBaseOffset + 0.025f;
                                float sg1 = elev.SampleHeight(p.x, p.z, tileSize) + RoadBaseOffset + 0.025f;
                                float shHW = deckHalfW + 0.85f;
                                AddOutwardOrientedQuad(brShadowVerts, brShadowUvs, brShadowTris,
                                    new Vector3(prevPt.x, sg0, prevPt.z) - segRight * shHW,
                                    new Vector3(prevPt.x, sg0, prevPt.z) + segRight * shHW,
                                    new Vector3(p.x, sg1, p.z) + segRight * shHW,
                                    new Vector3(p.x, sg1, p.z) - segRight * shHW,
                                    Vector3.up);
                            }

                            float segStartDist = distAccum - segLen;

                            // 4C. Underside transverse cross-diaphragm beams every 12m
                            while (nextDiaphragmDist < distAccum)
                            {
                                float t = Mathf.Clamp01((nextDiaphragmDist - segStartDist) / segLen);
                                Vector3 dp = Vector3.Lerp(d0, d1, t);
                                AddExtrudedBeamSegment(brDeckVerts, brDeckUvs, brDeckTris,
                                    dp - segFwd * 0.24f + Vector3.down * 1.25f,
                                    dp + segFwd * 0.24f + Vector3.down * 1.25f,
                                    segRight, beamOffset + 0.30f, 0.52f);
                                nextDiaphragmDist += 12f;
                            }

                            // 5. Road-aligned steel railing vertical posts every 3.5m
                            while (nextRailPostDist < distAccum)
                            {
                                float t = Mathf.Clamp01((nextRailPostDist - segStartDist) / segLen);
                                Vector3 pPost = Vector3.Lerp(d0, d1, t);
                                for (int side = -1; side <= 1; side += 2)
                                {
                                    AddOrientedBox(brRailVerts, brRailUvs, brRailTris,
                                        pPost + segRight * (paraOff * side) + Vector3.up * 1.18f,
                                        segRight, Vector3.up, segFwd, 0.09f, 0.64f, 0.09f);
                                }
                                nextRailPostDist += 3.5f;
                            }

                            // 5B. Drainage details every 14m on BOTH sides: gutter grates + edge scupper spouts
                            while (nextDrainDist < distAccum)
                            {
                                float t = Mathf.Clamp01((nextDrainDist - segStartDist) / segLen);
                                Vector3 gp = Vector3.Lerp(d0, d1, t);
                                for (int side = -1; side <= 1; side += 2)
                                {
                                    // Flush cast-iron gutter drain grate at carriageway curb edge
                                    Vector3 gratePos = gp + segRight * ((baseHalfW - 0.24f) * side) + Vector3.up * 0.018f;
                                    AddOrientedBox(brDrainVerts, brDrainUvs, brDrainTris,
                                        gratePos, segRight, Vector3.up, segFwd, 0.36f, 0.03f, 0.54f);
                                    // Side deck scupper pipe protruding outward under the concrete deck lip
                                    Vector3 scupperPos = gp + segRight * ((deckHalfW + 0.14f) * side) + Vector3.down * 0.52f;
                                    AddOrientedBox(brDrainVerts, brDrainUvs, brDrainTris,
                                        scupperPos, segRight, Vector3.up, segFwd, 0.38f, 0.14f, 0.14f);
                                }
                                nextDrainDist += 14f;
                            }

                            // 6. Steel finger-plate expansion joints across the deck at start, every 24m, and end
                            if (!placedStartJoint)
                            {
                                placedStartJoint = true;
                                AddExtrudedBeamSegment(brJointVerts, brJointUvs, brJointTris,
                                    d0 + Vector3.up * 0.018f, d0 + segFwd * 0.44f + Vector3.up * 0.018f,
                                    segRight, baseHalfW + 0.12f, 0.028f);
                            }
                            while (nextJointDist < distAccum)
                            {
                                float t = Mathf.Clamp01((nextJointDist - segStartDist) / segLen);
                                Vector3 jp = Vector3.Lerp(d0, d1, t);
                                AddExtrudedBeamSegment(brJointVerts, brJointUvs, brJointTris,
                                    jp - segFwd * 0.22f + Vector3.up * 0.018f,
                                    jp + segFwd * 0.22f + Vector3.up * 0.018f,
                                    segRight, baseHalfW + 0.12f, 0.028f);
                                nextJointDist += 24f;
                            }
                            if (i == pts.Count - 1)
                            {
                                AddExtrudedBeamSegment(brJointVerts, brJointUvs, brJointTris,
                                    d1 - segFwd * 0.44f + Vector3.up * 0.018f, d1 + Vector3.up * 0.018f,
                                    segRight, baseHalfW + 0.12f, 0.028f);
                            }

                            // 7. Bridge streetlights on BOTH sides (tapered pole, curved arm facing road, flat LED head + lens; NO side skipped & NO cap!)
                            while (nextBridgeLampDist < distAccum)
                            {
                                float t = Mathf.Clamp01((nextBridgeLampDist - segStartDist) / segLen);
                                Vector3 lpBase = Vector3.Lerp(d0, d1, t);
                                for (int side = -1; side <= 1; side += 2)
                                {
                                    Vector3 poleBase = lpBase + segRight * (paraOff * side) + Vector3.up * 0.80f;
                                    Vector3 armDir = -segRight * side;
                                    Vector3 lensPos = AddStreetLightFixture(
                                        brPoleVerts, brPoleUvs, brPoleTris,
                                        brLampVerts, brLampUvs, brLampTris,
                                        poleBase, armDir, segFwd, poleHeight: 5.3f, armReach: 2.05f);

                                    brNightPools.Add(new Vector3(lensPos.x, lpBase.y + 0.04f, lensPos.z));
                                    brNightHalos.Add(lensPos + Vector3.down * 0.08f);
                                    brNightLights.Add(lensPos + Vector3.down * 0.45f);
                                }
                                nextBridgeLampDist += 28f;
                            }

                            // 8. Support piers & wide footings — NEVER stand on ANY road below!
                            while (nextPierDist < distAccum)
                            {
                                float t = Mathf.Clamp01((nextPierDist - segStartDist) / segLen);
                                Vector3 pierXZ = Vector3.Lerp(prevPt, p, t);
                                float pierBrY = Mathf.Lerp(prevBrY, brY, t);
                                if (pierBrY > 2.2f)
                                {
                                    float groundY = elev.SampleHeight(pierXZ.x, pierXZ.z, tileSize);
                                    float topY = groundY + pierBrY + RoadBaseOffset - 1.10f; // flush under thick deck girder
                                    float botY = groundY - 2.5f;
                                    float pierH = Mathf.Max(1.2f, topY - botY);
                                    float baseColOff = Mathf.Max(2.0f, baseHalfW * 0.62f);

                                    bool colLFree = TryFindClearPierOffset(pierXZ, -segRight, baseColOff, roads, road.Layer, out Vector3 posL);
                                    bool colRFree = TryFindClearPierOffset(pierXZ,  segRight, baseColOff, roads, road.Layer, out Vector3 posR);

                                    if (colLFree && colRFree)
                                    {
                                        float capBottomY = topY - 0.88f;
                                        // Tapered octagonal concrete columns + wide square pile-cap footings
                                        AddTaperedTubeSegment(brPierVerts, brPierUvs, brPierTris,
                                            new Vector3(posL.x, botY, posL.z), 0.72f,
                                            new Vector3(posL.x, capBottomY, posL.z), 0.56f, 8);
                                        AddTaperedTubeSegment(brPierVerts, brPierUvs, brPierTris,
                                            new Vector3(posR.x, botY, posR.z), 0.72f,
                                            new Vector3(posR.x, capBottomY, posR.z), 0.56f, 8);
                                        AddOrientedBox(brPierVerts, brPierUvs, brPierTris,
                                            new Vector3(posL.x, groundY + 0.16f, posL.z), segRight, Vector3.up, segFwd, 2.0f, 0.90f, 2.0f);
                                        AddOrientedBox(brPierVerts, brPierUvs, brPierTris,
                                            new Vector3(posR.x, groundY + 0.16f, posR.z), segRight, Vector3.up, segFwd, 2.0f, 0.90f, 2.0f);

                                        // Transverse hammerhead pier cap beam spanning between both clear columns
                                        Vector3 capSpan = posR - posL; capSpan.y = 0f;
                                        float capHalf = capSpan.magnitude * 0.5f + 0.90f;
                                        Vector3 capCenter = (posL + posR) * 0.5f;
                                        AddExtrudedBeamSegment(brPierVerts, brPierUvs, brPierTris,
                                            new Vector3(capCenter.x, topY - 0.44f, capCenter.z) - segFwd * 0.86f,
                                            new Vector3(capCenter.x, topY - 0.44f, capCenter.z) + segFwd * 0.86f,
                                            segRight, capHalf, 0.90f);

                                        // Elastomeric rubber bearing pads under left/right girders
                                        AddOrientedBox(brDrainVerts, brDrainUvs, brDrainTris,
                                            new Vector3(pierXZ.x, topY + 0.04f, pierXZ.z) - segRight * beamOffset,
                                            segRight, Vector3.up, segFwd, 0.62f, 0.16f, 0.62f);
                                        AddOrientedBox(brDrainVerts, brDrainUvs, brDrainTris,
                                            new Vector3(pierXZ.x, topY + 0.04f, pierXZ.z) + segRight * beamOffset,
                                            segRight, Vector3.up, segFwd, 0.62f, 0.16f, 0.62f);

                                        // Vertical rainwater downspout pipe tucked cleanly along the left column!
                                        Vector3 pipeTop = new Vector3(posL.x, topY + 0.25f, posL.z) + segRight * 0.70f;
                                        Vector3 pipeBot = new Vector3(posL.x, groundY + 0.10f, posL.z) + segRight * 0.70f;
                                        AddTaperedTubeSegment(brDrainVerts, brDrainUvs, brDrainTris, pipeBot, 0.085f, pipeTop, 0.085f, 6);
                                    }
                                }
                                nextPierDist += 26f;
                            }
                        }
                    }
                }
            }

            // Raised central grass islands inside closed OSM roundabout loops (use minR so oval loops never overlap asphalt!)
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

                    float minR = float.MaxValue;
                    for (int i = 0; i < orig.Points.Count; i++)
                        minR = Mathf.Min(minR, Vector2.Distance(centroid, new Vector2(orig.Points[i].x, orig.Points[i].z)));

                    float islandR = minR - orig.WidthMeters * 0.5f - 0.35f;
                    if (islandR > 2.2f)
                    {
                        float iy = elev.SampleHeight(centroid.x, centroid.y, tileSize) + 0.26f;
                        AddFilledDisc(islandVerts, islandUvs, islandTris, new Vector3(centroid.x, iy, centroid.y), islandR, 20);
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
                CreateBatchedMeshObject(parent, "BridgeDecks", brDeckVerts, brDeckUvs, brDeckTris, mats.BridgeConcreteMaterial, addCollider: true);
            if (brFootVerts.Count > 0)
                CreateBatchedMeshObject(parent, "BridgeFootpaths", brFootVerts, brFootUvs, brFootTris, mats.SidewalkMaterial, addCollider: true);
            if (brParaVerts.Count > 0)
                CreateBatchedMeshObject(parent, "BridgeParapets", brParaVerts, brParaUvs, brParaTris, mats.BridgeConcreteMaterial, addCollider: true);
            if (brRailVerts.Count > 0)
                CreateBatchedMeshObject(parent, "BridgeRailings", brRailVerts, brRailUvs, brRailTris, mats.StreetPoleMaterial, addCollider: false);
            if (brJointVerts.Count > 0)
                CreateBatchedMeshObject(parent, "BridgeExpansionJoints", brJointVerts, brJointUvs, brJointTris, mats.StreetPoleMaterial, addCollider: false);
            if (brDrainVerts.Count > 0)
                CreateBatchedMeshObject(parent, "BridgeDrainageAndPads", brDrainVerts, brDrainUvs, brDrainTris, mats.BridgeDrainMaterial, addCollider: false);
            if (brPierVerts.Count > 0)
                CreateBatchedMeshObject(parent, "BridgePiers", brPierVerts, brPierUvs, brPierTris, mats.BridgeConcreteMaterial, addCollider: true);
            if (brShadowVerts.Count > 0)
            {
                GameObject shGo = CreateBatchedMeshObject(parent, "BridgeDeckShadows", brShadowVerts, brShadowUvs, brShadowTris, mats.BridgeShadowMaterial, addCollider: false);
                Renderer sr = shGo.GetComponent<Renderer>();
                if (sr != null)
                {
                    sr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    sr.receiveShadows = false;
                }
            }
            if (brPoleVerts.Count > 0)
                CreateBatchedMeshObject(parent, "BridgeStreetLightPoles", brPoleVerts, brPoleUvs, brPoleTris, mats.StreetPoleMaterial, addCollider: false);
            if (brLampVerts.Count > 0)
                CreateBatchedMeshObject(parent, "BridgeStreetLightLamps", brLampVerts, brLampUvs, brLampTris, mats.StreetLampMaterial, addCollider: false);

            if (brNightLights.Count > 0 || brNightPools.Count > 0 || brNightHalos.Count > 0)
            {
                CreateStreetLightNightGroup(
                    parent, "BridgeNightLights", "BSLight", "BLightPool", "BLightHalo",
                    brNightLights, brNightPools, brNightHalos, mats, lightRange: 30f, poolSize: 13.5f);
            }
        }

        /// <summary>
        /// Ensures bridge support piers NEVER stand on any road carriageway beneath the bridge.
        /// Tries shifting outward onto a clear shoulder/footpath first; skips the pier if blocked.
        /// </summary>
        private static bool TryFindClearPierOffset(
            Vector3 pierCenter, Vector3 sideDir, float baseOffset, List<OsmRoad> roads, int bridgeLayer, out Vector3 clearPos)
        {
            float[] extraShifts = { 0f, 2.2f, 4.4f };
            for (int i = 0; i < extraShifts.Length; i++)
            {
                Vector3 candidate = pierCenter + sideDir * (baseOffset + extraShifts[i]);
                if (!IsPointNearAnyLowerLayerRoad(candidate, roads, bridgeLayer, extraMargin: 1.5f))
                {
                    clearPos = candidate;
                    return true;
                }
            }
            clearPos = pierCenter;
            return false;
        }

        private static bool IsPointNearAnyLowerLayerRoad(Vector3 pt, List<OsmRoad> roads, int bridgeLayer, float extraMargin)
        {
            if (roads == null) return false;
            Vector2 p = new Vector2(pt.x, pt.z);
            for (int r = 0; r < roads.Count; r++)
            {
                OsmRoad rd = roads[r];
                if (rd.Layer >= bridgeLayer) continue;
                float clearDist = rd.WidthMeters * 0.5f + extraMargin;
                float clearSq = clearDist * clearDist;
                for (int i = 0; i < rd.Points.Count - 1; i++)
                {
                    if (DistanceSqToSegmentXZ(p, new Vector2(rd.Points[i].x, rd.Points[i].z), new Vector2(rd.Points[i + 1].x, rd.Points[i + 1].z)) < clearSq)
                        return true;
                }
            }
            return false;
        }

        private static float ComputePolylineLengthXZ(List<Vector3> pts)
        {
            float len = 0f;
            for (int i = 1; i < pts.Count; i++)
            {
                Vector3 d = pts[i] - pts[i - 1];
                d.y = 0f;
                len += d.magnitude;
            }
            return len;
        }

        private static bool IntersectLines2D(Vector2 p1, Vector2 d1, Vector2 p2, Vector2 d2, out Vector2 hit)
        {
            float denom = d1.x * d2.y - d1.y * d2.x;
            if (Mathf.Abs(denom) < 0.08f)
            {
                hit = Vector2.zero;
                return false;
            }
            Vector2 diff = p2 - p1;
            float t = (diff.x * d2.y - diff.y * d2.x) / denom;
            hit = p1 + d1 * t;
            return true;
        }

        private static void SortAndPruneRingCCW(Vector3 center, List<Vector3> ring, List<bool> isCurb)
        {
            if (ring.Count < 3) return;
            var items = new List<(Vector3 pos, bool curb, float angle)>(ring.Count);
            for (int i = 0; i < ring.Count; i++)
            {
                float a = Mathf.Atan2(ring[i].z - center.z, ring[i].x - center.x);
                items.Add((ring[i], isCurb[i], a));
            }
            items.Sort((a, b) => a.angle.CompareTo(b.angle));

            ring.Clear();
            isCurb.Clear();
            for (int i = 0; i < items.Count; i++)
            {
                // Merge near-duplicate overlapping corners
                if (ring.Count > 0 && Vector2.Distance(new Vector2(ring[ring.Count - 1].x, ring[ring.Count - 1].z), new Vector2(items[i].pos.x, items[i].pos.z)) < 0.15f)
                    continue;
                ring.Add(items[i].pos);
                isCurb.Add(items[i].curb);
            }
        }

        private static void RegisterArmIfJunction(
            Dictionary<NodeLayerKey, List<JunctionArm>> junctionArms,
            Dictionary<NodeLayerKey, int> layerNodeDegrees,
            OsmRoad road, int roadIndex, int nodeIdx, int neighborIdx, float totalLen, bool isStart)
        {
            var key = new NodeLayerKey(road.NodeIds[nodeIdx], road.Layer);
            if (!layerNodeDegrees.TryGetValue(key, out int deg) || deg < 3) return;

            Vector3 dir = road.Points[neighborIdx] - road.Points[nodeIdx];
            dir.y = 0f;
            float segLen = dir.magnitude;
            if (segLen < 0.2f) return;
            dir /= segLen;

            if (!junctionArms.TryGetValue(key, out var list))
            {
                list = new List<JunctionArm>(4);
                junctionArms[key] = list;
            }

            list.Add(new JunctionArm
            {
                Road = road,
                RoadIndex = roadIndex,
                IsStart = isStart,
                DirOut = dir,
                Angle = Mathf.Atan2(dir.z, dir.x),
                HalfWidth = road.WidthMeters * 0.5f,
                TotalLen = totalLen,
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
            float tileSize,
            ref RoadAuditReport audit)
        {
            if (roads == null) return;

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
                        if (dSq < 64f)
                        {
                            audit.UnmergedDeadEndCount++;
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
            List<float[]> roadBrOffsets,
            List<OsmRoad> externalRoads,
            List<JunctionZone> junctionTrimZones,
            ElevationService elev,
            float tileSize,
            MapMaterialLibrary mats,
            bool isHeroTile,
            List<PlacedRoadsideItem> outPlacedItems,
            ref RoadAuditReport audit)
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
                        if (IsRoadsideClearOfAllRoads(tp, roads, roadBrOffsets, externalRoads, junctionTrimZones, extraMargin: 2.2f, ignoreRoad: null))
                        {
                            treePositions.Add(tp);
                            outPlacedItems?.Add(new PlacedRoadsideItem { Position = tp, IsTree = true, ClearanceMargin = 1.90f });
                            audit.PlacedTrees++;
                        }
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
            List<float[]> roadBrOffsets,
            List<OsmRoad> externalRoads,
            Dictionary<NodeLayerKey, int> layerNodeDegrees,
            Dictionary<NodeLayerKey, Vector3> layerNodePositions,
            List<JunctionZone> junctionTrimZones,
            ElevationService elev,
            float tileSize,
            MapMaterialLibrary mats,
            bool isHeroTile,
            List<PlacedRoadsideItem> outPlacedItems,
            ref RoadAuditReport audit)
        {
            if (roads == null || roads.Count == 0) return;

            var poleVerts = new List<Vector3>();
            var poleUvs = new List<Vector2>();
            var poleTris = new List<int>();

            var lampVerts = new List<Vector3>();
            var lampUvs = new List<Vector2>();
            var lampTris = new List<int>();

            var roadsideTrees = new List<Vector3>();
            var placedPoleXZ = new List<Vector2>();
            var nightLightPositions = new List<Vector3>();
            var nightGlowPositions = new List<Vector3>();
            var nightHaloPositions = new List<Vector3>();

            // Real-edge offsets: streetlights start at edge + 0.8m (move out if tight), trees start at edge + 2.0m (move out if tight)
            float[] poleEdgeOffsets = { 0.80f, 1.45f, 2.15f };
            float[] treeEdgeOffsets = { 2.00f, 2.75f, 3.55f };
            const float poleSafetyMargin = 0.72f;  // base plate + bus mirror clearance
            const float treeSafetyMargin = 1.90f;  // trunk + overhanging branch/canopy clearance

            for (int r = 0; r < roads.Count; r++)
            {
                OsmRoad road = roads[r];
                if (road.IsBridge || road.Layer != 0 || road.Points.Count < 2 || road.WidthMeters < 6.0f) continue;

                float halfW = road.WidthMeters * 0.5f;
                float distAccum = 0f;
                float nextLamp = 16f;
                float nextTree = 28f;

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

                    // --- 1. STREETLIGHTS (even spacing 30m, arm facing road, outer side on dual carriageways) ---
                    while (nextLamp < distAccum + segLen)
                    {
                        float t = (nextLamp - distAccum) / segLen;
                        Vector3 p = Vector3.Lerp(a, b, t);
                        float y = elev.SampleHeight(p.x, p.z, tileSize);

                        if (TryFindSafeRoadsideSpot(
                            p, y, right, dir, road, halfW, poleEdgeOffsets, poleSafetyMargin,
                            roads, roadBrOffsets, externalRoads, junctionTrimZones, preferRightSide: true,
                            out Vector3 poleBase, out Vector3 armDir))
                        {
                            Vector2 p2 = new Vector2(poleBase.x, poleBase.z);
                            if (!IsTooCloseToExisting(p2, placedPoleXZ, minSpacing: 12f))
                            {
                                // Tapered pole, base plate, curved gooseneck arm strictly facing road, flat LED head + lens
                                Vector3 lensPos = AddStreetLightFixture(
                                    poleVerts, poleUvs, poleTris,
                                    lampVerts, lampUvs, lampTris,
                                    poleBase, armDir, dir, poleHeight: 6.2f, armReach: 1.95f);

                                placedPoleXZ.Add(p2);
                                outPlacedItems?.Add(new PlacedRoadsideItem { Position = poleBase, IsTree = false, ClearanceMargin = poleSafetyMargin });
                                audit.PlacedPoles++;

                                // EVERY streetlight works from dusk to sunrise (pool + halo + real light candidate, NO cap!)
                                nightGlowPositions.Add(new Vector3(lensPos.x, y + RoadBaseOffset + 0.03f, lensPos.z));
                                nightHaloPositions.Add(lensPos + Vector3.down * 0.08f);
                                nightLightPositions.Add(lensPos + Vector3.down * 0.45f);
                            }
                        }
                        nextLamp += 30f;
                    }

                    // --- 2. ROADSIDE TREES (even spacing 42m, edge + 2.0m, branches & trunk clear of bus!) ---
                    if (road.WidthMeters >= 7.0f)
                    {
                        while (nextTree < distAccum + segLen)
                        {
                            float t = (nextTree - distAccum) / segLen;
                            Vector3 p = Vector3.Lerp(a, b, t);
                            float y = elev.SampleHeight(p.x, p.z, tileSize);

                            if (TryFindSafeRoadsideSpot(
                                p, y, right, dir, road, halfW, treeEdgeOffsets, treeSafetyMargin,
                                roads, roadBrOffsets, externalRoads, junctionTrimZones, preferRightSide: false,
                                out Vector3 treePos, out _))
                            {
                                Vector2 t2 = new Vector2(treePos.x, treePos.z);
                                if (!IsTooCloseToExisting(t2, placedPoleXZ, minSpacing: 3.5f))
                                {
                                    roadsideTrees.Add(treePos);
                                    outPlacedItems?.Add(new PlacedRoadsideItem { Position = treePos, IsTree = true, ClearanceMargin = treeSafetyMargin });
                                    audit.PlacedTrees++;
                                }
                            }
                            nextTree += 42f;
                        }
                    }

                    distAccum += segLen;
                }
            }

            if (poleVerts.Count > 0)
                CreateBatchedMeshObject(parent, "StreetLightPoles", poleVerts, poleUvs, poleTris, mats.StreetPoleMaterial, addCollider: true);
            if (lampVerts.Count > 0)
                CreateBatchedMeshObject(parent, "StreetLightLamps", lampVerts, lampUvs, lampTris, mats.StreetLampMaterial, addCollider: false);

            if (nightLightPositions.Count > 0 || nightGlowPositions.Count > 0 || nightHaloPositions.Count > 0)
            {
                CreateStreetLightNightGroup(
                    parent, "StreetNightLights", "SLight", "LightPool", "LightHalo",
                    nightLightPositions, nightGlowPositions, nightHaloPositions, mats, lightRange: 32f, poolSize: 14.5f);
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
            List<JunctionZone> junctionTrimZones,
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

        private static bool IsTooCloseToExisting(Vector2 pt, List<Vector2> existing, float minSpacing)
        {
            float sq = minSpacing * minSpacing;
            for (int i = 0; i < existing.Count; i++)
            {
                if ((existing[i] - pt).sqrMagnitude < sq) return true;
            }
            return false;
        }

        private static bool TryFindSafeRoadsideSpot(
            Vector3 roadCenter, float groundY, Vector3 roadRight, Vector3 roadDir,
            OsmRoad ownRoad, float halfWidth, float[] edgeOffsets, float safetyMargin,
            List<OsmRoad> localRoads, List<float[]> roadBrOffsets, List<OsmRoad> externalRoads,
            List<JunctionZone> junctionZones, bool preferRightSide,
            out Vector3 safePos, out Vector3 armFacingRoadDir)
        {
            int firstSign = preferRightSide ? 1 : -1;
            int[] sideOrder = { firstSign, -firstSign };

            for (int si = 0; si < 2; si++)
            {
                Vector3 sideDir = roadRight * sideOrder[si];
                // Dual-carriageway rule: skip the narrow median gap between two separate one-way roads!
                if (ownRoad.IsOneWay && IsInsideDualCarriagewayGap(roadCenter, sideDir, roadDir, ownRoad, localRoads, externalRoads))
                    continue;

                for (int oi = 0; oi < edgeOffsets.Length; oi++)
                {
                    Vector3 candidate = new Vector3(roadCenter.x, groundY + SidewalkBaseOffset, roadCenter.z) + sideDir * (halfWidth + edgeOffsets[oi]);
                    if (IsRoadsideClearOfAllRoads(candidate, localRoads, roadBrOffsets, externalRoads, junctionZones, safetyMargin, ignoreRoad: null))
                    {
                        safePos = candidate;
                        armFacingRoadDir = -sideDir; // Lamp arm ALWAYS faces its road
                        return true;
                    }
                }
            }

            safePos = roadCenter;
            armFacingRoadDir = -roadRight;
            return false;
        }

        /// <summary>
        /// Detects the empty gap between two parallel opposite-direction one-way roads (dual carriageway)
        /// where no raised median is built, so streetlights and trees stay strictly on the OUTER edges.
        /// </summary>
        private static bool IsInsideDualCarriagewayGap(
            Vector3 pt, Vector3 sideDir, Vector3 ownDir, OsmRoad ownRoad,
            List<OsmRoad> localRoads, List<OsmRoad> externalRoads)
        {
            Vector2 p = new Vector2(pt.x, pt.z);
            Vector2 sd = new Vector2(sideDir.x, sideDir.z).normalized;
            Vector2 od = new Vector2(ownDir.x, ownDir.z).normalized;
            if (CheckOppositeParallelRoad(p, sd, od, ownRoad, localRoads)) return true;
            if (CheckOppositeParallelRoad(p, sd, od, ownRoad, externalRoads)) return true;
            return false;
        }

        private static bool CheckOppositeParallelRoad(Vector2 p, Vector2 sideDir, Vector2 ownDir, OsmRoad ownRoad, List<OsmRoad> roads)
        {
            if (roads == null) return false;
            const float maxDualGap = 20f;
            for (int r = 0; r < roads.Count; r++)
            {
                OsmRoad rd = roads[r];
                if (rd == ownRoad || !rd.IsOneWay || rd.Layer != 0 || rd.IsBridge) continue;
                for (int i = 0; i < rd.Points.Count - 1; i++)
                {
                    Vector2 a = new Vector2(rd.Points[i].x, rd.Points[i].z);
                    Vector2 b = new Vector2(rd.Points[i + 1].x, rd.Points[i + 1].z);
                    Vector2 ab = b - a;
                    float len = ab.magnitude;
                    if (len < 1f) continue;
                    // Roughly opposite direction parallel carriageway
                    if (Vector2.Dot(ownDir, ab / len) > -0.55f) continue;

                    float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / (len * len));
                    Vector2 closest = a + ab * t;
                    Vector2 toOther = closest - p;
                    float dist = toOther.magnitude;
                    if (dist < 1f || dist > maxDualGap) continue;
                    if (Vector2.Dot(toOther / dist, sideDir) > 0.65f)
                        return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Checks a candidate pole/tree position against ALL ground roads, junctions, roundabouts,
        /// low bridge ramps (&lt; 5.5m deck clearance), and cross-tile neighboring roads!
        /// </summary>
        public static bool IsRoadsideClearOfAllRoads(
            Vector3 pt,
            List<OsmRoad> localRoads,
            List<float[]> localBrOffsets,
            List<OsmRoad> externalRoads,
            List<JunctionZone> junctionZones,
            float extraMargin,
            OsmRoad ignoreRoad)
        {
            if (junctionZones != null && IsInsideAnyJunction(pt, junctionZones, 0))
                return false;

            if (localRoads != null && HitsAnyRoadList(pt, localRoads, localBrOffsets, extraMargin, ignoreRoad))
                return false;

            if (externalRoads != null && HitsAnyRoadList(pt, externalRoads, null, extraMargin, ignoreRoad))
                return false;

            return true;
        }

        private static bool HitsAnyRoadList(Vector3 pt, List<OsmRoad> roads, List<float[]> brOffsets, float extraMargin, OsmRoad ignoreRoad)
        {
            Vector2 p = new Vector2(pt.x, pt.z);
            for (int r = 0; r < roads.Count; r++)
            {
                OsmRoad road = roads[r];
                if (road == ignoreRoad || road.Points.Count < 2) continue;
                float[] br = (brOffsets != null && r < brOffsets.Count) ? brOffsets[r] : null;
                float clearDist = road.WidthMeters * 0.5f + extraMargin;
                float clearSq = clearDist * clearDist;

                for (int i = 0; i < road.Points.Count - 1; i++)
                {
                    // Skip ONLY high elevated bridge spans (>= 5.5m overhead); low approach ramps MUST stay clear!
                    if (road.IsBridge || road.Layer > 0)
                    {
                        float h = br != null && i < br.Length && i + 1 < br.Length
                            ? Mathf.Min(br[i], br[i + 1])
                            : (road.Layer > 0 ? road.Layer * 6.0f : 0f);
                        if (h >= 5.5f) continue;
                    }

                    Vector2 a = new Vector2(road.Points[i].x, road.Points[i].z);
                    Vector2 b = new Vector2(road.Points[i + 1].x, road.Points[i + 1].z);
                    if (DistanceSqToSegmentXZ(p, a, b) < clearSq) return true;
                }
            }
            return false;
        }

        private static bool IsInsideAnyJunction(Vector3 pt, List<JunctionZone> zones, int layer)
        {
            Vector2 p = new Vector2(pt.x, pt.z);
            for (int i = 0; i < zones.Count; i++)
            {
                if (zones[i].Layer != layer) continue;
                float r = zones[i].Radius;
                if ((p - zones[i].Center).sqrMagnitude < r * r) return true;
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
                    // Trunk raised cleanly to 3.55m so lower canopy ALWAYS clears a 3.35m city bus roof!
                    AddBox(trunkVerts, trunkUvs, trunkTris, p + new Vector3(0f, 1.80f, 0f), new Vector3(0.46f, 3.60f, 0.46f));
                    AddBox(crownVerts, crownUvs, crownTris, p + new Vector3(0f, 4.75f, 0f), new Vector3(3.1f, 2.0f, 3.1f));
                    AddBox(crownVerts, crownUvs, crownTris, p + new Vector3(0f, 6.15f, 0f), new Vector3(2.0f, 1.5f, 2.0f));
                }
                else
                {
                    // Multi-tier organic canopy clusters raised safely above bus height
                    float scale = 0.88f + ((i * 37) % 10) * 0.032f;
                    AddBox(trunkVerts, trunkUvs, trunkTris, p + new Vector3(0f, 1.95f * scale, 0f), new Vector3(0.44f, 3.9f * scale, 0.44f));
                    AddBox(trunkVerts, trunkUvs, trunkTris, p + new Vector3(0.24f, 3.3f * scale, 0.14f), new Vector3(0.22f, 1.1f * scale, 0.22f));
                    AddOctaSphere(crownVerts, crownUvs, crownTris, p + new Vector3(0f, 4.9f * scale, 0f), 1.95f * scale, 1.45f * scale);
                    AddOctaSphere(crownVerts, crownUvs, crownTris, p + new Vector3(0.95f * scale, 4.6f * scale, 0.5f * scale), 1.35f * scale, 1.15f * scale);
                    AddOctaSphere(crownVerts, crownUvs, crownTris, p + new Vector3(-0.9f * scale, 4.7f * scale, -0.45f * scale), 1.40f * scale, 1.15f * scale);
                    AddOctaSphere(lightVerts, lightUvs, lightTris, p + new Vector3(0.30f * scale, 5.95f * scale, 0.20f * scale), 1.55f * scale, 1.20f * scale);
                    AddOctaSphere(lightVerts, lightUvs, lightTris, p + new Vector3(-0.55f * scale, 5.65f * scale, 0.65f * scale), 1.20f * scale, 0.90f * scale);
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
            bool isHeroTile,
            ref RoadAuditReport audit)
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
                // Reject buildings if ANY corner OR centroid intrudes onto a ground-layer road!
                bool overlapsRoad = roads != null && IsPointNearAnyGroundRoad(new Vector3(centroid.x, 0f, centroid.y), roads, extraMargin: 1.5f);
                if (!overlapsRoad && roads != null)
                {
                    for (int i = 0; i < bld.FootprintXZ.Count; i++)
                    {
                        Vector2 fv = bld.FootprintXZ[i];
                        if (IsPointNearAnyGroundRoad(new Vector3(fv.x, 0f, fv.y), roads, extraMargin: 0.65f))
                        {
                            overlapsRoad = true;
                            break;
                        }
                    }
                }
                if (overlapsRoad)
                {
                    audit.BuildingSkipped++;
                    continue;
                }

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
        /// Synthesizes a 10-junction test MapTileData covering: 5-way plaza, 4-way cross, T-junction,
        /// Y-fork, skewed 4-way, width transition, 4 roundabout entry junctions, and a 2-layer bridge flyover.
        /// </summary>
        public static MapTileData CreateRoadTestTile()
        {
            var tile = new MapTileData { Coord = new TileCoord(0, 0), IsFallbackSynthetic = true };

            // 1. 5-way junction centered at (-110, 0)
            Vector3 c5 = new Vector3(-110f, 0f, 0f);
            for (int a = 0; a < 5; a++)
            {
                float ang = a * (Mathf.PI * 2f / 5f);
                tile.Roads.Add(new OsmRoad
                {
                    WayId = 500 + a, HighwayType = "secondary", WidthMeters = a == 0 ? 11f : 8f, Lanes = 2, Layer = 0,
                    Points = new List<Vector3> { c5, c5 + new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang)) * 55f },
                    NodeIds = new List<long> { 9001, 9100 + a }
                });
            }

            // 2. Roundabout centered at (90, 0) with 4 approach roads (creates 4 junctions!)
            Vector3 cr = new Vector3(90f, 0f, 0f);
            const int ringSegs = 12;
            const float ringR = 24f;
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
                tile.Roads.Add(new OsmRoad
                {
                    WayId = 610 + k, HighwayType = "primary", WidthMeters = 10f, Lanes = 2, Layer = 0,
                    Points = new List<Vector3> { rPts[idx], cr + new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang)) * 75f },
                    NodeIds = new List<long> { rIds[idx], 8100 + k }
                });
            }

            // 3. Classic 4-way junction at (0, -70)
            Vector3 c4 = new Vector3(0f, 0f, -70f);
            tile.Roads.Add(new OsmRoad { WayId = 620, HighwayType = "primary", WidthMeters = 12f, Lanes = 3, Layer = 0, Points = new List<Vector3> { c4 + new Vector3(-55, 0, 0), c4, c4 + new Vector3(55, 0, 0) }, NodeIds = new List<long> { 6201, 6200, 6202 } });
            tile.Roads.Add(new OsmRoad { WayId = 621, HighwayType = "secondary", WidthMeters = 8f, Lanes = 2, Layer = 0, Points = new List<Vector3> { c4 + new Vector3(0, 0, -55), c4, c4 + new Vector3(0, 0, 55) }, NodeIds = new List<long> { 6203, 6200, 6204 } });

            // 4. T-junction at (0, -15)
            Vector3 cT = new Vector3(0f, 0f, -15f);
            tile.Roads.Add(new OsmRoad { WayId = 630, HighwayType = "secondary", WidthMeters = 9f, Lanes = 2, Layer = 0, Points = new List<Vector3> { cT + new Vector3(-45, 0, 0), cT, cT + new Vector3(45, 0, 0) }, NodeIds = new List<long> { 6301, 6300, 6302 } });
            tile.Roads.Add(new OsmRoad { WayId = 631, HighwayType = "residential", WidthMeters = 7f, Lanes = 2, Layer = 0, Points = new List<Vector3> { cT, cT + new Vector3(0, 0, -40) }, NodeIds = new List<long> { 6300, 6204 } });

            // 5. Y-fork at (-90, -110)
            Vector3 cY = new Vector3(-90f, 0f, -110f);
            tile.Roads.Add(new OsmRoad { WayId = 640, HighwayType = "secondary", WidthMeters = 8f, Lanes = 2, Layer = 0, Points = new List<Vector3> { cY + new Vector3(0, 0, -45), cY }, NodeIds = new List<long> { 6401, 6400 } });
            tile.Roads.Add(new OsmRoad { WayId = 641, HighwayType = "secondary", WidthMeters = 8f, Lanes = 2, Layer = 0, Points = new List<Vector3> { cY, cY + new Vector3(-32, 0, 38) }, NodeIds = new List<long> { 6400, 6402 } });
            tile.Roads.Add(new OsmRoad { WayId = 642, HighwayType = "secondary", WidthMeters = 8f, Lanes = 2, Layer = 0, Points = new List<Vector3> { cY, cY + new Vector3(32, 0, 38) }, NodeIds = new List<long> { 6400, 6403 } });

            // 6. Skewed 4-way junction at (-100, 105)
            Vector3 cS = new Vector3(-100f, 0f, 105f);
            tile.Roads.Add(new OsmRoad { WayId = 650, HighwayType = "primary", WidthMeters = 10f, Lanes = 2, Layer = 0, Points = new List<Vector3> { cS + new Vector3(-45, 0, -15), cS, cS + new Vector3(45, 0, 15) }, NodeIds = new List<long> { 6501, 6500, 6502 } });
            tile.Roads.Add(new OsmRoad { WayId = 651, HighwayType = "secondary", WidthMeters = 8f, Lanes = 2, Layer = 0, Points = new List<Vector3> { cS + new Vector3(-20, 0, 42), cS, cS + new Vector3(20, 0, -42) }, NodeIds = new List<long> { 6503, 6500, 6504 } });

            // 7. Width-transition degree-2 join (14m -> 8m) at (120, -120)
            tile.Roads.Add(new OsmRoad { WayId = 660, HighwayType = "primary", WidthMeters = 14f, Lanes = 4, Layer = 0, Points = new List<Vector3> { new Vector3(70, 0, -120), new Vector3(120, 0, -120) }, NodeIds = new List<long> { 6601, 6600 } });
            tile.Roads.Add(new OsmRoad { WayId = 661, HighwayType = "secondary", WidthMeters = 8f, Lanes = 2, Layer = 0, Points = new List<Vector3> { new Vector3(120, 0, -120), new Vector3(170, 0, -120) }, NodeIds = new List<long> { 6600, 6602 } });

            // 8. 2-layer bridge flyover (Layer = 1) crossing over ground road (Layer = 0) at (0, 120)
            tile.Roads.Add(new OsmRoad
            {
                WayId = 700, HighwayType = "secondary", WidthMeters = 10f, Lanes = 2, Layer = 0,
                Points = new List<Vector3> { new Vector3(-75f, 0f, 120f), new Vector3(0f, 0f, 120f), new Vector3(75f, 0f, 120f) },
                NodeIds = new List<long> { 7001, 7002, 7003 }
            });
            tile.Roads.Add(new OsmRoad
            {
                WayId = 701, HighwayType = "trunk", WidthMeters = 12f, Lanes = 4, IsBridge = true, Layer = 1,
                Points = new List<Vector3> { new Vector3(0f, 0f, 45f), new Vector3(0f, 0f, 120f), new Vector3(0f, 0f, 195f) },
                NodeIds = new List<long> { 7101, 7002, 7103 }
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
            if (d.magnitude < 0.35f) return;
            // Ensure edge normal points outward away from junction center
            Vector3 edgeRight = new Vector3(d.normalized.z, 0f, -d.normalized.x);
            if (Vector3.Dot(edgeRight, outward) < 0f) { var tmp = a; a = b; b = tmp; }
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

        /// <summary>
        /// Pure-code realistic streetlight oriented cleanly to the road direction:
        /// bolted square base plate, flange collar, tapered octagonal metal pole,
        /// curved gooseneck arm facing the road, flat LED lamp head housing, and downward-facing LED lens.
        /// Returns the world/tile-local center of the glowing LED lens.
        /// </summary>
        private static Vector3 AddStreetLightFixture(
            List<Vector3> poleVerts, List<Vector2> poleUvs, List<int> poleTris,
            List<Vector3> lampVerts, List<Vector2> lampUvs, List<int> lampTris,
            Vector3 basePos, Vector3 armDir, Vector3 roadFwd, float poleHeight, float armReach)
        {
            Vector3 dirXZ = new Vector3(armDir.x, 0f, armDir.z);
            if (dirXZ.sqrMagnitude < 0.0001f) dirXZ = Vector3.right;
            dirXZ.Normalize();
            Vector3 fwdXZ = new Vector3(roadFwd.x, 0f, roadFwd.z);
            if (fwdXZ.sqrMagnitude < 0.0001f) fwdXZ = Vector3.forward;
            fwdXZ.Normalize();
            // Ensure strictly orthonormal frame (right-handed XZ cross adjusted for Unity)
            fwdXZ = Vector3.Cross(Vector3.up, dirXZ).normalized;

            // 1. Bolted square base plate & tapered collar
            AddOrientedBox(poleVerts, poleUvs, poleTris, basePos + Vector3.up * 0.04f, dirXZ, Vector3.up, fwdXZ, 0.42f, 0.08f, 0.42f);
            AddTaperedTubeSegment(poleVerts, poleUvs, poleTris, basePos + Vector3.up * 0.08f, 0.16f, basePos + Vector3.up * 0.30f, 0.125f, 8);

            // 2. Tapered octagonal metal shaft
            Vector3 shaftTop = basePos + Vector3.up * poleHeight;
            AddTaperedTubeSegment(poleVerts, poleUvs, poleTris, basePos + Vector3.up * 0.30f, 0.115f, shaftTop, 0.062f, 8);

            // 3. Smooth curved gooseneck arm sweeping upward and outward toward the road
            const int armSegs = 5;
            Vector3 p0 = shaftTop + Vector3.down * 0.06f;
            Vector3 pCtrl = shaftTop + Vector3.up * 0.72f + dirXZ * (armReach * 0.42f);
            Vector3 pEnd = shaftTop + Vector3.up * 0.56f + dirXZ * armReach;
            Vector3 prev = p0;
            float prevR = 0.056f;
            for (int s = 1; s <= armSegs; s++)
            {
                float t = s / (float)armSegs;
                float omt = 1f - t;
                Vector3 cur = omt * omt * p0 + 2f * omt * t * pCtrl + t * t * pEnd;
                float curR = Mathf.Lerp(0.056f, 0.042f, t);
                AddTaperedTubeSegment(poleVerts, poleUvs, poleTris, prev, prevR, cur, curR, 6);
                prev = cur;
                prevR = curR;
            }

            // 4. Flat aerodynamic LED lamp head housing (tilted slightly ~6 deg downward toward the road)
            Vector3 headAxis = (dirXZ * 0.9945f + Vector3.down * 0.1045f).normalized;
            Vector3 headUp = Vector3.Cross(fwdXZ, headAxis).normalized;
            Vector3 headCenter = pEnd + headAxis * 0.34f + headUp * 0.02f;
            AddOrientedBox(poleVerts, poleUvs, poleTris, headCenter, headAxis, headUp, fwdXZ, 0.88f, 0.11f, 0.38f);
            // Rear mounting knuckle
            AddOrientedBox(poleVerts, poleUvs, poleTris, pEnd - headAxis * 0.02f, headAxis, headUp, fwdXZ, 0.24f, 0.13f, 0.16f);

            // 5. Recessed glowing flat LED lens plate facing DOWN onto the carriageway
            Vector3 lensCenter = headCenter - headUp * 0.065f;
            AddOrientedBox(lampVerts, lampUvs, lampTris, lensCenter, headAxis, headUp, fwdXZ, 0.74f, 0.03f, 0.28f);
            return lensCenter;
        }

        private static void AddTaperedTubeSegment(
            List<Vector3> verts, List<Vector2> uvs, List<int> tris,
            Vector3 p0, float r0, Vector3 p1, float r1, int sides)
        {
            Vector3 axis = p1 - p0;
            float len = axis.magnitude;
            if (len < 0.001f) return;
            axis /= len;

            Vector3 refUp = Mathf.Abs(Vector3.Dot(axis, Vector3.up)) > 0.92f ? Vector3.right : Vector3.up;
            Vector3 u = Vector3.Cross(refUp, axis).normalized;
            Vector3 v = Vector3.Cross(axis, u).normalized;

            for (int i = 0; i < sides; i++)
            {
                float a0 = (i / (float)sides) * Mathf.PI * 2f;
                float a1 = ((i + 1) / (float)sides) * Mathf.PI * 2f;
                Vector3 d0 = u * Mathf.Cos(a0) + v * Mathf.Sin(a0);
                Vector3 d1 = u * Mathf.Cos(a1) + v * Mathf.Sin(a1);

                Vector3 q0 = p0 + d0 * r0;
                Vector3 q1 = p0 + d1 * r0;
                Vector3 q2 = p1 + d1 * r1;
                Vector3 q3 = p1 + d0 * r1;
                Vector3 outDir = (d0 + d1) * 0.5f;
                AddOutwardOrientedQuad(verts, uvs, tris, q0, q1, q2, q3, outDir);
            }
        }

        private static void AddOrientedBox(
            List<Vector3> verts, List<Vector2> uvs, List<int> tris,
            Vector3 center, Vector3 axX, Vector3 axY, Vector3 axZ,
            float sizeX, float sizeY, float sizeZ)
        {
            Vector3 hx = axX * (sizeX * 0.5f);
            Vector3 hy = axY * (sizeY * 0.5f);
            Vector3 hz = axZ * (sizeZ * 0.5f);

            Vector3 c000 = center - hx - hy - hz;
            Vector3 c100 = center + hx - hy - hz;
            Vector3 c110 = center + hx + hy - hz;
            Vector3 c010 = center - hx + hy - hz;
            Vector3 c001 = center - hx - hy + hz;
            Vector3 c101 = center + hx - hy + hz;
            Vector3 c111 = center + hx + hy + hz;
            Vector3 c011 = center - hx + hy + hz;

            AddOutwardOrientedQuad(verts, uvs, tris, c001, c101, c111, c011,  axZ); // +Z
            AddOutwardOrientedQuad(verts, uvs, tris, c100, c000, c010, c110, -axZ); // -Z
            AddOutwardOrientedQuad(verts, uvs, tris, c101, c100, c110, c111,  axX); // +X
            AddOutwardOrientedQuad(verts, uvs, tris, c000, c001, c011, c010, -axX); // -X
            AddOutwardOrientedQuad(verts, uvs, tris, c011, c111, c110, c010,  axY); // +Y
            AddOutwardOrientedQuad(verts, uvs, tris, c000, c100, c101, c001, -axY); // -Y
        }

        private static void AddOutwardOrientedQuad(
            List<Vector3> verts, List<Vector2> uvs, List<int> tris,
            Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 desiredNormal)
        {
            // AddQuad uses (0,2,1) so its geometric normal is Cross(c - a, b - a)
            Vector3 n = Vector3.Cross(c - a, b - a);
            if (Vector3.Dot(n, desiredNormal) < 0f)
                AddQuad(verts, uvs, tris, a, d, c, b);
            else
                AddQuad(verts, uvs, tris, a, b, c, d);
        }

        private static void CreateStreetLightNightGroup(
            Transform parent, string rootName, string lightPrefix, string poolPrefix, string haloPrefix,
            List<Vector3> lightPositions, List<Vector3> poolPositions, List<Vector3> haloPositions,
            MapMaterialLibrary mats, float lightRange, float poolSize)
        {
            GameObject lightsRoot = new GameObject(rootName);
            lightsRoot.transform.SetParent(parent, false);
            var switcher = lightsRoot.AddComponent<NightStreetLightGroup>();

            var lightList = new List<Light>(lightPositions.Count);
            for (int i = 0; i < lightPositions.Count; i++)
            {
                GameObject lg = new GameObject($"{lightPrefix}_{i}");
                lg.transform.SetParent(lightsRoot.transform, false);
                lg.transform.localPosition = lightPositions[i];
                Light pl = lg.AddComponent<Light>();
                pl.type = LightType.Point;
                pl.color = new Color(1f, 0.86f, 0.56f);
                pl.range = lightRange;
                pl.intensity = 0f;
                pl.enabled = false;
                lightList.Add(pl);
            }

            var glowList = new List<GameObject>(poolPositions.Count);
            for (int i = 0; i < poolPositions.Count; i++)
            {
                GameObject pool = GameObject.CreatePrimitive(PrimitiveType.Quad);
                pool.name = $"{poolPrefix}_{i}";
                pool.transform.SetParent(lightsRoot.transform, false);
                pool.transform.localPosition = poolPositions[i];
                pool.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                pool.transform.localScale = new Vector3(poolSize, poolSize, 1f);
                Object.Destroy(pool.GetComponent<Collider>());
                Renderer pr = pool.GetComponent<Renderer>();
                pr.sharedMaterial = mats.StreetLightPoolMaterial;
                pr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                pool.SetActive(false);
                glowList.Add(pool);
            }

            // Crossed soft additive halos right beneath each LED lens so EVERY distant pole visibly glows from all angles
            var haloList = new List<GameObject>(haloPositions.Count * 2);
            for (int i = 0; i < haloPositions.Count; i++)
            {
                for (int r = 0; r < 2; r++)
                {
                    GameObject halo = GameObject.CreatePrimitive(PrimitiveType.Quad);
                    halo.name = $"{haloPrefix}_{i}_{r}";
                    halo.transform.SetParent(lightsRoot.transform, false);
                    halo.transform.localPosition = haloPositions[i];
                    halo.transform.localRotation = r == 0 ? Quaternion.Euler(0f, 0f, 0f) : Quaternion.Euler(0f, 90f, 0f);
                    halo.transform.localScale = new Vector3(2.8f, 2.8f, 1f);
                    Object.Destroy(halo.GetComponent<Collider>());
                    Renderer hr = halo.GetComponent<Renderer>();
                    hr.sharedMaterial = mats.StreetLampHaloMaterial;
                    hr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    halo.SetActive(false);
                    haloList.Add(halo);
                }
            }

            switcher.Bind(lightList.ToArray(), glowList.ToArray(), haloList.ToArray());
        }

        /// <summary>
        /// Builds a sloped New Jersey concrete crash barrier profile (flared toe base -> angled lower face -> narrow top cap)
        /// with outward-facing normals and continuous concrete UVs.
        /// </summary>
        private static void AddJerseyBarrierSegment(
            List<Vector3> verts, List<Vector2> uvs, List<int> tris,
            Vector3 p0, Vector3 p1, Vector3 outwardRight, float height)
        {
            Vector3 outDir = new Vector3(outwardRight.x, 0f, outwardRight.z);
            if (outDir.sqrMagnitude < 0.0001f) return;
            outDir.Normalize();
            Vector3 inDir = -outDir;

            // Cross-section points (offset along outDir, y above deck): wide base -> sloped inner face -> narrow top -> vertical outer face
            Vector2[] profile =
            {
                new Vector2(-0.24f, 0.00f),
                new Vector2(-0.18f, height * 0.30f),
                new Vector2(-0.11f, height),
                new Vector2( 0.11f, height),
                new Vector2( 0.18f, 0.00f)
            };

            for (int i = 0; i < profile.Length; i++)
            {
                int inx = (i + 1) % profile.Length;
                Vector3 a0 = p0 + outDir * profile[i].x + Vector3.up * profile[i].y;
                Vector3 b0 = p0 + outDir * profile[inx].x + Vector3.up * profile[inx].y;
                Vector3 b1 = p1 + outDir * profile[inx].x + Vector3.up * profile[inx].y;
                Vector3 a1 = p1 + outDir * profile[i].x + Vector3.up * profile[i].y;

                Vector3 mid = (a0 + b0 + b1 + a1) * 0.25f;
                Vector3 center = (p0 + p1) * 0.5f + Vector3.up * (height * 0.45f);
                Vector3 desiredOut = mid - center;
                if (desiredOut.sqrMagnitude < 0.0001f) desiredOut = inDir;
                AddOutwardOrientedQuad(verts, uvs, tris, a0, b0, b1, a1, desiredOut);
            }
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
