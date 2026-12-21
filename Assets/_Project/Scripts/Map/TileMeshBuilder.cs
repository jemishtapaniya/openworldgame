using System.Collections.Generic;
using UnityEngine;

namespace BusGame.Map
{
    /// <summary>
    /// Converts parsed OSM data + Elevation grids into optimized batched meshes for a 500m tile:
    /// ground terrain, asphalt roads, sidewalks, extruded buildings with LODs, water, parks, and trees.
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

            BuildGroundMesh(root.transform, tile.Coord, elevation, tileSizeMeters, materials.GroundMaterial);
            BuildRoadsMesh(root.transform, tile.Roads, elevationService, tileSizeMeters, materials.RoadMaterial, materials.SidewalkMaterial);
            BuildStreetFurniture(root.transform, tile.Roads, elevationService, tileSizeMeters, materials);
            BuildAreasMesh(root.transform, tile.Areas, tile.Roads, elevationService, tileSizeMeters, materials);
            BuildBuildingsBatched(root.transform, tile.Buildings, tile.Roads, elevationService, tileSizeMeters, materials);

            return root;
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

        private static void BuildRoadsMesh(
            Transform parent,
            List<OsmRoad> roads,
            ElevationService elev,
            float tileSize,
            Material roadMat,
            Material sidewalkMat)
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

            for (int r = 0; r < roads.Count; r++)
            {
                OsmRoad road = roads[r];
                if (road.Points.Count < 2) continue;

                float halfW = road.WidthMeters * 0.5f;
                float swHalfW = halfW + 1.8f; // 1.8m sidewalk apron on each side
                float distAccum = 0f;

                int baseRoadIdx = roadVerts.Count;
                int baseSwIdx = swVerts.Count;

                for (int i = 0; i < road.Points.Count; i++)
                {
                    Vector3 p = road.Points[i];
                    float y = elev.SampleHeight(p.x, p.z, tileSize);

                    Vector3 tangent;
                    if (i == 0) tangent = road.Points[1] - p;
                    else if (i == road.Points.Count - 1) tangent = p - road.Points[i - 1];
                    else tangent = road.Points[i + 1] - road.Points[i - 1];

                    tangent.y = 0f;
                    if (tangent.sqrMagnitude < 1e-5f) tangent = Vector3.forward;
                    tangent.Normalize();

                    Vector3 right = new Vector3(tangent.z, 0f, -tangent.x);

                    if (i > 0) distAccum += Vector3.Distance(road.Points[i - 1], p);
                    float v = distAccum * 0.12f;

                    // Asphalt ribbon raised cleanly above ground so terrain never pokes through
                    roadVerts.Add(new Vector3(p.x, y + 0.16f, p.z) - right * halfW);
                    roadVerts.Add(new Vector3(p.x, y + 0.16f, p.z) + right * halfW);
                    roadUvs.Add(new Vector2(0f, v));
                    roadUvs.Add(new Vector2(1f, v));

                    // Sidewalk apron slightly below asphalt surface so road stays crisp
                    swVerts.Add(new Vector3(p.x, y + 0.08f, p.z) - right * swHalfW);
                    swVerts.Add(new Vector3(p.x, y + 0.08f, p.z) + right * swHalfW);
                    swUvs.Add(new Vector2(0f, v));
                    swUvs.Add(new Vector2(1f, v));

                    if (i > 0)
                    {
                        int ri = baseRoadIdx + (i - 1) * 2;
                        roadTris.Add(ri); roadTris.Add(ri + 2); roadTris.Add(ri + 1);
                        roadTris.Add(ri + 1); roadTris.Add(ri + 2); roadTris.Add(ri + 3);

                        int si = baseSwIdx + (i - 1) * 2;
                        swTris.Add(si); swTris.Add(si + 2); swTris.Add(si + 1);
                        swTris.Add(si + 1); swTris.Add(si + 2); swTris.Add(si + 3);

                        // Raised concrete roadside curbs aligned precisely with the road tangent
                        Vector3 prevPt = road.Points[i - 1];
                        float prevY = elev.SampleHeight(prevPt.x, prevPt.z, tileSize);
                        AddAlignedCurb(curbVerts, curbUvs, curbTris, new Vector3(prevPt.x, prevY, prevPt.z), new Vector3(p.x, y, p.z), right, -(halfW + 0.06f), -0.24f);
                        AddAlignedCurb(curbVerts, curbUvs, curbTris, new Vector3(prevPt.x, prevY, prevPt.z), new Vector3(p.x, y, p.z), right,  (halfW + 0.06f),  0.24f);
                    }
                }
            }

            CreateBatchedMeshObject(parent, "Roads", roadVerts, roadUvs, roadTris, roadMat, addCollider: true);
            CreateBatchedMeshObject(parent, "Sidewalks", swVerts, swUvs, swTris, sidewalkMat, addCollider: true);
            if (curbVerts.Count > 0)
                CreateBatchedMeshObject(parent, "RoadCurbs", curbVerts, curbUvs, curbTris, sidewalkMat, addCollider: false);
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
                float yOffset = area.IsWater ? -0.02f : 0.02f;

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

