using UnityEngine;
using UnityEngine.UI;

namespace VectorHUD.Rendering
{
    /// <summary>
    /// Zero-GC analytical vertex-alpha anti-aliasing primitives for Unity ScreenSpaceOverlay uGUI.
    /// Produces crisp 4x-8x MSAA-equivalent edges without RenderTextures, custom shaders, or per-frame allocations:
    /// - Exact optical-weight conservation across thick (width > aa) and subpixel thin (width <= aa) strokes.
    /// - Continuous miter-joined polylines (zero joint notches, zero double-alpha beads on translucent curves).
    /// - 3-band AA rings/arcs (inner feather + core + outer feather) and smooth AA filled disks & triangles.
    /// </summary>
    public static class VectorAA
    {
        /// <summary>
        /// Computes the local-space feather width equivalent to ~1.15 physical screen pixels,
        /// automatically adapting when widgets are scaled up or down via WidgetFrame.Scale.
        /// </summary>
        public static float GetAaWidth(MaskableGraphic g, float pixelFactor = 1.15f)
        {
            float s = g != null ? Mathf.Abs(g.rectTransform.lossyScale.x) : 1f;
            float px = s > 0.05f ? (1f / s) : 1f;
            return Mathf.Clamp(px * pixelFactor, 0.25f, 3.0f);
        }

        /// <summary>
        /// Draws an isolated anti-aliased line segment with 4-sided linear alpha feathering (both sides + both caps).
        /// </summary>
        public static void AddLine(VertexHelper vh, Vector2 a, Vector2 b, float width, Color col, float aa)
        {
            if (col.a <= 0.001f || width <= 0.001f) return;
            Vector2 delta = b - a;
            float len = delta.magnitude;
            if (len < 0.001f) return;

            Vector2 dir = delta / len;
            Vector2 n = new Vector2(-dir.y, dir.x);

            float halfAa = aa * 0.5f;
            float capIn = Mathf.Min(len * 0.5f, halfAa);
            Vector2 aIn  = a + dir * capIn;
            Vector2 bIn  = b - dir * capIn;
            Vector2 aOut = a - dir * halfAa;
            Vector2 bOut = b + dir * halfAa;

            int idx = vh.currentVertCount;

            if (width > aa)
            {
                float halfCore = (width - aa) * 0.5f;
                float halfOuter = (width + aa) * 0.5f;
                Color32 c = col;
                Color32 c0 = new Color32(c.r, c.g, c.b, 0);

                // Inner solid core (0..3)
                vh.AddVert(new Vector3(aIn.x - n.x * halfCore, aIn.y - n.y * halfCore, 0f), c, Vector2.zero);
                vh.AddVert(new Vector3(aIn.x + n.x * halfCore, aIn.y + n.y * halfCore, 0f), c, Vector2.zero);
                vh.AddVert(new Vector3(bIn.x + n.x * halfCore, bIn.y + n.y * halfCore, 0f), c, Vector2.zero);
                vh.AddVert(new Vector3(bIn.x - n.x * halfCore, bIn.y - n.y * halfCore, 0f), c, Vector2.zero);

                // Outer zero-alpha fringe (4..7)
                vh.AddVert(new Vector3(aOut.x - n.x * halfOuter, aOut.y - n.y * halfOuter, 0f), c0, Vector2.zero);
                vh.AddVert(new Vector3(aOut.x + n.x * halfOuter, aOut.y + n.y * halfOuter, 0f), c0, Vector2.zero);
                vh.AddVert(new Vector3(bOut.x + n.x * halfOuter, bOut.y + n.y * halfOuter, 0f), c0, Vector2.zero);
                vh.AddVert(new Vector3(bOut.x - n.x * halfOuter, bOut.y - n.y * halfOuter, 0f), c0, Vector2.zero);

                // Core
                vh.AddTriangle(idx + 0, idx + 1, idx + 2);
                vh.AddTriangle(idx + 0, idx + 2, idx + 3);
                // Start cap
                vh.AddTriangle(idx + 4, idx + 5, idx + 1);
                vh.AddTriangle(idx + 4, idx + 1, idx + 0);
                // +n side
                vh.AddTriangle(idx + 1, idx + 5, idx + 6);
                vh.AddTriangle(idx + 1, idx + 6, idx + 2);
                // End cap
                vh.AddTriangle(idx + 2, idx + 6, idx + 7);
                vh.AddTriangle(idx + 2, idx + 7, idx + 3);
                // -n side
                vh.AddTriangle(idx + 3, idx + 7, idx + 4);
                vh.AddTriangle(idx + 3, idx + 4, idx + 0);
            }
            else
            {
                // Thin subpixel tent profile: preserves exact optical weight (width * col.a) with zero rotational shimmer
                Color colPeak = new Color(col.r, col.g, col.b, col.a * Mathf.Clamp01(width / aa));
                Color32 c = colPeak;
                Color32 c0 = new Color32(c.r, c.g, c.b, 0);

                // Center spine (0..1)
                vh.AddVert(new Vector3(aIn.x, aIn.y, 0f), c, Vector2.zero);
                vh.AddVert(new Vector3(bIn.x, bIn.y, 0f), c, Vector2.zero);

                // Outer zero-alpha hull (2..5)
                vh.AddVert(new Vector3(aOut.x - n.x * aa, aOut.y - n.y * aa, 0f), c0, Vector2.zero);
                vh.AddVert(new Vector3(aOut.x + n.x * aa, aOut.y + n.y * aa, 0f), c0, Vector2.zero);
                vh.AddVert(new Vector3(bOut.x + n.x * aa, bOut.y + n.y * aa, 0f), c0, Vector2.zero);
                vh.AddVert(new Vector3(bOut.x - n.x * aa, bOut.y - n.y * aa, 0f), c0, Vector2.zero);

                vh.AddTriangle(idx + 2, idx + 3, idx + 0);
                vh.AddTriangle(idx + 0, idx + 3, idx + 4);
                vh.AddTriangle(idx + 0, idx + 4, idx + 1);
                vh.AddTriangle(idx + 1, idx + 4, idx + 5);
                vh.AddTriangle(idx + 1, idx + 5, idx + 2);
                vh.AddTriangle(idx + 1, idx + 2, idx + 0);
            }
        }

