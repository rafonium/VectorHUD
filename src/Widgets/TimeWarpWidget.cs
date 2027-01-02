using System;
using TMPro;
using UnityEngine;
using VectorHUD.Core;
using VectorHUD.Integrations;
using VectorHUD.Rendering;
using VectorHUD.Windowing;

namespace VectorHUD.Widgets
{
    /// <summary>
    /// Top-Left Corner (Upper): TIME & MISSION (280x54 — DESIGN_GUIDE.md v2):
    /// - Tier 1 (Essential, 280x54):
    ///   * Row 1: MET|UT pill, tabular HMS clock, Pause/Play, FMC (Unified Flight Computer),
    ///     Settings/Apps gear trigger, and standard right-expand chevron.
    ///   * Row 2: RAIL|PHYS|PAUS pill, 1x kill, clickable dynamic warp pips (stock / BetterTimeWarp), live rate.
    /// - Tier 2 (Expand Right, 212x54 or 156x54): Quick-Warp Drawer (AP / PE / NODE / DAWN / ENTRY).
    /// - Works cleanly in Flight, Map View, and Tracking Station.
    /// </summary>
    public sealed class TimeWarpWidget
    {
        public WidgetFrame Frame { get; }

        private readonly TrajectoriesBridge _trj;
        private readonly bool _hasTrj;
        private readonly ZeroAllocFormatter _fmt = new ZeroAllocFormatter(32);

        private Action _onOpenFmc;
        private Action _onOpenSettings;
        private Func<bool> _isFmcActiveOrHighlighted;

        private VectorRectGraphic _metBg, _pauseBg, _fmcBg, _setBg, _wingBtnBg, _modeBg, _killBg;
        private TextMeshProUGUI _metLbl, _clockLbl, _fmcLbl, _modeLbl, _rateLbl;

        private const int MaxPips = 12;
        private readonly VectorRectGraphic[] _pipBgs = new VectorRectGraphic[MaxPips];
        private readonly GameObject[] _pipObjs = new GameObject[MaxPips];

        private VectorRectGraphic _warpNodeBg, _warpEntryBg;
        private TextMeshProUGUI _warpNodeLbl, _warpEntryLbl, _warpEntrySubLbl;

        private bool _showUt;
        private int _lastPipCount = -1;
        private float _nextPoll;

        public TimeWarpWidget(Transform canvasRoot, TrajectoriesBridge trj = null)
        {
            _trj = trj;
            _hasTrj = trj != null && trj.IsInstalled;
            float wingW = _hasTrj ? 212f : 156f;

            Frame = WidgetFrame.Create(
                "timewarp", canvasRoot,
                CornerAnchor.TopLeft,
                VectorResources.TopLeftW, 54f,
                WingExpandDir.Right, wingW, 0f, wingAlignEnd: false);

            BuildCore();
            BuildQuickWarpDrawer(_hasTrj);
            UpdateWingToggleVisual();
        }

        public void BindActions(Action onOpenFmc, Action onOpenSettings, Func<bool> isFmcHighlighted = null)
        {
            _onOpenFmc = onOpenFmc;
            _onOpenSettings = onOpenSettings;
            _isFmcActiveOrHighlighted = isFmcHighlighted;
        }