                // Scatter a few low-poly trees inside parks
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
                        // NEVER place park trees on or touching any road
                        if (roads == null || !IsPointNearAnyRoad(tp, roads, extraMargin: 2.8f))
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
            const int maxPointLightsPerTile = 12;

            for (int r = 0; r < roads.Count; r++)
            {
                OsmRoad road = roads[r];
                if (road.Points.Count < 2 || road.WidthMeters < 6.5f) continue;

                float sideOffset = road.WidthMeters * 0.5f + 2.3f;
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
                    if (segLen < 4f) continue;

                    Vector3 dir = seg / segLen;
                    Vector3 right = new Vector3(dir.z, 0f, -dir.x);

                    while (nextLamp < distAccum + segLen)
                    {
                        float t = (nextLamp - distAccum) / segLen;
                        Vector3 p = Vector3.Lerp(a, b, t);
                        float y = elev.SampleHeight(p.x, p.z, tileSize);
                        Vector3 poleBase = new Vector3(p.x, y, p.z) + right * sideOffset;
                        // Skip any streetlight that would land inside an intersecting road (generous clearance)
                        if (!IsPointNearAnyRoad(poleBase, roads, extraMargin: 1.9f))
                        {
                            AddBox(poleVerts, poleUvs, poleTris, poleBase + new Vector3(0f, 3.2f, 0f), new Vector3(0.20f, 6.4f, 0.20f));
                            Vector3 armCenter = poleBase + new Vector3(0f, 6.3f, 0f) - right * 1.15f;
                            AddBox(poleVerts, poleUvs, poleTris, armCenter, new Vector3(2.3f, 0.16f, 0.20f));
                            Vector3 lampPos = armCenter - right * 0.85f + new Vector3(0f, -0.14f, 0f);
                            AddBox(lampVerts, lampUvs, lampTris, lampPos, new Vector3(0.65f, 0.16f, 0.34f));
                            if (road.WidthMeters >= 8f && nightLightPositions.Count < maxPointLightsPerTile && ((int)nextLamp % 76 == 18))
                            {
                                nightLightPositions.Add(lampPos + new Vector3(0f, -0.35f, 0f));
                            }
                        }
                        nextLamp += 38f;
                    }

                    if (road.WidthMeters >= 8f)
                    {
                        while (nextTree < distAccum + segLen)
                        {
                            float t = (nextTree - distAccum) / segLen;
                            Vector3 p = Vector3.Lerp(a, b, t);
                            float y = elev.SampleHeight(p.x, p.z, tileSize);
                            Vector3 treePos = new Vector3(p.x, y, p.z) - right * (sideOffset + 1.8f);
                            if (!IsPointNearAnyRoad(treePos, roads, extraMargin: 2.8f))
                                roadsideTrees.Add(treePos);
                            nextTree += 46f;
                        }
                    }

                    distAccum += segLen;
                }
            }

            if (poleVerts.Count > 0)
                CreateBatchedMeshObject(parent, "StreetLightPoles", poleVerts, poleUvs, poleTris, mats.StreetPoleMaterial, addCollider: true);
            if (lampVerts.Count > 0)
                CreateBatchedMeshObject(parent, "StreetLightLamps", lampVerts, lampUvs, lampTris, mats.StreetLampMaterial, addCollider: false);
            if (nightLightPositions.Count > 0)
            {
                GameObject lightsRoot = new GameObject("StreetNightLights");
                lightsRoot.transform.SetParent(parent, false);
                var switcher = lightsRoot.AddComponent<NightStreetLightGroup>();
                var list = new List<Light>(nightLightPositions.Count);
                for (int i = 0; i < nightLightPositions.Count; i++)
                {
                    GameObject lg = new GameObject($"SLight_{i}");
                    lg.transform.SetParent(lightsRoot.transform, false);
                    lg.transform.localPosition = nightLightPositions[i];
                    Light pl = lg.AddComponent<Light>();
                    pl.type = LightType.Point;
                    pl.color = new Color(1f, 0.86f, 0.60f);
                    pl.range = 24f;
                    pl.intensity = 3.6f;
                    pl.enabled = false;
                    list.Add(pl);
                }
                switcher.Bind(list.ToArray());
            }
            if (roadsideTrees.Count > 0)
                BuildBatchedTrees(parent, roadsideTrees, mats, "Roadside");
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
                // Two-tier fuller leafy canopy
                AddBox(crownVerts, crownUvs, crownTris, p + new Vector3(0f, 3.85f, 0f), new Vector3(3.4f, 2.2f, 3.4f));
                AddBox(crownVerts, crownUvs, crownTris, p + new Vector3(0f, 5.35f, 0f), new Vector3(2.2f, 1.6f, 2.2f));
            }

            CreateBatchedMeshObject(parent, $"{prefix}TreeTrunks", trunkVerts, trunkUvs, trunkTris, mats.TreeTrunkMaterial, addCollider: true);
            CreateBatchedMeshObject(parent, $"{prefix}TreeFoliage", crownVerts, crownUvs, crownTris, mats.TreeFoliageMaterial, addCollider: false);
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

        private static float DistanceSqToSegmentXZ(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float lenSq = ab.sqrMagnitude;
            if (lenSq < 1e-4f) return (p - a).sqrMagnitude;
            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / lenSq);
            Vector2 closest = a + ab * t;
            return (p - closest).sqrMagnitude;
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

            var roofVerts = new List<Vector3>();
            var roofUvs = new List<Vector2>();
            var roofTris = new List<int>();

            for (int b = 0; b < buildings.Count; b++)
            {
                OsmBuilding bld = buildings[b];
                if (bld.FootprintXZ.Count < 3) continue;

                EnsureCounterClockwise(bld.FootprintXZ);
                int variant = Mathf.Clamp(bld.ColorVariant, 0, variantCount - 1);

                // Base terrain elevation at building centroid; skip if building overlaps a road corridor
                Vector2 centroid = Vector2.zero;
                for (int i = 0; i < bld.FootprintXZ.Count; i++) centroid += bld.FootprintXZ[i];
                centroid /= bld.FootprintXZ.Count;
                if (roads != null && IsPointNearAnyRoad(new Vector3(centroid.x, 0f, centroid.y), roads, extraMargin: 0.4f))
                    continue;
                float baseY = elev.SampleHeight(centroid.x, centroid.y, tileSize) - 0.5f;
                float topY = baseY + bld.HeightMeters + 0.5f;

                var wv = wallVerts[variant];
                var wu = wallUvs[variant];
                var wt = wallTris[variant];

                int n = bld.FootprintXZ.Count;
                for (int i = 0; i < n; i++)
                {
                    Vector2 a = bld.FootprintXZ[i];
                    Vector2 c = bld.FootprintXZ[(i + 1) % n];
                    float edgeLen = Vector2.Distance(a, c);
                    float uScale = Mathf.Max(1f, Mathf.Round(edgeLen / 5f));
                    float vScale = Mathf.Max(1f, Mathf.Round(bld.HeightMeters / 3.2f));

                    int vi = wv.Count;
                    wv.Add(new Vector3(a.x, baseY, a.y));
                    wv.Add(new Vector3(c.x, baseY, c.y));
                    wv.Add(new Vector3(c.x, topY, c.y));
                    wv.Add(new Vector3(a.x, topY, a.y));

                    wu.Add(new Vector2(0f, 0f));
                    wu.Add(new Vector2(uScale, 0f));
                    wu.Add(new Vector2(uScale, vScale));
                    wu.Add(new Vector2(0f, vScale));

                    wt.Add(vi); wt.Add(vi + 1); wt.Add(vi + 2);
                    wt.Add(vi); wt.Add(vi + 2); wt.Add(vi + 3);
                }

                // Roof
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
                if (batchGo != null)
                    renderers.Add(batchGo.GetComponent<Renderer>());
            }

            if (roofVerts.Count > 0)
            {
                GameObject roofGo = CreateBatchedMeshObject(
                    buildingsRoot.transform,
                    "BuildingRoofs",
                    roofVerts, roofUvs, roofTris,
                    mats.RoofMaterial,
                    addCollider: false);
                if (roofGo != null)
                    renderers.Add(roofGo.GetComponent<Renderer>());
            }

            if (renderers.Count > 0)
            {
                LODGroup lod = buildingsRoot.AddComponent<LODGroup>();
                lod.SetLODs(new[]
                {
                    new LOD(0.03f, renderers.ToArray())
                });
                lod.RecalculateBounds();
            }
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

        private static void AddAlignedCurb(
            List<Vector3> verts, List<Vector2> uvs, List<int> tris,
            Vector3 p0, Vector3 p1, Vector3 right, float innerOffset, float width)
        {
            const float curbH = 0.14f;
            Vector3 in0 = p0 + right * innerOffset;
            Vector3 in1 = p1 + right * innerOffset;
            Vector3 out0 = in0 + right * width;
            Vector3 out1 = in1 + right * width;

            // Top face
            int v = verts.Count;
            verts.Add(in0 + Vector3.up * curbH);
            verts.Add(out0 + Vector3.up * curbH);
            verts.Add(out1 + Vector3.up * curbH);
            verts.Add(in1 + Vector3.up * curbH);
            uvs.Add(new Vector2(0, 0)); uvs.Add(new Vector2(1, 0)); uvs.Add(new Vector2(1, 1)); uvs.Add(new Vector2(0, 1));
            tris.Add(v); tris.Add(v + 2); tris.Add(v + 1);
            tris.Add(v); tris.Add(v + 3); tris.Add(v + 2);

            // Inner vertical face facing asphalt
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
                0, 3, 2, 1, // Back
                5, 6, 7, 4, // Front
                4, 7, 3, 0, // Left
                1, 2, 6, 5, // Right
                3, 7, 6, 2  // Top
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

        /// <summary>
        /// Ear-clipping triangulation returning triangles wound upward (+Y normal) for XZ polygons.
        /// </summary>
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