        /// <summary>
        /// Draws a continuous miter-joined anti-aliased polyline with zero heap allocations.
        /// Eliminates joint notches and double-alpha overlap beads on translucent curves.
        /// </summary>
        public static void AddPolyline(
            VertexHelper vh, Vector2[] pts, int count, float width, Color col, float aa,
            bool closed = false, bool featherEnds = true)
        {
            if (pts == null || col.a <= 0.001f || width <= 0.001f) return;
            if (closed)
            {
                while (count > 2 && (pts[count - 1] - pts[0]).sqrMagnitude < 1e-4f)
                    count--;
            }
            if (count < 2) return;
            if (count == 2 && !closed && featherEnds)
            {
                AddLine(vh, pts[0], pts[1], width, col, aa);
                return;
            }

            bool thick = width > aa;
            float halfCore = thick ? (width - aa) * 0.5f : 0f;
            float halfOuter = thick ? (width + aa) * 0.5f : aa;

            Color32 c = thick
                ? (Color32)col
                : (Color32)new Color(col.r, col.g, col.b, col.a * Mathf.Clamp01(width / aa));
            Color32 c0 = new Color32(c.r, c.g, c.b, 0);

            int baseIdx = vh.currentVertCount;
            Vector2 firstDir = Vector2.right;
            Vector2 lastDir = Vector2.right;
            Vector2 firstNorm = Vector2.up;
            Vector2 lastNorm = Vector2.up;
            bool hasFirstCap = false;
            bool hasLastCap = false;

            for (int i = 0; i < count; i++)
            {
                Vector2 p = pts[i];
                bool hasPrev = closed || i > 0;
                bool hasNext = closed || i < count - 1;

                Vector2 nPrev = Vector2.zero;
                Vector2 nNext = Vector2.zero;
                bool okPrev = false;
                bool okNext = false;

                if (hasPrev)
                {
                    int ip = i == 0 ? count - 1 : i - 1;
                    okPrev = TrySegNormal(pts[ip], p, out Vector2 dPrev, out nPrev);
                    if (okPrev && i == count - 1)
                    {
                        lastDir = dPrev;
                        lastNorm = nPrev;
                        hasLastCap = true;
                    }
                }
                if (hasNext)
                {
                    int inx = i == count - 1 ? 0 : i + 1;
                    okNext = TrySegNormal(p, pts[inx], out Vector2 dNext, out nNext);
                    if (okNext && i == 0)
                    {
                        firstDir = dNext;
                        firstNorm = nNext;
                        hasFirstCap = true;
                    }
                }

                Vector2 miter;
                if (okPrev && okNext)
                    miter = ComputeMiter(nPrev, nNext, 2.2f);
                else if (okNext)
                    miter = nNext;
                else if (okPrev)
                    miter = nPrev;
                else
                    miter = Vector2.up;

                if (thick)
                {
                    vh.AddVert(new Vector3(p.x - miter.x * halfOuter, p.y - miter.y * halfOuter, 0f), c0, Vector2.zero);
                    vh.AddVert(new Vector3(p.x - miter.x * halfCore,  p.y - miter.y * halfCore,  0f), c,  Vector2.zero);
                    vh.AddVert(new Vector3(p.x + miter.x * halfCore,  p.y + miter.y * halfCore,  0f), c,  Vector2.zero);
                    vh.AddVert(new Vector3(p.x + miter.x * halfOuter, p.y + miter.y * halfOuter, 0f), c0, Vector2.zero);
                }
                else
                {
                    vh.AddVert(new Vector3(p.x - miter.x * halfOuter, p.y - miter.y * halfOuter, 0f), c0, Vector2.zero);
                    vh.AddVert(new Vector3(p.x,                       p.y,                       0f), c,  Vector2.zero);
                    vh.AddVert(new Vector3(p.x + miter.x * halfOuter, p.y + miter.y * halfOuter, 0f), c0, Vector2.zero);
                }
            }

            int segCount = closed ? count : count - 1;
            int stride = thick ? 4 : 3;

            for (int i = 0; i < segCount; i++)
            {
                int i0 = baseIdx + i * stride;
                int j0 = baseIdx + ((i + 1) % count) * stride;

                if (thick)
                {
                    // Left feather (0..1)
                    vh.AddTriangle(i0 + 0, i0 + 1, j0 + 1);
                    vh.AddTriangle(i0 + 0, j0 + 1, j0 + 0);
                    // Solid core (1..2)
                    vh.AddTriangle(i0 + 1, i0 + 2, j0 + 2);
                    vh.AddTriangle(i0 + 1, j0 + 2, j0 + 1);
                    // Right feather (2..3)
                    vh.AddTriangle(i0 + 2, i0 + 3, j0 + 3);
                    vh.AddTriangle(i0 + 2, j0 + 3, j0 + 2);
                }
                else
                {
                    vh.AddTriangle(i0 + 0, i0 + 1, j0 + 1);
                    vh.AddTriangle(i0 + 0, j0 + 1, j0 + 0);
                    vh.AddTriangle(i0 + 1, i0 + 2, j0 + 2);
                    vh.AddTriangle(i0 + 1, j0 + 2, j0 + 1);
                }
            }

            if (!closed && featherEnds)
            {
                int lastIdx = baseIdx + (count - 1) * stride;
                Vector2 p0 = pts[0];
                Vector2 pL = pts[count - 1];

                if (thick)
                {
                    if (hasFirstCap)
                    {
                        int sCap = vh.currentVertCount;
                        Vector2 sBase = p0 - firstDir * aa;
                        vh.AddVert(new Vector3(sBase.x - firstNorm.x * halfOuter, sBase.y - firstNorm.y * halfOuter, 0f), c0, Vector2.zero);
                        vh.AddVert(new Vector3(sBase.x + firstNorm.x * halfOuter, sBase.y + firstNorm.y * halfOuter, 0f), c0, Vector2.zero);
                        vh.AddTriangle(baseIdx + 0, sCap + 0, baseIdx + 1);
                        vh.AddTriangle(baseIdx + 1, sCap + 0, sCap + 1);
                        vh.AddTriangle(baseIdx + 1, sCap + 1, baseIdx + 2);
                        vh.AddTriangle(baseIdx + 2, sCap + 1, baseIdx + 3);
                    }

                    if (hasLastCap)
                    {
                        int eCap = vh.currentVertCount;
                        Vector2 eBase = pL + lastDir * aa;
                        vh.AddVert(new Vector3(eBase.x - lastNorm.x * halfOuter, eBase.y - lastNorm.y * halfOuter, 0f), c0, Vector2.zero);
                        vh.AddVert(new Vector3(eBase.x + lastNorm.x * halfOuter, eBase.y + lastNorm.y * halfOuter, 0f), c0, Vector2.zero);
                        vh.AddTriangle(lastIdx + 0, lastIdx + 1, eCap + 0);
                        vh.AddTriangle(lastIdx + 1, lastIdx + 2, eCap + 1);
                        vh.AddTriangle(lastIdx + 1, eCap + 1, eCap + 0);
                        vh.AddTriangle(lastIdx + 2, lastIdx + 3, eCap + 1);
                    }
                }
                else
                {
                    if (hasFirstCap)
                    {
                        int sCap = vh.currentVertCount;
                        Vector2 sTip = p0 - firstDir * aa;
                        vh.AddVert(new Vector3(sTip.x, sTip.y, 0f), c0, Vector2.zero);
                        vh.AddTriangle(baseIdx + 0, sCap, baseIdx + 1);
                        vh.AddTriangle(baseIdx + 1, sCap, baseIdx + 2);
                    }

                    if (hasLastCap)
                    {
                        int eCap = vh.currentVertCount;
                        Vector2 eTip = pL + lastDir * aa;
                        vh.AddVert(new Vector3(eTip.x, eTip.y, 0f), c0, Vector2.zero);
                        vh.AddTriangle(lastIdx + 0, lastIdx + 1, eCap);
                        vh.AddTriangle(lastIdx + 1, lastIdx + 2, eCap);
                    }
                }
            }
        }

