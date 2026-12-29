using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace VectorHUD.Rendering
{
    /// <summary>
    /// Interactive pure-vector atmospheric Descent Profile curve graphic (exact sibling of VectorAscentCurveGraphic):
    /// - Y axis: atmospheric altitude fraction (0% surface -> 100% top of atmosphere), with density gradient & band guides (5/25/50%).
    /// - X axis: pitch/AoA offset (-90 deg .. +90 deg) with center 0 deg hairline.
    /// - Renders AA piecewise curve across the 4 descent nodes (FINAL / LOW / HIGH / ENTRY), live vessel altitude marker,
    ///   and supports direct click/drag on any of the 4 nodes to adjust descent angles interactively (0 B GC per redraw!).
    /// </summary>
    public sealed class VectorDescentCurveGraphic : MaskableGraphic, IPointerDownHandler, IDragHandler, IPointerUpHandler
    {
        // Band order: 0=Entry (100%), 1=High (50%), 2=Low (25%), 3=Final (5%)
        private static readonly float[] BandAltFracs = { 0.94f, 0.50f, 0.25f, 0.06f };

        public readonly float[] BandDegs = { 0f, 0f, 0f, 0f };
        public readonly bool[] BandRetro = { true, true, true, true };
        public float LiveAltFrac = -1f; // < 0 when outside atmosphere

        public Action<int, double> OnBandDragged;

        private int _dragBand = -1;

        private static readonly Color BgDark      = new Color(0.016f, 0.027f, 0.051f, 1.0f);
        private static readonly Color AtmoLow     = new Color(0.078f, 0.243f, 0.659f, 0.45f);
        private static readonly Color AtmoMid     = new Color(0.047f, 0.141f, 0.384f, 0.20f);
        private static readonly Color AtmoTop     = new Color(0.016f, 0.027f, 0.051f, 0.00f);
        private static readonly Color GridLine    = new Color(1.00f, 1.00f, 1.00f, 0.07f);
        private static readonly Color ZeroLineCol = new Color(1.00f, 1.00f, 1.00f, 0.18f);

        private readonly Vector2[] _pts = new Vector2[4];

        public void SetBand(int idx, float deg, bool retro)
        {
            if (idx < 0 || idx > 3) return;
            if (Mathf.Abs(BandDegs[idx] - deg) > 0.05f || BandRetro[idx] != retro)
            {
                BandDegs[idx] = Mathf.Clamp(deg, -90f, 90f);
                BandRetro[idx] = retro;
                SetVerticesDirty();
            }
        }

        public void SetLiveAltFrac(float frac)
        {
            if (Mathf.Abs(LiveAltFrac - frac) > 0.004f)
            {
                LiveAltFrac = frac;
                SetVerticesDirty();
            }
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            Rect r = GetPixelAdjustedRect();
            if (r.width <= 8f || r.height <= 8f) return;
            float aa = VectorAA.GetAaWidth(this);

            // Background well + atmospheric gradient
            VectorRectGraphic.AddQuad(vh, r.xMin, r.yMin, r.xMax, r.yMax, BgDark);
            float yMid = Mathf.Lerp(r.yMin, r.yMax, 0.50f);
            AddVerticalGradQuad(vh, r.xMin, r.yMin, r.xMax, yMid, AtmoLow, AtmoMid);
            AddVerticalGradQuad(vh, r.xMin, yMid, r.xMax, r.yMax, AtmoMid, AtmoTop);

            float padX = 8f;
            float padBottom = 15f;
            float padTop = 10f;
            float plotW = r.width - padX * 2f;
            float plotH = r.height - padBottom - padTop;
            if (plotW <= 4f || plotH <= 4f) return;

            // Horizontal band altitude reference hairlines (5%, 25%, 50%)
            for (int i = 1; i < 4; i++)
            {
                float gy = r.yMin + padBottom + BandAltFracs[i] * plotH;
                VectorRectGraphic.AddQuad(vh, r.xMin + 1f, gy - 0.5f, r.xMax - 1f, gy + 0.5f, GridLine);
            }

            // Vertical center zero-AoA line + +/-45 deg guides
            float xZero = r.xMin + padX + plotW * 0.5f;
            VectorRectGraphic.AddQuad(vh, xZero - 0.5f, r.yMin + padBottom - 2f, xZero + 0.5f, r.yMax - 1f, ZeroLineCol);
            float xM45 = r.xMin + padX + plotW * 0.25f;
            float xP45 = r.xMin + padX + plotW * 0.75f;
            VectorRectGraphic.AddQuad(vh, xM45 - 0.5f, r.yMin + padBottom - 2f, xM45 + 0.5f, r.yMax - 1f, GridLine);
            VectorRectGraphic.AddQuad(vh, xP45 - 0.5f, r.yMin + padBottom - 2f, xP45 + 0.5f, r.yMax - 1f, GridLine);

            // Compute node screen positions (0=Entry top -> 3=Final bottom)
            for (int i = 0; i < 4; i++)
            {
                float nx = (BandDegs[i] + 90f) / 180f;
                _pts[i] = new Vector2(
                    r.xMin + padX + nx * plotW,
                    r.yMin + padBottom + BandAltFracs[i] * plotH);
            }

            // Draw AA segments connecting adjacent altitude bands (colored Amber for Retro, Ok Green for Pro)
            for (int i = 0; i < 3; i++)
            {
                Color segCol = (BandRetro[i] && BandRetro[i + 1]) ? VectorResources.Amber
                    : ((!BandRetro[i] && !BandRetro[i + 1]) ? VectorResources.Ok : VectorResources.Accent);
                VectorAA.AddLine(vh, _pts[i], _pts[i + 1], 1.9f, segCol, aa);
            }

            // Live vessel altitude hairline + dot while inside atmosphere
            if (LiveAltFrac >= 0f && LiveAltFrac <= 1f)
            {
                float ly = r.yMin + padBottom + LiveAltFrac * plotH;
                Color liveLine = new Color(VectorResources.Accent.r, VectorResources.Accent.g, VectorResources.Accent.b, 0.45f);
                VectorRectGraphic.AddQuad(vh, r.xMin + 1f, ly - 0.5f, r.xMax - 1f, ly + 0.5f, liveLine);

                float interpDeg = SampleDegAtFrac(LiveAltFrac);
                float lx = r.xMin + padX + ((interpDeg + 90f) / 180f) * plotW;
                VectorAA.AddCircleFilled(vh, new Vector2(lx, ly), 2.8f, 16, VectorResources.Accent, aa);
            }

            // Interactive AA node handles
            for (int i = 0; i < 4; i++)
            {
                bool active = i == _dragBand;
                Color c = BandRetro[i] ? VectorResources.Amber : VectorResources.Ok;
                float rad = active ? 4.2f : 3.2f;
                VectorAA.AddCircleFilled(vh, _pts[i], rad, 18, c, aa);
                if (active)
                    VectorAA.AddCircleOutline(vh, _pts[i], 6.0f, 20, 1.2f, VectorResources.Accent, aa);
            }

            // 1px outer frame seam
            VectorRectGraphic.AddQuad(vh, r.xMin, r.yMax - 1f, r.xMax, r.yMax, VectorResources.Line);
            VectorRectGraphic.AddQuad(vh, r.xMin, r.yMin, r.xMax, r.yMin + 1f, VectorResources.Line);
            VectorRectGraphic.AddQuad(vh, r.xMin, r.yMin, r.xMin + 1f, r.yMax, VectorResources.Line);
            VectorRectGraphic.AddQuad(vh, r.xMax - 1f, r.yMin, r.xMax, r.yMax, VectorResources.Line);
        }

        private float SampleDegAtFrac(float f)
        {
            if (f >= 0.50f)
                return Mathf.Lerp(BandDegs[1], BandDegs[0], Mathf.Clamp01((f - 0.50f) * 2f));
            if (f >= 0.25f)
                return Mathf.Lerp(BandDegs[2], BandDegs[1], (f - 0.25f) * 4f);
            if (f >= 0.05f)
                return Mathf.Lerp(BandDegs[3], BandDegs[2], (f - 0.05f) * 5f);
            return BandDegs[3];
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            if (!TryGetLocalPoint(eventData, out Vector2 lp, out Rect r)) return;
            float padBottom = 15f;
            float padTop = 10f;
            float plotH = Math.Max(4f, r.height - padBottom - padTop);
            float yFrac = Mathf.Clamp01((lp.y - (r.yMin + padBottom)) / plotH);

            int best = 0;
            float bestDist = float.MaxValue;
            for (int i = 0; i < 4; i++)
            {
                float d = Mathf.Abs(yFrac - BandAltFracs[i]);
                if (d < bestDist) { bestDist = d; best = i; }
            }
            _dragBand = best;
            ApplyDragX(lp.x, r);
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (_dragBand < 0) return;
            if (!TryGetLocalPoint(eventData, out Vector2 lp, out Rect r)) return;
            ApplyDragX(lp.x, r);
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            if (_dragBand >= 0)
            {
                _dragBand = -1;
                SetVerticesDirty();
            }
        }

        private void ApplyDragX(float localX, Rect r)
        {
            float padX = 8f;
            float plotW = Math.Max(4f, r.width - padX * 2f);
            float nx = Mathf.Clamp01((localX - (r.xMin + padX)) / plotW);
            double deg = Math.Round((nx * 180.0 - 90.0) * 2.0) * 0.5;
            BandDegs[_dragBand] = (float)deg;
            SetVerticesDirty();
            OnBandDragged?.Invoke(_dragBand, deg);
        }

        private bool TryGetLocalPoint(PointerEventData e, out Vector2 localPt, out Rect r)
        {
            r = GetPixelAdjustedRect();
            return RectTransformUtility.ScreenPointToLocalPointInRectangle(rectTransform, e.position, e.pressEventCamera, out localPt);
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
