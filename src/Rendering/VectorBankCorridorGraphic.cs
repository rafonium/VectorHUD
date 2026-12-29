using UnityEngine;
using UnityEngine.UI;
using VectorHUD.Core;

namespace VectorHUD.Rendering
{
    /// <summary>
    /// Zero-allocation pure-vector dual-lane Bank Angle & Roll Reversal Corridor gauge (376x44):
    /// - Top lane: Live Bank Angle scale [-scale..0..+scale] showing allowed +/-MaxBank envelope,
    ///   commanded bank fill bar, target bank tick, and live actual vessel bank diamond.
    /// - Bottom lane: Crossrange Azimuth Corridor [-2*Corr..+2*Corr] with shaded safe deadband
    ///   [-Corr..+Corr], amber reversal boundary ticks, and live target azimuth dot.
    /// Strictly dirty-checked so idle frames incur 0 mesh rebuilds and 0 B GC.
    /// </summary>
    public sealed class VectorBankCorridorGraphic : MaskableGraphic
    {
        private bool _sturnActive;
        private ReentryBankPhase _phase;
        private float _maxBankDeg = 80f;
        private float _cmdBankDeg;
        private float _actBankDeg;
        private float _targetSignedDeg;
        private float _azmErrDeg;
        private float _corridorDeg = 8f;

        private static readonly Color BgDark    = new Color(0.016f, 0.024f, 0.039f, 1.0f);
        private static readonly Color TrackCol  = new Color(1.00f, 1.00f, 1.00f, 0.07f);
        private static readonly Color EnvCol    = new Color(0.220f, 0.741f, 0.973f, 0.11f);
        private static readonly Color CorrFill  = new Color(0.133f, 0.773f, 0.369f, 0.12f);
        private static readonly Color ZeroCol   = new Color(1.00f, 1.00f, 1.00f, 0.25f);

        private readonly Vector2[] _diaScratch = new Vector2[4];