        /// <summary>
        /// Draws a smooth anti-aliased filled circle (solid interior + 1px radial alpha feather).
        /// </summary>
        public static void AddCircleFilled(VertexHelper vh, Vector2 c, float radius, int segs, Color col, float aa)
        {
            if (radius <= 0.01f || segs < 3 || col.a <= 0.001f) return;

            float halfAa = aa * 0.5f;
            float rIn = radius - halfAa;
            float rOut = radius + halfAa;

            Color32 c32 = col;
            Color32 c0 = new Color32(c32.r, c32.g, c32.b, 0);
            int bi = vh.currentVertCount;
            float step = (Mathf.PI * 2f) / segs;

            if (rIn > 0.05f)
            {
                // Center vertex (bi) + ring pairs (inner solid, outer zero-alpha)
                vh.AddVert(new Vector3(c.x, c.y, 0f), c32, Vector2.zero);
                for (int i = 0; i < segs; i++)
                {
                    float a = i * step;
                    float ca = Mathf.Cos(a), sa = Mathf.Sin(a);
                    vh.AddVert(new Vector3(c.x + ca * rIn,  c.y + sa * rIn,  0f), c32, Vector2.zero);
                    vh.AddVert(new Vector3(c.x + ca * rOut, c.y + sa * rOut, 0f), c0,  Vector2.zero);
                }
                for (int i = 0; i < segs; i++)
                {
                    int iIn  = bi + 1 + i * 2;
                    int iOut = iIn + 1;
                    int nIn  = bi + 1 + ((i + 1) % segs) * 2;
                    int nOut = nIn + 1;
                    vh.AddTriangle(bi, iIn, nIn);
                    vh.AddTriangle(iIn, iOut, nOut);
                    vh.AddTriangle(iIn, nOut, nIn);
                }
            }
            else
            {
                // Tiny subpixel dot: center peak fading smoothly to rOut
                float scale = Mathf.Clamp01(radius / Mathf.Max(0.01f, halfAa));
                Color32 cPeak = new Color(col.r, col.g, col.b, col.a * scale);
                vh.AddVert(new Vector3(c.x, c.y, 0f), cPeak, Vector2.zero);
                for (int i = 0; i < segs; i++)
                {
                    float a = i * step;
                    vh.AddVert(new Vector3(c.x + Mathf.Cos(a) * rOut, c.y + Mathf.Sin(a) * rOut, 0f), c0, Vector2.zero);
                }
                for (int i = 0; i < segs; i++)
                    vh.AddTriangle(bi, bi + 1 + i, bi + 1 + ((i + 1) % segs));
            }
        }

