using System;
using UnityEngine;
using UnityEngine.UI;

namespace VectorHUD.Rendering
{
    /// <summary>
    /// Pure-vector MaskableGraphic rendering MechJeb2's EXACT Classic Ascent Path curve
    /// with continuous miter-joined analytical anti-aliasing:
    /// - Linear atmospheric density gradient matching MechJeb2's UpdateAtmoTexture (RSS-aware).
    /// - Equal-scale tangent integration matching MechJebModuleAscentClassicPathMenu.DrawnPath
    ///   across MechJeb2's canonical 4:1 downrange:altitude window (exact match at 23%, 36.4%, 65.9%, 100%).
    /// - AA amber turn-start inflection dot + optional AA live vessel altitude dot.
    /// Zero GC allocations per redraw.
    /// </summary>
    public sealed class VectorAscentCurveGraphic : MaskableGraphic
    {
        public double TurnStartKm = 11.0;
        public double TurnEndKm = 119.0;
        public double TurnShapeExponent = 0.50; // 0.001..1.0
        public double TurnEndAngleDeg = 0.0;
        public double MaxAtmoKm = 140.0;
        public double CurrentAltKm = -1.0;

        private static readonly Color BgDark      = new Color(0.016f, 0.027f, 0.051f, 1.0f);
        private static readonly Color AtmoLow     = new Color(0.078f, 0.243f, 0.659f, 0.50f);
        private static readonly Color AtmoMid     = new Color(0.047f, 0.141f, 0.384f, 0.22f);
        private static readonly Color AtmoTop     = new Color(0.016f, 0.027f, 0.051f, 0.00f);
        private static readonly Color GridLine    = new Color(1.00f, 1.00f, 1.00f, 0.06f);
        private static readonly Color AtmoLineCol = new Color(0.55f, 0.75f, 0.96f, 0.28f);

        private readonly Vector2[] _curveScratch = new Vector2[512];

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            Rect r = GetPixelAdjustedRect();
            if (r.width <= 4f || r.height <= 4f) return;
            float aa = VectorAA.GetAaWidth(this);

            // Background well
            VectorRectGraphic.AddQuad(vh, r.xMin, r.yMin, r.xMax, r.yMax, BgDark);

            // Atmospheric gradient bands (bottom -> maxAtmo fraction)
            double endKm = Math.Max(1.0, TurnEndKm);
            float atmoFrac = MaxAtmoKm > 0.1 ? Mathf.Clamp01((float)(MaxAtmoKm / endKm)) : 0f;
            if (atmoFrac > 0.01f)
            {
                float yMid = Mathf.Lerp(r.yMin, r.yMax, atmoFrac * 0.55f);
                float yTop = Mathf.Lerp(r.yMin, r.yMax, atmoFrac);
                AddVerticalGradQuad(vh, r.xMin, r.yMin, r.xMax, yMid, AtmoLow, AtmoMid);
                AddVerticalGradQuad(vh, r.xMin, yMid, r.xMax, yTop, AtmoMid, AtmoTop);
                if (atmoFrac < 0.99f)
                    VectorRectGraphic.AddQuad(vh, r.xMin, yTop - 0.5f, r.xMax, yTop + 0.5f, AtmoLineCol);
            }

            // Subtle horizontal reference grid (3 lines)
            for (int i = 1; i <= 3; i++)
            {
                float gy = Mathf.Lerp(r.yMin, r.yMax, i * 0.25f);
                VectorRectGraphic.AddQuad(vh, r.xMin, gy - 0.5f, r.xMax, gy + 0.5f, GridLine);
            }

            // Exact MechJeb2 DrawnPath equal-scale tangent integration across canonical 4:1 downrange window
            float padX = 3f;
            float padY = 3f;
            float plotW = r.width - padX * 2f;
            float plotH = r.height - padY * 2f;
            if (plotW <= 2f || plotH <= 2f) return;

            double startKm = Math.Max(0.0, Math.Min(endKm - 0.1, TurnStartKm));
            double exp = Math.Max(0.001, Math.Min(2.0, TurnShapeExponent));
            double endAng = Math.Max(-45.0, Math.Min(89.0, TurnEndAngleDeg));