        public void SetState(
            bool sturnActive,
            ReentryBankPhase phase,
            float maxBankDeg,
            float cmdBankDeg,
            float actBankDeg,
            float targetSignedDeg,
            float azmErrDeg,
            float corridorDeg)
        {
            if (_sturnActive == sturnActive &&
                _phase == phase &&
                Mathf.Abs(_maxBankDeg - maxBankDeg) < 0.2f &&
                Mathf.Abs(_cmdBankDeg - cmdBankDeg) < 0.15f &&
                Mathf.Abs(_actBankDeg - actBankDeg) < 0.15f &&
                Mathf.Abs(_targetSignedDeg - targetSignedDeg) < 0.15f &&
                Mathf.Abs(_azmErrDeg - azmErrDeg) < 0.10f &&
                Mathf.Abs(_corridorDeg - corridorDeg) < 0.10f)
                return;

            _sturnActive = sturnActive;
            _phase = phase;
            _maxBankDeg = Mathf.Clamp(maxBankDeg, 15f, 175f);
            _cmdBankDeg = Mathf.Clamp(cmdBankDeg, -180f, 180f);
            _actBankDeg = Mathf.Clamp(actBankDeg, -180f, 180f);
            _targetSignedDeg = Mathf.Clamp(targetSignedDeg, -180f, 180f);
            _azmErrDeg = azmErrDeg;
            _corridorDeg = Mathf.Max(1f, corridorDeg);
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            Rect r = GetPixelAdjustedRect();
            if (r.width <= 12f || r.height <= 12f) return;
            float aa = VectorAA.GetAaWidth(this);

            // Outer recessed well + border
            VectorRectGraphic.AddQuad(vh, r.xMin, r.yMin, r.xMax, r.yMax, BgDark);

            float padX = 8f;
            float plotX0 = r.xMin + padX;
            float plotX1 = r.xMax - padX;
            float plotW = plotX1 - plotX0;
            float midX = (plotX0 + plotX1) * 0.5f;

            // Mid divider separating Bank lane (top) and Corridor lane (bottom)
            float midY = r.yMin + r.height * 0.5f;
            VectorRectGraphic.AddQuad(vh, r.xMin + 1f, midY - 0.5f, r.xMax - 1f, midY + 0.5f, VectorResources.LineSoft);

            // ==================== TOP LANE: BANK ANGLE ====================
            float bankY = r.yMin + r.height * 0.63f;
            float bankH = 5f;
            float scaleDeg = _maxBankDeg > 95f ? 180f : 90f;

            VectorRectGraphic.AddQuad(vh, plotX0, bankY - bankH * 0.5f, plotX1, bankY + bankH * 0.5f, TrackCol);

            // Allowed +/- MaxBank envelope
            float envHalf = Mathf.Clamp01(_maxBankDeg / scaleDeg) * (plotW * 0.5f);
            VectorRectGraphic.AddQuad(vh, midX - envHalf, bankY - bankH * 0.5f, midX + envHalf, bankY + bankH * 0.5f, EnvCol);
            VectorRectGraphic.AddQuad(vh, midX - envHalf - 0.5f, bankY - 4f, midX - envHalf + 0.5f, bankY + 4f, ZeroCol);
            VectorRectGraphic.AddQuad(vh, midX + envHalf - 0.5f, bankY - 4f, midX + envHalf + 0.5f, bankY + 4f, ZeroCol);

            // Center 0 deg tick
            VectorRectGraphic.AddQuad(vh, midX - 0.5f, bankY - 4.5f, midX + 0.5f, bankY + 4.5f, ZeroCol);

            if (_sturnActive)
            {
                // Commanded bank fill from 0 to _cmdBankDeg
                float cmdX = midX + Mathf.Clamp(_cmdBankDeg / scaleDeg, -1f, 1f) * (plotW * 0.5f);
                Color cmdCol = _phase == ReentryBankPhase.Reversing ? VectorResources.Amber
                    : (_phase == ReentryBankPhase.WaitQ || _phase == ReentryBankPhase.Terminal ? VectorResources.Accent : VectorResources.Ok);
                float fx0 = Mathf.Min(midX, cmdX);
                float fx1 = Mathf.Max(midX, cmdX);
                if (fx1 - fx0 > 0.5f)
                    VectorRectGraphic.AddQuad(vh, fx0, bankY - bankH * 0.5f, fx1, bankY + bankH * 0.5f,
                        new Color(cmdCol.r, cmdCol.g, cmdCol.b, 0.55f));

                // Target bank tick (bright 2px vertical marker)
                float tgtX = midX + Mathf.Clamp(_targetSignedDeg / scaleDeg, -1f, 1f) * (plotW * 0.5f);
                VectorRectGraphic.AddQuad(vh, tgtX - 1f, bankY - 5f, tgtX + 1f, bankY + 5f, cmdCol);

                // Live actual vessel bank diamond
                float actX = midX + Mathf.Clamp(_actBankDeg / scaleDeg, -1f, 1f) * (plotW * 0.5f);
                DrawDiamond(vh, new Vector2(actX, bankY), 3.6f, VectorResources.Fg, aa);
            }

            // ==================== BOTTOM LANE: CROSSRANGE AZIMUTH CORRIDOR ====================
            float corrY = r.yMin + r.height * 0.16f;
            float corrH = 5f;
            VectorRectGraphic.AddQuad(vh, plotX0, corrY - corrH * 0.5f, plotX1, corrY + corrH * 0.5f, TrackCol);

            // Safe corridor spans inner 50% of bar ([-Corr..+Corr] inside [-2*Corr..+2*Corr])
            float corrHalfPx = plotW * 0.25f;
            VectorRectGraphic.AddQuad(vh, midX - corrHalfPx, corrY - corrH * 0.5f, midX + corrHalfPx, corrY + corrH * 0.5f, CorrFill);
            VectorRectGraphic.AddQuad(vh, midX - corrHalfPx - 0.75f, corrY - 4.5f, midX - corrHalfPx + 0.75f, corrY + 4.5f, VectorResources.Amber);
            VectorRectGraphic.AddQuad(vh, midX + corrHalfPx - 0.75f, corrY - 4.5f, midX + corrHalfPx + 0.75f, corrY + 4.5f, VectorResources.Amber);
            VectorRectGraphic.AddQuad(vh, midX - 0.5f, corrY - 4f, midX + 0.5f, corrY + 4f, ZeroCol);

            // Live azimuth error dot
            float azmNorm = Mathf.Clamp(_azmErrDeg / (_corridorDeg * 2f), -1f, 1f);
            float azmX = midX + azmNorm * (plotW * 0.5f);
            bool outOfCorr = Mathf.Abs(_azmErrDeg) > _corridorDeg;
            Color azmCol = !_sturnActive ? VectorResources.FgMuted : (outOfCorr ? VectorResources.Amber : VectorResources.Ok);
            VectorAA.AddCircleFilled(vh, new Vector2(azmX, corrY), 3.1f, 16, azmCol, aa);

            // 1px outer border
            VectorRectGraphic.AddQuad(vh, r.xMin, r.yMax - 1f, r.xMax, r.yMax, VectorResources.Line);
            VectorRectGraphic.AddQuad(vh, r.xMin, r.yMin, r.xMax, r.yMin + 1f, VectorResources.Line);
            VectorRectGraphic.AddQuad(vh, r.xMin, r.yMin, r.xMin + 1f, r.yMax, VectorResources.Line);
            VectorRectGraphic.AddQuad(vh, r.xMax - 1f, r.yMin, r.xMax, r.yMax, VectorResources.Line);
        }

        private void DrawDiamond(VertexHelper vh, Vector2 c, float rad, Color col, float aa)
        {
            _diaScratch[0] = c + new Vector2(0f, rad);
            _diaScratch[1] = c + new Vector2(rad, 0f);
            _diaScratch[2] = c + new Vector2(0f, -rad);
            _diaScratch[3] = c + new Vector2(-rad, 0f);
            VectorAA.AddPolyline(vh, _diaScratch, 4, 1.4f, col, aa, closed: true, featherEnds: false);
        }
    }
}
