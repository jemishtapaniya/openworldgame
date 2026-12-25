using System.Collections.Generic;
using UnityEngine;

namespace BusGame.Vehicle
{
    /// <summary>
    /// Pure-code procedural mesh &amp; texture builders for smooth, rounded, non-blocky vehicles
    /// (zero downloaded models). Shared foundation for the City Bus first, then Cars, Autos, Bikes, and Trucks.
    /// </summary>
    public static class BusMeshPrimitives
    {
        /// <summary>
        /// Generates a smooth 2D rounded-rectangle cross-section in (x, y) centered at (0, cy).
        /// </summary>
        public static Vector2[] RoundedRectProfile(float width, float height, float cornerRadius, float centerY, int cornerSteps = 4)
        {
            float hw = width * 0.5f;
            float hh = height * 0.5f;
            float r = Mathf.Min(cornerRadius, Mathf.Min(hw, hh) * 0.95f);
            var pts = new List<Vector2>(cornerSteps * 4 + 4);

            Vector2[] centers =
            {
                new Vector2( hw - r, centerY + hh - r), // top-right
                new Vector2(-hw + r, centerY + hh - r), // top-left
                new Vector2(-hw + r, centerY - hh + r), // bottom-left
                new Vector2( hw - r, centerY - hh + r)  // bottom-right
            };
            float[] startAngles = { 0f, 90f, 180f, 270f };

            for (int c = 0; c < 4; c++)
            {
                for (int s = 0; s <= cornerSteps; s++)
                {
                    float a = (startAngles[c] + (90f * s / cornerSteps)) * Mathf.Deg2Rad;
                    pts.Add(centers[c] + new Vector2(Mathf.Cos(a) * r, Mathf.Sin(a) * r));
                }
            }
            return pts.ToArray();
        }