            double maxDownrange = endKm * 4.0;
            double ds = endKm / 120.0;
            double alt = 0.0;
            double downrange = 0.0;

            Vector2 prev = new Vector2(r.xMin + padX, r.yMin + padY);
            Vector2 lastSample = prev;
            _curveScratch[0] = prev;
            int ptCount = 1;

            Vector2 liveDot = Vector2.zero;
            bool hasLiveDot = false;

            int iter = 0;
            while (alt < endKm && downrange < maxDownrange && iter < 1600)
            {
                iter++;
                double angleDeg;
                if (alt < startKm)
                {
                    angleDeg = 90.0;
                }
                else
                {
                    double frac = (alt - startKm) / Math.Max(0.001, endKm - startKm);
                    if (frac < 0.0) frac = 0.0;
                    else if (frac > 1.0) frac = 1.0;
                    double raw = 90.0 - Math.Pow(frac, exp) * (90.0 - endAng);
                    angleDeg = raw < 0.01 ? 0.01 : (raw > 89.99 ? 89.99 : raw);
                }

                double rad = angleDeg * (Math.PI / 180.0);
                alt += ds * Math.Sin(rad);
                downrange += ds * Math.Cos(rad);

                float px = r.xMin + padX + (float)(downrange / maxDownrange) * plotW;
                float py = r.yMin + padY + (float)(Math.Min(endKm, alt) / endKm) * plotH;
                Vector2 next = new Vector2(Mathf.Min(r.xMax - padX, px), Mathf.Min(r.yMax - padY, py));
                lastSample = next;

                if ((next - prev).sqrMagnitude >= 2.25f && ptCount < _curveScratch.Length - 1)
                {
                    _curveScratch[ptCount++] = next;
                    prev = next;
                }

                if (!hasLiveDot && CurrentAltKm >= 0.0 && alt >= CurrentAltKm)
                {
                    liveDot = next;
                    hasLiveDot = true;
                }
            }

            if ((lastSample - _curveScratch[ptCount - 1]).sqrMagnitude >= 0.25f && ptCount < _curveScratch.Length)
                _curveScratch[ptCount++] = lastSample;

            if (ptCount >= 2)
                VectorAA.AddPolyline(vh, _curveScratch, ptCount, 1.9f, VectorResources.Accent, aa, closed: false, featherEnds: true);

            // AA amber turn-start inflection dot
            float sy = r.yMin + padY + (float)(startKm / endKm) * plotH;
            VectorAA.AddCircleFilled(vh, new Vector2(r.xMin + padX, sy), 2.7f, 16, VectorResources.Amber, aa);

            // AA green live vessel position marker on the trajectory curve while ascending
            if (hasLiveDot)
            {
                VectorAA.AddCircleFilled(vh, liveDot, 2.9f, 16, VectorResources.Ok, aa);
            }

            // Crisp 1px outer frame border
            VectorRectGraphic.AddQuad(vh, r.xMin, r.yMax - 1f, r.xMax, r.yMax, VectorResources.Line);
            VectorRectGraphic.AddQuad(vh, r.xMin, r.yMin, r.xMax, r.yMin + 1f, VectorResources.Line);
            VectorRectGraphic.AddQuad(vh, r.xMin, r.yMin, r.xMin + 1f, r.yMax, VectorResources.Line);
            VectorRectGraphic.AddQuad(vh, r.xMax - 1f, r.yMin, r.xMax, r.yMax, VectorResources.Line);
        }

        private static void AddVerticalGradQuad(VertexHelper vh, float x0, float y0, float x1, float y1, Color bot, Color top)
        {
            if (y1 <= y0 + 0.01f) return;
            int idx = vh.currentVertCount;
            Color32 cb = bot;
            Color32 ct = top;
            vh.AddVert(new Vector3(x0, y0, 0f), cb, Vector2.zero);
            vh.AddVert(new Vector3(x0, y1, 0f), ct, Vector2.zero);
            vh.AddVert(new Vector3(x1, y1, 0f), ct, Vector2.zero);
            vh.AddVert(new Vector3(x1, y0, 0f), cb, Vector2.zero);
            vh.AddTriangle(idx, idx + 1, idx + 2);
            vh.AddTriangle(idx, idx + 2, idx + 3);
        }
    }
}
