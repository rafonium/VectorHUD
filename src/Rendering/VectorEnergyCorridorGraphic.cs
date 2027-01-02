using System;
using UnityEngine;
using UnityEngine.UI;
using VectorHUD.Integrations;

namespace VectorHUD.Rendering
{
    /// <summary>
    /// Zero-allocation, strictly dirty-checked pure-vector NASA Space Shuttle / FNPEG
    /// Altitude vs Velocity Entry Corridor chart:
    /// - Horizontal axis: Airspeed HIGH (left) -> LOW (right), matching left-to-right reentry flight!
    /// - Vertical axis: Altitude 0 (bottom) -> AtmoDepth (top).
    /// - Red shaded lower floor: Thermal / Peak-G corridor limit.
    /// - Amber upper curve: Equilibrium Glide / Skip boundary.
    /// - Cyan 2px AA polyline: Planned 3-DOF FNPEG trajectory.
    /// - Amber vertical ticks: Predicted S-turn roll reversals (R1..R8).
    /// - Emerald/White diamond: Live vessel (Airspeed, Altitude) position.
    /// </summary>
    public sealed class VectorEnergyCorridorGraphic : MaskableGraphic
    {
        private const int MaxPts = 64;
        private const int MaxRevs = 8;

        private readonly float[] _vel = new float[MaxPts];
        private readonly float[] _alt = new float[MaxPts];
        private readonly float[] _eqAlt = new float[MaxPts];
        private readonly float[] _thAlt = new float[MaxPts];
        private readonly float[] _revVel = new float[MaxRevs];
        private readonly float[] _revAlt = new float[MaxRevs];

        private int _ptCount;
        private int _revCount;
        private float _maxVel = 7800f;
        private float _maxAlt = 140000f;
        private bool _hasLive;
        private float _liveVel;
        private float _liveAlt;
        private bool _pathConstrained;
        private int _lastHash;

        private readonly Vector2[] _polyScratch = new Vector2[MaxPts];
        private readonly Vector2[] _diaScratch = new Vector2[4];

        private static readonly Color BgDark      = new Color(0.016f, 0.024f, 0.039f, 1.0f);
        private static readonly Color GridCol     = new Color(1.00f, 1.00f, 1.00f, 0.06f);
        private static readonly Color ThermalFill = new Color(0.937f, 0.267f, 0.267f, 0.14f);
        private static readonly Color ThermalLine = new Color(0.937f, 0.267f, 0.267f, 0.80f);
        private static readonly Color SkipLine    = new Color(0.961f, 0.620f, 0.043f, 0.65f);
        private static readonly Color PlanLine    = new Color(0.220f, 0.741f, 0.973f, 0.95f);
        private static readonly Color RevCol      = new Color(0.961f, 0.620f, 0.043f, 0.95f);