        /// <summary>
        /// Draws a smooth anti-aliased circular outline using 3-band inner-feather + core + outer-feather
        /// (or 2-band weight-preserving tent when width <= aa).
        /// </summary>
        public static void AddCircleOutline(VertexHelper vh, Vector2 c, float radius, int segs, float width, Color col, float aa)
        {
            if (radius <= 0.01f || segs < 3 || width <= 0.001f || col.a <= 0.001f) return;

            bool thick = width > aa;
            int bi = vh.currentVertCount;
            float step = (Mathf.PI * 2f) / segs;

            if (thick)
            {
                float halfCore = (width - aa) * 0.5f;
                float halfOuter = (width + aa) * 0.5f;
                float r0 = Mathf.Max(0f, radius - halfOuter);
                float r1 = Mathf.Max(0f, radius - halfCore);
                float r2 = radius + halfCore;
                float r3 = radius + halfOuter;

                Color32 c32 = col;
                Color32 c0 = new Color32(c32.r, c32.g, c32.b, 0);

                for (int i = 0; i < segs; i++)
                {
                    float a = i * step;
                    float ca = Mathf.Cos(a), sa = Mathf.Sin(a);
                    vh.AddVert(new Vector3(c.x + ca * r0, c.y + sa * r0, 0f), c0,  Vector2.zero);
                    vh.AddVert(new Vector3(c.x + ca * r1, c.y + sa * r1, 0f), c32, Vector2.zero);
                    vh.AddVert(new Vector3(c.x + ca * r2, c.y + sa * r2, 0f), c32, Vector2.zero);
                    vh.AddVert(new Vector3(c.x + ca * r3, c.y + sa * r3, 0f), c0,  Vector2.zero);
                }

                for (int i = 0; i < segs; i++)
                {
                    int i0 = bi + i * 4;
                    int j0 = bi + ((i + 1) % segs) * 4;
                    vh.AddTriangle(i0 + 0, i0 + 1, j0 + 1);
                    vh.AddTriangle(i0 + 0, j0 + 1, j0 + 0);
                    vh.AddTriangle(i0 + 1, i0 + 2, j0 + 2);
                    vh.AddTriangle(i0 + 1, j0 + 2, j0 + 1);
                    vh.AddTriangle(i0 + 2, i0 + 3, j0 + 3);
                    vh.AddTriangle(i0 + 2, j0 + 3, j0 + 2);
                }
            }
            else
            {
                float r0 = Mathf.Max(0f, radius - aa);
                float r1 = radius;
                float r2 = radius + aa;

                Color32 c32 = new Color(col.r, col.g, col.b, col.a * Mathf.Clamp01(width / aa));
                Color32 c0 = new Color32(c32.r, c32.g, c32.b, 0);

                for (int i = 0; i < segs; i++)
                {
                    float a = i * step;
                    float ca = Mathf.Cos(a), sa = Mathf.Sin(a);
                    vh.AddVert(new Vector3(c.x + ca * r0, c.y + sa * r0, 0f), c0,  Vector2.zero);
                    vh.AddVert(new Vector3(c.x + ca * r1, c.y + sa * r1, 0f), c32, Vector2.zero);
                    vh.AddVert(new Vector3(c.x + ca * r2, c.y + sa * r2, 0f), c0,  Vector2.zero);
                }

                for (int i = 0; i < segs; i++)
                {
                    int i0 = bi + i * 3;
                    int j0 = bi + ((i + 1) % segs) * 3;
                    vh.AddTriangle(i0 + 0, i0 + 1, j0 + 1);
                    vh.AddTriangle(i0 + 0, j0 + 1, j0 + 0);
                    vh.AddTriangle(i0 + 1, i0 + 2, j0 + 2);
                    vh.AddTriangle(i0 + 1, j0 + 2, j0 + 1);
                }
            }
        }