        /// <summary>
        /// Lofts a sequence of closed 2D cross-section rings along Z to build a smooth rounded bus body,
        /// roof crown, tapered nose/tail, AC pod, or bumper shell with outward-facing normals.
        /// </summary>
        public static Mesh CreateLoftedBody(string name, Vector2[][] rings, float[] zCoords, bool capFront = true, bool capBack = true)
        {
            int ringCount = rings.Length;
            int segs = rings[0].Length;

            var verts = new List<Vector3>(ringCount * segs + 2);
            var uvs = new List<Vector2>(ringCount * segs + 2);
            var tris = new List<int>();

            float zMin = zCoords[0];
            float zSpan = Mathf.Max(0.01f, zCoords[ringCount - 1] - zMin);

            for (int ri = 0; ri < ringCount; ri++)
            {
                float z = zCoords[ri];
                float v = (z - zMin) / zSpan;
                for (int si = 0; si < segs; si++)
                {
                    verts.Add(new Vector3(rings[ri][si].x, rings[ri][si].y, z));
                    uvs.Add(new Vector2(si / (float)segs, v));
                }
            }

            // Connect adjacent rings (outward normals for CCW profile sweeping toward +Z)
            for (int ri = 0; ri < ringCount - 1; ri++)
            {
                int aBase = ri * segs;
                int bBase = (ri + 1) * segs;
                for (int si = 0; si < segs; si++)
                {
                    int sn = (si + 1) % segs;
                    int a0 = aBase + si;
                    int a1 = aBase + sn;
                    int b0 = bBase + si;
                    int b1 = bBase + sn;

                    tris.Add(a0); tris.Add(a1); tris.Add(b0);
                    tris.Add(a1); tris.Add(b1); tris.Add(b0);
                }
            }

            if (capBack)
            {
                Vector3 c = Vector3.zero;
                for (int si = 0; si < segs; si++) c += verts[si];
                c /= segs;
                int cIdx = verts.Count;
                verts.Add(c);
                uvs.Add(new Vector2(0.5f, 0.5f));
                for (int si = 0; si < segs; si++)
                {
                    int sn = (si + 1) % segs;
                    tris.Add(cIdx); tris.Add(sn); tris.Add(si);
                }
            }

            if (capFront)
            {
                int fBase = (ringCount - 1) * segs;
                Vector3 c = Vector3.zero;
                for (int si = 0; si < segs; si++) c += verts[fBase + si];
                c /= segs;
                int cIdx = verts.Count;
                verts.Add(c);
                uvs.Add(new Vector2(0.5f, 0.5f));
                for (int si = 0; si < segs; si++)
                {
                    int sn = (si + 1) % segs;
                    tris.Add(cIdx); tris.Add(fBase + si); tris.Add(fBase + sn);
                }
            }

            var mesh = new Mesh { name = name };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>
        /// Extrudes a smooth 2D side silhouette (z, y) across X width with optional chamfered edge rings.
        /// </summary>
        public static Mesh CreateSideProfileShell(string name, Vector2[] profileZY, float widthX, float bevel = 0.08f)
        {
            int n = profileZY.Length;
            float hx = widthX * 0.5f;
            float innerX = Mathf.Max(0.01f, hx - bevel);

            Vector2 center = Vector2.zero;
            for (int i = 0; i < n; i++) center += profileZY[i];
            center /= n;

            // 4 X-rings: left inner, left outer, right outer, right inner (chamfers sharp box edges!)
            float[] xPos = { -hx, -innerX, innerX, hx };
            float[] shrink = { bevel, 0f, 0f, bevel };

            var verts = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();

            for (int ri = 0; ri < 4; ri++)
            {
                for (int i = 0; i < n; i++)
                {
                    Vector2 dir = profileZY[i] - center;
                    float len = dir.magnitude;
                    Vector2 pt = (shrink[ri] > 0f && len > 0.1f) ? profileZY[i] - (dir / len) * shrink[ri] : profileZY[i];
                    verts.Add(new Vector3(xPos[ri], pt.y, pt.x));
                    uvs.Add(new Vector2(pt.x * 0.12f, pt.y * 0.25f));
                }
            }

            for (int ri = 0; ri < 3; ri++)
            {
                int aB = ri * n;
                int bB = (ri + 1) * n;
                for (int i = 0; i < n; i++)
                {
                    int inx = (i + 1) % n;
                    tris.Add(aB + i); tris.Add(bB + inx); tris.Add(aB + inx);
                    tris.Add(aB + i); tris.Add(bB + i); tris.Add(bB + inx);
                }
            }

            // Left cap
            int lc = verts.Count;
            verts.Add(new Vector3(-hx, center.y, center.x));
            uvs.Add(new Vector2(0.5f, 0.5f));
            for (int i = 0; i < n; i++)
            {
                int inx = (i + 1) % n;
                tris.Add(lc); tris.Add(i); tris.Add(inx);
            }

            // Right cap
            int rb = 3 * n;
            int rc = verts.Count;
            verts.Add(new Vector3(hx, center.y, center.x));
            uvs.Add(new Vector2(0.5f, 0.5f));
            for (int i = 0; i < n; i++)
            {
                int inx = (i + 1) % n;
                tris.Add(rc); tris.Add(rb + inx); tris.Add(rb + i);
            }

            var mesh = new Mesh { name = name };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>
        /// Builds a smooth curved panoramic windscreen or rear glass panel sweeping across X with subtle Z bow.
        /// </summary>
        public static Mesh CreateCurvedGlassPanel(string name, float width, float height, float zCurveBulge, float topTiltDeg, int segsX = 12)
        {
            var verts = new List<Vector3>((segsX + 1) * 2);
            var uvs = new List<Vector2>((segsX + 1) * 2);
            var tris = new List<int>(segsX * 6);

            float tiltZ = Mathf.Tan(topTiltDeg * Mathf.Deg2Rad) * height;
            float hh = height * 0.5f;

            for (int i = 0; i <= segsX; i++)
            {
                float t = i / (float)segsX;
                float u = t * 2f - 1f; // -1..1
                float x = u * width * 0.5f;
                float zBow = (1f - u * u) * zCurveBulge;

                verts.Add(new Vector3(x, -hh, zBow));
                uvs.Add(new Vector2(t, 0f));
                verts.Add(new Vector3(x,  hh, zBow - tiltZ));
                uvs.Add(new Vector2(t, 1f));
            }

            for (int i = 0; i < segsX; i++)
            {
                int v0 = i * 2;
                tris.Add(v0); tris.Add(v0 + 1); tris.Add(v0 + 2);
                tris.Add(v0 + 1); tris.Add(v0 + 3); tris.Add(v0 + 2);
            }

            var mesh = new Mesh { name = name };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>
        /// Builds a smooth rounded wheel arch flare curving over a wheel opening.
        /// </summary>
        public static Mesh CreateWheelArchFlare(string name, float radius, float thickness, float depthX, int segs = 14)
        {
            var verts = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();
            float rOut = radius + thickness;

            for (int i = 0; i <= segs; i++)
            {
                float a = (i / (float)segs) * Mathf.PI;
                float cz = Mathf.Cos(a);
                float sy = Mathf.Sin(a);

                verts.Add(new Vector3(-depthX * 0.5f, sy * radius, cz * radius));
                verts.Add(new Vector3(-depthX * 0.5f, sy * rOut,   cz * rOut));
                verts.Add(new Vector3( depthX * 0.5f, sy * rOut,   cz * rOut));
                verts.Add(new Vector3( depthX * 0.5f, sy * radius, cz * radius));

                float u = i / (float)segs;
                uvs.Add(new Vector2(u, 0f)); uvs.Add(new Vector2(u, 1f));
                uvs.Add(new Vector2(u, 1f)); uvs.Add(new Vector2(u, 0f));
            }

            for (int i = 0; i < segs; i++)
            {
                int aB = i * 4;
                int bB = (i + 1) * 4;
                for (int k = 0; k < 4; k++)
                {
                    int kn = (k + 1) % 4;
                    tris.Add(aB + k); tris.Add(bB + kn); tris.Add(aB + kn);
                    tris.Add(aB + k); tris.Add(bB + k); tris.Add(bB + kn);
                }
            }

            var mesh = new Mesh { name = name };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>
        /// Revolves a 2D tire or deep-dish alloy rim profile around the X axis for genuinely round wheels.
        /// </summary>
        public static Mesh CreateLathedWheel(string name, Vector2[] profileXR, int radialSegs = 24)
        {
            int pLen = profileXR.Length;
            var verts = new List<Vector3>(pLen * radialSegs);
            var uvs = new List<Vector2>(pLen * radialSegs);
            var tris = new List<int>();

            for (int ri = 0; ri < radialSegs; ri++)
            {
                float ang = (ri / (float)radialSegs) * Mathf.PI * 2f;
                float c = Mathf.Cos(ang);
                float s = Mathf.Sin(ang);
                float u = ri / (float)radialSegs;

                for (int pi = 0; pi < pLen; pi++)
                {
                    float x = profileXR[pi].x;
                    float rad = profileXR[pi].y;
                    verts.Add(new Vector3(x, c * rad, s * rad));
                    uvs.Add(new Vector2(u, pi / (float)(pLen - 1)));
                }
            }

            for (int ri = 0; ri < radialSegs; ri++)
            {
                int rn = (ri + 1) % radialSegs;
                int aB = ri * pLen;
                int bB = rn * pLen;
                for (int pi = 0; pi < pLen - 1; pi++)
                {
                    tris.Add(aB + pi); tris.Add(bB + pi + 1); tris.Add(aB + pi + 1);
                    tris.Add(aB + pi); tris.Add(bB + pi); tris.Add(bB + pi + 1);
                }
            }

            var mesh = new Mesh { name = name };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>
        /// Builds a smooth tubular torus ring in the XY plane (for realistic round steering wheels!).
        /// </summary>
        public static Mesh CreateTorusRing(string name, float majorRadius, float tubeRadius, int majorSegs = 28, int tubeSegs = 10)
        {
            var verts = new List<Vector3>(majorSegs * tubeSegs);
            var uvs = new List<Vector2>(majorSegs * tubeSegs);
            var tris = new List<int>();

            for (int i = 0; i < majorSegs; i++)
            {
                float u = (i / (float)majorSegs) * Mathf.PI * 2f;
                float cu = Mathf.Cos(u);
                float su = Mathf.Sin(u);
                for (int j = 0; j < tubeSegs; j++)
                {
                    float v = (j / (float)tubeSegs) * Mathf.PI * 2f;
                    float cv = Mathf.Cos(v);
                    float sv = Mathf.Sin(v);
                    float r = majorRadius + tubeRadius * cv;
                    verts.Add(new Vector3(r * cu, r * su, tubeRadius * sv));
                    uvs.Add(new Vector2(i / (float)majorSegs, j / (float)tubeSegs));
                }
            }

            for (int i = 0; i < majorSegs; i++)
            {
                int inx = (i + 1) % majorSegs;
                for (int j = 0; j < tubeSegs; j++)
                {
                    int jnx = (j + 1) % tubeSegs;
                    int a = i * tubeSegs + j;
                    int b = inx * tubeSegs + j;
                    int c = inx * tubeSegs + jnx;
                    int d = i * tubeSegs + jnx;
                    tris.Add(a); tris.Add(c); tris.Add(b);
                    tris.Add(a); tris.Add(d); tris.Add(c);
                }
            }

            var mesh = new Mesh { name = name };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>
        /// Builds a crisp procedural Indian transit number plate texture (white plate, IND blue band, bold border).
        /// </summary>
        public static Texture2D CreateNumberPlateTexture()
        {
            const int w = 256, h = 64;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            var px = new Color[w * h];

            Color plate = new Color(0.95f, 0.94f, 0.90f, 1f);
            Color indBlue = new Color(0.08f, 0.28f, 0.72f, 1f);
            Color border = new Color(0.10f, 0.11f, 0.13f, 1f);

            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    bool isBorder = x < 4 || x >= w - 4 || y < 4 || y >= h - 4;
                    if (isBorder) px[y * w + x] = border;
                    else if (x < 34) px[y * w + x] = indBlue;
                    else px[y * w + x] = plate;
                }
            }

            // Crisp block-drawn registration characters "DL 1P 4821"
            int[] xs = { 46, 68, 98, 120, 150, 174, 198, 222 };
            for (int i = 0; i < xs.Length; i++)
            {
                int bx = xs[i];
                for (int y = 16; y <= 48; y++)
                {
                    for (int x = bx; x <= bx + 14; x++)
                    {
                        bool draw = (x < bx + 4 || x > bx + 10 || y < 20 || y > 44 || (i % 2 == 0 && y >= 30 && y <= 34));
                        if (i == 2 || i == 7) draw = (x >= bx + 5 && x <= bx + 9); // '1'
                        if (draw && x < w - 6) px[y * w + x] = border;
                    }
                }
            }

            tex.SetPixels(px);
            tex.Apply();
            return tex;
        }

        /// <summary>
        /// Builds a crisp circular analog dashboard gauge dial (speedometer or RPM tachometer).
        /// </summary>
        public static Texture2D CreateGaugeDialTexture(bool isRpm)
        {
            const int s = 128;
            var tex = new Texture2D(s, s, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            var px = new Color[s * s];
            float c = s * 0.5f;

            for (int y = 0; y < s; y++)
            {
                for (int x = 0; x < s; x++)
                {
                    float dx = x - c;
                    float dy = y - c;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);

                    if (d > 60f) px[y * s + x] = Color.clear;
                    else if (d > 54f) px[y * s + x] = new Color(0.68f, 0.72f, 0.78f, 1f); // Chrome bezel
                    else if (d > 48f) px[y * s + x] = new Color(0.06f, 0.08f, 0.11f, 1f);
                    else
                    {
                        float ang = Mathf.Atan2(dy, dx) * Mathf.Rad2Deg; // -180..180
                        bool inSweep = !(ang > -135f && ang < -45f);
                        bool redZone = isRpm && ang > -45f && ang < 25f;
                        if (d > 40f && d < 47f && redZone)
                            px[y * s + x] = new Color(0.95f, 0.18f, 0.12f, 1f);
                        else if (d > 38f && d < 47f && inSweep && (Mathf.Abs((ang + 360f) % 27f) < 2.2f))
                            px[y * s + x] = new Color(0.94f, 0.96f, 0.98f, 1f);
                        else
                            px[y * s + x] = new Color(0.09f, 0.12f, 0.16f, 1f);
                    }
                }
            }

            tex.SetPixels(px);
            tex.Apply();
            return tex;
        }
    }
}