        /// <summary>
        /// Polls the background solver's preallocated corridor samples (0 B GC) and marks dirty ONLY on real change.
        /// </summary>
        public void UpdateFromBridge(TrajectoriesBridge trj, Vessel v, bool pathConstrained)
        {
            float maxAlt = (v != null && v.mainBody != null && v.mainBody.atmosphere && v.mainBody.atmosphereDepth > 100.0)
                ? (float)v.mainBody.atmosphereDepth
                : 100000f;

            int cnt = (trj != null && trj.HasEnergySolver) ? Math.Min(MaxPts, trj.CorridorSampleCount) : 0;
            float maxV = (v != null && v.mainBody != null)
                ? (float)(Math.Sqrt(v.mainBody.gravParameter / Math.Max(1000.0, v.mainBody.Radius)) * 1.05)
                : 2500f;

            int hash = 17;
            hash = hash * 31 + cnt;
            hash = hash * 31 + Mathf.RoundToInt(maxAlt * 0.01f);
            hash = hash * 31 + (pathConstrained ? 1 : 0);

            int validPts = 0;
            for (int i = 0; i < cnt; i++)
            {
                if (!trj.TryGetCorridorSample(i, out float vel, out float alt, out _, out _, out _, out _, out float eqA, out float thA))
                    continue;
                _vel[validPts] = vel;
                _alt[validPts] = alt;
                _eqAlt[validPts] = eqA;
                _thAlt[validPts] = thA;
                if (vel > maxV) maxV = vel * 1.05f;
                if ((i & 3) == 0 || i == cnt - 1)
                    hash = hash * 31 + Mathf.RoundToInt(vel * 0.1f) + Mathf.RoundToInt(alt * 0.02f);
                validPts++;
            }

            int rCnt = (trj != null && trj.HasEnergySolver) ? Math.Min(MaxRevs, trj.ReversalCount) : 0;
            int validRevs = 0;
            for (int r = 0; r < rCnt; r++)
            {
                if (!trj.TryGetReversalEvent(r, out _, out double mach, out double alt, out _))
                    continue;
                // Convert Mach to approximate velocity using 300 m/s reference (clamped into chart range)
                float rv = (float)(mach * 295.0);
                _revVel[validRevs] = rv;
                _revAlt[validRevs] = (float)alt;
                hash = hash * 31 + Mathf.RoundToInt(rv * 0.1f);
                validRevs++;
            }

            bool hasLive = v != null && v.mainBody != null && v.mainBody.atmosphere && v.altitude >= 0.0 && v.altitude <= maxAlt * 1.15f;
            float lVel = hasLive ? (float)v.srfSpeed : 0f;
            float lAlt = hasLive ? (float)Math.Max(0.0, Math.Min(maxAlt, v.altitude)) : 0f;
            if (hasLive)
            {
                if (lVel > maxV) maxV = lVel * 1.05f;
                hash = hash * 31 + Mathf.RoundToInt(lVel * 0.25f);
                hash = hash * 31 + Mathf.RoundToInt(lAlt * 0.05f);
            }

            if (hash == _lastHash && validPts == _ptCount && validRevs == _revCount && hasLive == _hasLive)
                return;

            _lastHash = hash;
            _ptCount = validPts;
            _revCount = validRevs;
            _maxVel = Math.Max(400f, maxV);
            _maxAlt = Math.Max(1000f, maxAlt);
            _hasLive = hasLive;
            _liveVel = lVel;
            _liveAlt = lAlt;
            _pathConstrained = pathConstrained;
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            Rect r = GetPixelAdjustedRect();
            if (r.width <= 16f || r.height <= 16f) return;
            float aa = VectorAA.GetAaWidth(this);

            VectorRectGraphic.AddQuad(vh, r.xMin, r.yMin, r.xMax, r.yMax, BgDark);

            float padL = 6f, padR = 6f, padT = 13f, padB = 13f;
            float x0 = r.xMin + padL;
            float x1 = r.xMax - padR;
            float y0 = r.yMin + padB;
            float y1 = r.yMax - padT;
            float pw = Math.Max(1f, x1 - x0);
            float ph = Math.Max(1f, y1 - y0);

            // Subtle 4x3 tactical grid
            for (int i = 1; i <= 3; i++)
            {
                float gx = x0 + pw * (i * 0.25f);
                VectorRectGraphic.AddQuad(vh, gx - 0.5f, y0, gx + 0.5f, y1, GridCol);
            }
            for (int j = 1; j <= 2; j++)
            {
                float gy = y0 + ph * (j / 3f);
                VectorRectGraphic.AddQuad(vh, x0, gy - 0.5f, x1, gy + 0.5f, GridCol);
            }

            // Helper: map (vel, alt) -> chart pixel (HIGH vel on LEFT -> 0 vel on RIGHT!)
            if (_ptCount >= 2)
            {
                // 1. Shaded Red Thermal / Peak-G Forbidden Zone below ThermalFloorAlt
                for (int i = 0; i < _ptCount - 1; i++)
                {
                    Vector2 a = MapPt(_vel[i], _thAlt[i], x0, y0, pw, ph);
                    Vector2 b = MapPt(_vel[i + 1], _thAlt[i + 1], x0, y0, pw, ph);
                    if (a.y > y0 + 0.5f || b.y > y0 + 0.5f)
                        AddTrapezoid(vh, a.x, y0, a.y, b.x, y0, b.y, ThermalFill);
                }

                // 2. Thermal / Peak-G lower boundary curve (Red, continuous miter-joined AA polyline!)
                for (int i = 0; i < _ptCount; i++)
                    _polyScratch[i] = MapPt(_vel[i], _thAlt[i], x0, y0, pw, ph);
                VectorAA.AddPolyline(vh, _polyScratch, _ptCount, 1.3f, ThermalLine, aa);

                // 3. Equilibrium Glide / Skip upper boundary curve (Amber)
                for (int i = 0; i < _ptCount; i++)
                    _polyScratch[i] = MapPt(_vel[i], _eqAlt[i], x0, y0, pw, ph);
                VectorAA.AddPolyline(vh, _polyScratch, _ptCount, 1.2f, SkipLine, aa);

                // 4. Planned 3-DOF FNPEG Entry Curve (Cyan)
                for (int i = 0; i < _ptCount; i++)
                    _polyScratch[i] = MapPt(_vel[i], _alt[i], x0, y0, pw, ph);
                VectorAA.AddPolyline(vh, _polyScratch, _ptCount, 1.8f, PlanLine, aa);

                // 5. Predicted Roll Reversal Markers (Amber diamonds on curve)
                for (int k = 0; k < _revCount; k++)
                {
                    Vector2 p = MapPt(_revVel[k], _revAlt[k], x0, y0, pw, ph);
                    DrawDiamond(vh, p, 3.0f, RevCol, aa);
                }
            }

            // 6. Live Vessel Marker (Bright Emerald, or Danger Red if Path-Constrained!)
            if (_hasLive)
            {
                Vector2 lv = MapPt(_liveVel, _liveAlt, x0, y0, pw, ph);
                Color liveCol = _pathConstrained ? VectorResources.Danger : VectorResources.Ok;
                VectorRectGraphic.AddQuad(vh, lv.x - 0.5f, y0, lv.x + 0.5f, y1, new Color(liveCol.r, liveCol.g, liveCol.b, 0.22f));
                VectorAA.AddCircleFilled(vh, lv, 3.8f, 16, liveCol, aa);
                VectorAA.AddCircleFilled(vh, lv, 1.8f, 12, VectorResources.Fg, aa);
            }

            // Hazard outline ONLY when actively path-constrained (borderless at nominal state)
            if (_pathConstrained)
            {
                Color brd = VectorResources.Danger;
                VectorRectGraphic.AddQuad(vh, r.xMin, r.yMax - 1f, r.xMax, r.yMax, brd);
                VectorRectGraphic.AddQuad(vh, r.xMin, r.yMin, r.xMax, r.yMin + 1f, brd);
                VectorRectGraphic.AddQuad(vh, r.xMin, r.yMin, r.xMin + 1f, r.yMax, brd);
                VectorRectGraphic.AddQuad(vh, r.xMax - 1f, r.yMin, r.xMax, r.yMax, brd);
            }
        }