        /// <summary>
        /// Draws a smooth anti-aliased open circular arc with exact radial normals and feathered end caps.
        /// </summary>
        public static void AddArc(
            VertexHelper vh, Vector2 c, float radius, float startDeg, float endDeg,
            int segs, float width, Color col, float aa)
        {
            if (radius <= 0.01f || segs < 1 || width <= 0.001f || col.a <= 0.001f) return;
            float span = endDeg - startDeg;
            if (Mathf.Abs(span) >= 359.9f)
            {
                AddCircleOutline(vh, c, radius, segs, width, col, aa);
                return;
            }

            bool thick = width > aa;
            float halfCore = thick ? (width - aa) * 0.5f : 0f;
            float halfOuter = thick ? (width + aa) * 0.5f : aa;
            float r0 = Mathf.Max(0f, radius - halfOuter);
            float r1 = thick ? Mathf.Max(0f, radius - halfCore) : radius;
            float r2 = thick ? radius + halfCore : radius + halfOuter;
            float r3 = radius + halfOuter;

            Color32 c32 = thick
                ? (Color32)col
                : (Color32)new Color(col.r, col.g, col.b, col.a * Mathf.Clamp01(width / aa));
            Color32 c0 = new Color32(c32.r, c32.g, c32.b, 0);

            int bi = vh.currentVertCount;
            float step = (span * Mathf.Deg2Rad) / segs;
            float aStart = startDeg * Mathf.Deg2Rad;
            int stride = thick ? 4 : 3;

            for (int i = 0; i <= segs; i++)
            {
                float a = aStart + i * step;
                float ca = Mathf.Cos(a), sa = Mathf.Sin(a);
                if (thick)
                {
                    vh.AddVert(new Vector3(c.x + ca * r0, c.y + sa * r0, 0f), c0,  Vector2.zero);
                    vh.AddVert(new Vector3(c.x + ca * r1, c.y + sa * r1, 0f), c32, Vector2.zero);
                    vh.AddVert(new Vector3(c.x + ca * r2, c.y + sa * r2, 0f), c32, Vector2.zero);
                    vh.AddVert(new Vector3(c.x + ca * r3, c.y + sa * r3, 0f), c0,  Vector2.zero);
                }
                else
                {
                    vh.AddVert(new Vector3(c.x + ca * r0, c.y + sa * r0, 0f), c0,  Vector2.zero);
                    vh.AddVert(new Vector3(c.x + ca * r1, c.y + sa * r1, 0f), c32, Vector2.zero);
                    vh.AddVert(new Vector3(c.x + ca * r2, c.y + sa * r2, 0f), c0,  Vector2.zero);
                }
            }

            for (int i = 0; i < segs; i++)
            {
                int i0 = bi + i * stride;
                int j0 = i0 + stride;
                vh.AddTriangle(i0 + 0, i0 + 1, j0 + 1);
                vh.AddTriangle(i0 + 0, j0 + 1, j0 + 0);
                vh.AddTriangle(i0 + 1, i0 + 2, j0 + 2);
                vh.AddTriangle(i0 + 1, j0 + 2, j0 + 1);
                if (thick)
                {
                    vh.AddTriangle(i0 + 2, i0 + 3, j0 + 3);
                    vh.AddTriangle(i0 + 2, j0 + 3, j0 + 2);
                }
            }

            // End-cap feathers along exact arc tangents
            float sign = span >= 0f ? 1f : -1f;
            float aEnd = aStart + segs * step;
            Vector2 d0 = new Vector2(Mathf.Cos(aStart), Mathf.Sin(aStart));
            Vector2 t0 = new Vector2(-d0.y, d0.x) * sign;
            Vector2 dE = new Vector2(Mathf.Cos(aEnd), Mathf.Sin(aEnd));
            Vector2 tE = new Vector2(-dE.y, dE.x) * sign;
            int lastIdx = bi + segs * stride;

            if (thick)
            {
                int sCap = vh.currentVertCount;
                Vector2 sOff = -t0 * aa;
                vh.AddVert(new Vector3(c.x + d0.x * r0 + sOff.x, c.y + d0.y * r0 + sOff.y, 0f), c0, Vector2.zero);
                vh.AddVert(new Vector3(c.x + d0.x * r3 + sOff.x, c.y + d0.y * r3 + sOff.y, 0f), c0, Vector2.zero);
                vh.AddTriangle(bi + 0, sCap + 0, bi + 1);
                vh.AddTriangle(bi + 1, sCap + 0, sCap + 1);
                vh.AddTriangle(bi + 1, sCap + 1, bi + 2);
                vh.AddTriangle(bi + 2, sCap + 1, bi + 3);

                int eCap = vh.currentVertCount;
                Vector2 eOff = tE * aa;
                vh.AddVert(new Vector3(c.x + dE.x * r0 + eOff.x, c.y + dE.y * r0 + eOff.y, 0f), c0, Vector2.zero);
                vh.AddVert(new Vector3(c.x + dE.x * r3 + eOff.x, c.y + dE.y * r3 + eOff.y, 0f), c0, Vector2.zero);
                vh.AddTriangle(lastIdx + 0, lastIdx + 1, eCap + 0);
                vh.AddTriangle(lastIdx + 1, lastIdx + 2, eCap + 1);
                vh.AddTriangle(lastIdx + 1, eCap + 1, eCap + 0);
                vh.AddTriangle(lastIdx + 2, lastIdx + 3, eCap + 1);
            }
            else
            {
                int sCap = vh.currentVertCount;
                Vector2 sTip = c + d0 * radius - t0 * aa;
                vh.AddVert(new Vector3(sTip.x, sTip.y, 0f), c0, Vector2.zero);
                vh.AddTriangle(bi + 0, sCap, bi + 1);
                vh.AddTriangle(bi + 1, sCap, bi + 2);

                int eCap = vh.currentVertCount;
                Vector2 eTip = c + dE * radius + tE * aa;
                vh.AddVert(new Vector3(eTip.x, eTip.y, 0f), c0, Vector2.zero);
                vh.AddTriangle(lastIdx + 0, lastIdx + 1, eCap);
                vh.AddTriangle(lastIdx + 1, lastIdx + 2, eCap);
            }
        }