        private void BuildCore()
        {
            Transform root = Frame.ContentRect;

            // Row 1 (y = 6..24): MET|UT + Clock + Pause + FMC + Settings + Expand ›
            VectorResources.CreateButton("MetUtBtn", root, "MET", 7.5f, ToggleMetUt, out _metBg, out _metLbl);
            VectorResources.SetButtonStyle(_metBg, _metLbl, VectorResources.Surface1, Color.clear, VectorResources.Fg);
            VectorResources.SetTopLeft(_metBg.rectTransform, 8f, 6f, 34f, 18f);

            _clockLbl = VectorResources.CreateText("Clock", root, "T+ 00d 00:00:00", 10.6f, VectorResources.Fg, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(_clockLbl.rectTransform, 46f, 5f, 126f, 20f);

            VectorResources.CreateIconButton("PauseBtn", root, VectorGlyphType.Pause, TogglePause, out _pauseBg);
            VectorResources.SetIconButtonStyle(_pauseBg, null, VectorResources.Surface1, Color.clear, VectorResources.Fg2);
            VectorResources.SetTopLeft(_pauseBg.rectTransform, 174f, 6f, 20f, 18f);

            VectorResources.CreateButton("FmcBtn", root, "FMC", 7.6f, () => _onOpenFmc?.Invoke(), out _fmcBg, out _fmcLbl);
            VectorResources.SetButtonStyle(_fmcBg, _fmcLbl, VectorResources.Surface1, Color.clear, VectorResources.Fg);
            VectorResources.SetTopLeft(_fmcBg.rectTransform, 197f, 6f, 35f, 18f);

            VectorResources.CreateIconButton("SetBtn", root, VectorGlyphType.Gear, () => _onOpenSettings?.Invoke(), out _setBg);
            VectorResources.SetIconButtonStyle(_setBg, null, Color.clear, Color.clear, VectorResources.FgMuted);
            VectorResources.SetTopLeft(_setBg.rectTransform, 235f, 6f, 18f, 18f);

            VectorResources.CreateExpandButton("QwToggle", root, VectorGlyphType.ChevronRight, ToggleQuickWarp, out _wingBtnBg);
            VectorResources.SetTopLeft(_wingBtnBg.rectTransform, 255f, 6f, 18f, 18f);

            // Row 2 (y = 30..48): RAIL/PHYS pill + 1x Kill + Clickable Warp Pips + Rate Readout
            _modeBg = VectorResources.CreatePanel("ModePill", root, VectorResources.WellBg, Color.clear, 0f);
            VectorResources.SetTopLeft(_modeBg.rectTransform, 8f, 30f, 36f, 18f);
            _modeLbl = VectorResources.CreateText("ModeLbl", _modeBg.transform, "RAIL", 7.4f, VectorResources.FgMuted, TextAlignmentOptions.Center, FontStyles.Bold);
            VectorResources.Stretch(_modeLbl.rectTransform);

            VectorResources.CreateButton("KillWarp", root, "1×", 8f, () =>
            {
                if (TimeWarp.fetch != null) TimeWarp.SetRate(0, false);
            }, out _killBg, out var kLbl);
            VectorResources.SetButtonStyle(_killBg, kLbl, VectorResources.Surface1, Color.clear, VectorResources.Fg2);
            VectorResources.SetTopLeft(_killBg.rectTransform, 47f, 30f, 24f, 18f);

            for (int i = 0; i < MaxPips; i++)
            {
                int rateIdx = i;
                VectorResources.CreateButton("Pip_" + i, root, "", 6f, () => SetWarpIndex(rateIdx), out _pipBgs[i], out _);
                _pipObjs[i] = _pipBgs[i].gameObject;
                _pipObjs[i].SetActive(false);
            }

            _rateLbl = VectorResources.CreateText("RateLbl", root, "1×", 8.8f, VectorResources.Fg2, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
            VectorResources.SetTopLeft(_rateLbl.rectTransform, 222f, 30f, 50f, 18f);
        }

        private void BuildQuickWarpDrawer(bool hasTrj)
        {
            Transform w = Frame.WingRect;

            VectorResources.CreateButton("WarpAp", w, "WARP AP", 7.5f, WarpToAp, out var apBg, out _);
            VectorResources.SetTopLeft(apBg.rectTransform, 6f, 6f, 70f, 20f);

            VectorResources.CreateButton("WarpPe", w, "WARP PE", 7.5f, WarpToPe, out var peBg, out _);
            VectorResources.SetTopLeft(peBg.rectTransform, 80f, 6f, 70f, 20f);

            VectorResources.CreateButton("WarpNode", w, "WARP NODE", 7.5f, WarpToNode, out _warpNodeBg, out _warpNodeLbl);
            VectorResources.SetTopLeft(_warpNodeBg.rectTransform, 6f, 29f, 70f, 20f);

            VectorResources.CreateButton("WarpDawn", w, "DAWN", 7.5f, WarpToDawn, out var dnBg, out _);
            VectorResources.SetTopLeft(dnBg.rectTransform, 80f, 29f, 70f, 20f);

            if (hasTrj)
            {
                VectorResources.CreateButton("WarpEntry", w, "ENTRY", 7.6f, WarpToEntry, out _warpEntryBg, out _warpEntryLbl);
                VectorResources.SetTopLeft(_warpEntryBg.rectTransform, 154f, 6f, 52f, 43f);
                VectorResources.Stretch(_warpEntryLbl.rectTransform, 1f, 5f, 1f, 18f);

                _warpEntrySubLbl = VectorResources.CreateText("EntrySub", _warpEntryBg.transform, "--", 6.8f, VectorResources.FgDim, TextAlignmentOptions.Center, FontStyles.Bold);
                VectorResources.SetTopLeft(_warpEntrySubLbl.rectTransform, 1f, 24f, 50f, 14f);
            }
        }

        private void LayoutPips(int count)
        {
            _lastPipCount = count;
            const float startX = 75f;
            const float yPos = 33f;
            const float totalW = 144f;
            const float pipH = 12f;
            const float gapH = 2f;
            float pipW = Mathf.Max(5f, (totalW - gapH * (count - 1)) / Math.Max(1, count));
            for (int i = 0; i < MaxPips; i++)
            {
                bool vis = i < count;
                _pipObjs[i].SetActive(vis);
                if (vis)
                    VectorResources.SetTopLeft(_pipBgs[i].rectTransform, startX + i * (pipW + gapH), yPos, pipW, pipH);
            }
        }

        private void ToggleMetUt()
        {
            _showUt = !_showUt;
            _metLbl.text = _showUt ? "UT" : "MET";
        }

        private void TogglePause()
        {
            if (HighLogic.LoadedSceneIsFlight)
                FlightDriver.SetPause(!FlightDriver.Pause);
            else
                _onOpenFmc?.Invoke();
        }

        private void ToggleQuickWarp()
        {
            Frame.SetWingOpen(!Frame.IsWingOpen);
            UpdateWingToggleVisual();
        }

        private void UpdateWingToggleVisual()
        {
            VectorResources.SetExpandStyle(_wingBtnBg, Frame.IsWingOpen, VectorGlyphType.ChevronRight, VectorGlyphType.ChevronLeft);
        }

        private static void SetWarpIndex(int idx)
        {
            if (TimeWarp.fetch != null) TimeWarp.SetRate(idx, false);
        }

        private static Vessel GetSubjectVessel(bool isTrackingStation)
        {
            return isTrackingStation ? PlanetariumCamera.fetch?.target?.vessel : FlightGlobals.ActiveVessel;
        }

        private static void WarpToAp()
        {
            if (TimeWarp.fetch == null) return;
            Vessel v = GetSubjectVessel(!HighLogic.LoadedSceneIsFlight);
            if (v?.orbit == null || v.orbit.eccentricity >= 1.0) return;
            double ut = Planetarium.GetUniversalTime();
            TimeWarp.fetch.WarpTo(Math.Max(ut, ut + v.orbit.timeToAp - 30.0));
        }

        private static void WarpToPe()
        {
            if (TimeWarp.fetch == null) return;
            Vessel v = GetSubjectVessel(!HighLogic.LoadedSceneIsFlight);
            if (v?.orbit == null) return;
            double ut = Planetarium.GetUniversalTime();
            TimeWarp.fetch.WarpTo(Math.Max(ut, ut + v.orbit.timeToPe - 30.0));
        }

        private static void WarpToNode()
        {
            if (TimeWarp.fetch == null) return;
            Vessel v = FlightGlobals.ActiveVessel;
            if (v?.patchedConicSolver == null || v.patchedConicSolver.maneuverNodes.Count == 0) return;
            ManeuverNode n = v.patchedConicSolver.maneuverNodes[0];
            if (n != null)
                TimeWarp.fetch.WarpTo(Math.Max(Planetarium.GetUniversalTime(), n.UT - 60.0));
        }

        private static void WarpToDawn()
        {
            if (TimeWarp.fetch == null) return;
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null || v.mainBody == null || v.mainBody.rotationPeriod <= 1.0) return;
            CelestialBody sun = Planetarium.fetch != null ? Planetarium.fetch.Sun : FlightGlobals.Bodies[0];
            if (sun == null || sun == v.mainBody) return;

            Vector3d up = (v.GetWorldPos3D() - v.mainBody.position).normalized;
            Vector3d toSun = (sun.position - v.mainBody.position).normalized;
            Vector3d axis = v.mainBody.angularVelocity.normalized;
            if (axis.sqrMagnitude < 0.1) axis = Vector3d.up;

            Vector3d upEq = Vector3d.Exclude(axis, up).normalized;
            Vector3d sunEq = Vector3d.Exclude(axis, toSun).normalized;
            Vector3d dawnDir = Vector3d.Cross(sunEq, axis).normalized;

            double cosA = Math.Max(-1.0, Math.Min(1.0, Vector3d.Dot(upEq, dawnDir)));
            double sinA = Vector3d.Dot(Vector3d.Cross(upEq, dawnDir), axis);
            double angleRad = Math.Atan2(sinA, cosA);
            if (angleRad <= 0.05) angleRad += 2.0 * Math.PI;

            double dt = (angleRad / (2.0 * Math.PI)) * v.mainBody.rotationPeriod;
            TimeWarp.fetch.WarpTo(Planetarium.GetUniversalTime() + dt);
        }

        private void WarpToEntry()
        {
            if (TimeWarp.fetch == null || _trj == null || !_trj.IsInstalled) return;
            double now = Planetarium.GetUniversalTime();
            if (_trj.HasAtmoEntry && _trj.AtmoEntryUT > now + 10.0)
                TimeWarp.fetch.WarpTo(Math.Max(now, _trj.AtmoEntryUT - 60.0));
            else if (_trj.HasImpact && _trj.TimeTillImpact > 65.0)
                TimeWarp.fetch.WarpTo(now + _trj.TimeTillImpact - 60.0);
        }

        public void UpdateFrame(Vessel v, bool isTrackingStation)
        {
            if (!Frame.gameObject.activeInHierarchy) return;
            if (Time.unscaledTime < _nextPoll) return;
            _nextPoll = Time.unscaledTime + 0.1f; // 10 Hz

            bool useUt = isTrackingStation || _showUt || v == null;
            double clockSec = useUt ? Planetarium.GetUniversalTime() : v.missionTime;
            _fmt.FormatClockHMS(clockSec, !useUt);
            _fmt.Commit(_clockLbl);
            _metLbl.text = useUt ? "UT" : "MET";

            bool fmcHot = _isFmcActiveOrHighlighted != null && _isFmcActiveOrHighlighted();
            VectorResources.SetButtonStyle(_fmcBg, _fmcLbl,
                fmcHot ? VectorResources.AccentFill : VectorResources.Surface1,
                Color.clear,
                fmcHot ? VectorResources.Accent : VectorResources.Fg);

            if (isTrackingStation)
            {
                if (_pauseBg.Glyph != VectorGlyphType.ManeuverNode)
                {
                    _pauseBg.Glyph = VectorGlyphType.ManeuverNode;
                    _pauseBg.SetVerticesDirty();
                }
                VectorResources.SetIconButtonStyle(_pauseBg, null, VectorResources.Surface1, Color.clear, VectorResources.Amber);
            }
            else
            {
                bool paused = HighLogic.LoadedSceneIsFlight && FlightDriver.Pause;
                VectorGlyphType wantGlyph = paused ? VectorGlyphType.Play : VectorGlyphType.Pause;
                if (_pauseBg.Glyph != wantGlyph)
                {
                    _pauseBg.Glyph = wantGlyph;
                    _pauseBg.SetVerticesDirty();
                }
                VectorResources.SetIconButtonStyle(_pauseBg, null,
                    paused ? VectorResources.AmberFill : VectorResources.Surface1,
                    Color.clear,
                    paused ? VectorResources.Amber : VectorResources.Fg2);
            }

            if (TimeWarp.fetch == null) return;

            bool isPhys = TimeWarp.WarpMode == TimeWarp.Modes.LOW;
            int curIdx = TimeWarp.CurrentRateIndex;
            float rate = TimeWarp.CurrentRate;
            float[] rates = isPhys ? TimeWarp.fetch.physicsWarpRates : TimeWarp.fetch.warpRates;
            int count = rates != null ? Math.Min(MaxPips, rates.Length) : 1;

            if (count != _lastPipCount)
                LayoutPips(count);

            Color activeCol = isPhys ? VectorResources.Amber : VectorResources.Ok;
            for (int i = 0; i < count; i++)
            {
                bool lit = i <= curIdx && curIdx > 0;
                bool isFirst = i == 0 && curIdx == 0;
                _pipBgs[i].FillColor = lit ? activeCol : (isFirst ? new Color(1f, 1f, 1f, 0.30f) : VectorResources.Surface1);
                _pipBgs[i].BorderColor = Color.clear;
                _pipBgs[i].SetVerticesDirty();
            }

            bool pausedMode = HighLogic.LoadedSceneIsFlight && FlightDriver.Pause;
            _modeLbl.text = pausedMode ? "PAUS" : (isPhys ? "PHYS" : "RAIL");
            Color modeCol = pausedMode ? VectorResources.Amber : (isPhys ? VectorResources.Amber : (curIdx > 0 ? VectorResources.Ok : VectorResources.FgMuted));
            _modeLbl.color = modeCol;
            Color modeFill = pausedMode || isPhys ? VectorResources.AmberFill : (curIdx > 0 ? VectorResources.OkFill : VectorResources.WellBg);
            if (_modeBg.FillColor != modeFill)
            {
                _modeBg.FillColor = modeFill;
                _modeBg.SetVerticesDirty();
            }

            _fmt.Clear();
            if (rate >= 100000f) { _fmt.AppendFixed(rate / 1000.0, 0); _fmt.Append("k×"); }
            else { _fmt.AppendFixed(rate, 0, true); _fmt.Append('×'); }
            _fmt.Commit(_rateLbl);
            _rateLbl.color = curIdx > 0 ? activeCol : VectorResources.Fg2;

            if (Frame.IsWingOpen)
            {
                bool hasNode = !isTrackingStation && v?.patchedConicSolver != null && v.patchedConicSolver.maneuverNodes.Count > 0;
                VectorResources.SetButtonStyle(_warpNodeBg, _warpNodeLbl,
                    hasNode ? VectorResources.AmberFill : VectorResources.WellBg,
                    Color.clear,
                    hasNode ? VectorResources.Amber : VectorResources.FgDim);

                if (_warpEntryBg != null && _trj != null)
                {
                    double now = Planetarium.GetUniversalTime();
                    bool hasEntry = !isTrackingStation && _trj.HasAtmoEntry && _trj.AtmoEntryUT > now + 10.0;
                    bool hasVacImp = !hasEntry && !isTrackingStation && _trj.HasImpact && _trj.TimeTillImpact > 65.0;
                    bool active = hasEntry || hasVacImp;

                    _warpEntryLbl.text = hasVacImp ? "IMP" : "ENTRY";
                    VectorResources.SetButtonStyle(_warpEntryBg, _warpEntryLbl,
                        active ? VectorResources.AmberFill : VectorResources.WellBg,
                        Color.clear,
                        active ? VectorResources.Amber : VectorResources.FgDim);

                    if (hasEntry)
                    {
                        _fmt.FormatDurationCompact(_trj.AtmoEntryUT - now);
                        _fmt.Commit(_warpEntrySubLbl);
                        _warpEntrySubLbl.color = VectorResources.Fg2;
                    }
                    else if (hasVacImp)
                    {
                        _fmt.FormatDurationCompact(_trj.TimeTillImpact);
                        _fmt.Commit(_warpEntrySubLbl);
                        _warpEntrySubLbl.color = VectorResources.Fg2;
                    }
                    else
                    {
                        _warpEntrySubLbl.text = (!isTrackingStation && _trj.HasAtmoEntry) ? "IN" : "--";
                        _warpEntrySubLbl.color = (!isTrackingStation && _trj.HasAtmoEntry) ? VectorResources.Ok : VectorResources.FgDim;
                    }
                }
            }
        }
    }
}