        private Vector2 MapPt(float vel, float alt, float x0, float y0, float pw, float ph)
        {
            float nx = 1f - Mathf.Clamp01(vel / _maxVel); // High velocity on left -> 0 on right
            float ny = Mathf.Clamp01(alt / _maxAlt);
            return new Vector2(x0 + nx * pw, y0 + ny * ph);
        }

        private static void AddTrapezoid(VertexHelper vh, float x0, float y0Bot, float y0Top, float x1, float y1Bot, float y1Top, Color col)
        {
            int idx = vh.currentVertCount;
            vh.AddVert(new Vector3(x0, y0Bot), col, Vector2.zero);
            vh.AddVert(new Vector3(x0, y0Top), col, Vector2.zero);
            vh.AddVert(new Vector3(x1, y1Top), col, Vector2.zero);
            vh.AddVert(new Vector3(x1, y1Bot), col, Vector2.zero);
            vh.AddTriangle(idx, idx + 1, idx + 2);
            vh.AddTriangle(idx, idx + 2, idx + 3);
        }

        private void DrawDiamond(VertexHelper vh, Vector2 c, float r, Color col, float aa)
        {
            _diaScratch[0] = new Vector2(c.x, c.y + r);
            _diaScratch[1] = new Vector2(c.x + r, c.y);
            _diaScratch[2] = new Vector2(c.x, c.y - r);
            _diaScratch[3] = new Vector2(c.x - r, c.y);
            VectorAA.AddPolyline(vh, _diaScratch, 4, 1.4f, col, aa, closed: true, featherEnds: false);
        }
    }
}