        /// <summary>
        /// Draws a smooth anti-aliased filled triangle with 1px outward alpha fringe on all 3 edges.
        /// </summary>
        public static void AddTriangleFilled(VertexHelper vh, Vector2 a, Vector2 b, Vector2 c, Color col, float aa)
        {
            if (col.a <= 0.001f) return;

            // Ensure CCW winding so outward edge normals are consistently (dy, -dx)
            float area2 = (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);
            if (Mathf.Abs(area2) < 1e-4f) return;
            if (area2 < 0f)
            {
                Vector2 tmp = b;
                b = c;
                c = tmp;
            }

            Vector2 ab = b - a;
            Vector2 bc = c - b;
            Vector2 ca = a - c;
            float lAB = ab.magnitude, lBC = bc.magnitude, lCA = ca.magnitude;
            if (lAB < 1e-4f || lBC < 1e-4f || lCA < 1e-4f) return;

            // Outward unit normals for CCW triangle
            Vector2 nAB = new Vector2(ab.y / lAB, -ab.x / lAB);
            Vector2 nBC = new Vector2(bc.y / lBC, -bc.x / lBC);
            Vector2 nCA = new Vector2(ca.y / lCA, -ca.x / lCA);

            Vector2 mA = ComputeMiter(nCA, nAB, 2.2f);
            Vector2 mB = ComputeMiter(nAB, nBC, 2.2f);
            Vector2 mC = ComputeMiter(nBC, nCA, 2.2f);

            float inset = aa * 0.40f;
            float outset = aa * 0.60f;
            Vector2 aIn = a - mA * inset;
            Vector2 bIn = b - mB * inset;
            Vector2 cIn = c - mC * inset;

            // If triangle is too tiny to inset without inverting, keep original core and feather outward
            float inArea2 = (bIn.x - aIn.x) * (cIn.y - aIn.y) - (bIn.y - aIn.y) * (cIn.x - aIn.x);
            if (inArea2 <= 0.05f)
            {
                aIn = a; bIn = b; cIn = c;
                outset = aa;
            }

            Vector2 aOut = a + mA * outset;
            Vector2 bOut = b + mB * outset;
            Vector2 cOut = c + mC * outset;

            Color32 c32 = col;
            Color32 c0 = new Color32(c32.r, c32.g, c32.b, 0);
            int bi = vh.currentVertCount;

            // Inner core (0..2)
            vh.AddVert(new Vector3(aIn.x, aIn.y, 0f), c32, Vector2.zero);
            vh.AddVert(new Vector3(bIn.x, bIn.y, 0f), c32, Vector2.zero);
            vh.AddVert(new Vector3(cIn.x, cIn.y, 0f), c32, Vector2.zero);
            // Outer zero-alpha (3..5)
            vh.AddVert(new Vector3(aOut.x, aOut.y, 0f), c0, Vector2.zero);
            vh.AddVert(new Vector3(bOut.x, bOut.y, 0f), c0, Vector2.zero);
            vh.AddVert(new Vector3(cOut.x, cOut.y, 0f), c0, Vector2.zero);

            // Core triangle
            vh.AddTriangle(bi + 0, bi + 1, bi + 2);
            // 3 edge fringes
            vh.AddTriangle(bi + 0, bi + 3, bi + 4);
            vh.AddTriangle(bi + 0, bi + 4, bi + 1);
            vh.AddTriangle(bi + 1, bi + 4, bi + 5);
            vh.AddTriangle(bi + 1, bi + 5, bi + 2);
            vh.AddTriangle(bi + 2, bi + 5, bi + 3);
            vh.AddTriangle(bi + 2, bi + 3, bi + 0);
        }

        private static bool TrySegNormal(Vector2 a, Vector2 b, out Vector2 dir, out Vector2 normal)
        {
            Vector2 d = b - a;
            float lenSq = d.sqrMagnitude;
            if (lenSq < 1e-8f)
            {
                dir = Vector2.right;
                normal = Vector2.up;
                return false;
            }
            float inv = 1f / Mathf.Sqrt(lenSq);
            dir = d * inv;
            normal = new Vector2(-dir.y, dir.x);
            return true;
        }

        private static Vector2 ComputeMiter(Vector2 nPrev, Vector2 nNext, float maxScale)
        {
            float denom = 1f + Vector2.Dot(nPrev, nNext);
            Vector2 sum = nPrev + nNext;
            if (denom < 0.20f)
            {
                float sq = sum.sqrMagnitude;
                return sq > 1e-6f ? sum * (maxScale / Mathf.Sqrt(sq)) : nNext;
            }
            Vector2 m = sum / denom;
            float mSq = m.sqrMagnitude;
            if (mSq > maxScale * maxScale)
                m *= maxScale / Mathf.Sqrt(mSq);
            return m;
        }
    }
}
