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
    /// Time Warp & Mission Clock widget (DESIGN_GUIDE.md + timewarp.html):
    /// - Core (284x58): MET|UT toggle, zero-alloc HMS clock, Pause, Quick-Warp wing toggle,
    ///   RAIL/PHYS mode pill, instant 1x kill, dynamic clickable warp pips (auto-supports BetterTimeWarp!).
    /// - Right-expand Quick-Warp wing (156px, 0px core shift): WARP AP / PE / NODE / DAWN.
    /// - Works cleanly in Flight, Map View, and Tracking Station.
    /// </summary>
    public sealed class TimeWarpWidget
    {
        public WidgetFrame Frame { get; }

        private readonly TrajectoriesBridge _trj;
        private readonly ZeroAllocFormatter _fmt = new ZeroAllocFormatter(32);
        private Action _onOpenPlanner;

        private VectorRectGraphic _metBg, _pauseBg, _wingBtnBg, _modeBg, _killBg;
        private TextMeshProUGUI _metLbl, _clockLbl, _pauseLbl, _wingBtnLbl, _modeLbl, _rateLbl;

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
            bool hasTrj = trj != null && trj.IsInstalled;
            Frame = WidgetFrame.Create("timewarp", canvasRoot, 284f, 58f, hasTrj ? 212f : 156f);
            BuildCore();
            BuildQuickWarpWing(hasTrj);
            Frame.OnWingSideChanged += ApplySideLayout;
            ApplySideLayout(Frame.IsWingFlippedLeft);
        }

        public void BindPlannerAction(Action onOpenPlanner) => _onOpenPlanner = onOpenPlanner;

        private void BuildCore()
        {
            Transform root = Frame.ContentRect;

            // Row 1 (y = 5..24): MET|UT + Clock + Pause + Wing Toggle
            VectorResources.CreateButton("MetUtBtn", root, "MET", 7.5f, ToggleMetUt, out _metBg, out _metLbl);
            VectorResources.SetButtonStyle(_metBg, _metLbl, VectorResources.Surface1, VectorResources.LineStrong, VectorResources.Fg);
            VectorResources.SetTopLeft(_metBg.rectTransform, 6f, 5f, 36f, 18f);

            _clockLbl = VectorResources.CreateText("Clock", root, "T+ 00d 00:00:00", 11.5f, VectorResources.Fg, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(_clockLbl.rectTransform, 48f, 4f, 182f, 20f);

            VectorResources.CreateButton("PauseBtn", root, "", 9.5f, TogglePause, out _pauseBg, out _pauseLbl);
            _pauseBg.Glyph = VectorGlyphType.Pause;
            _pauseBg.GlyphColor = VectorResources.Fg2;
            _pauseBg.SetVerticesDirty();
            VectorResources.SetTopLeft(_pauseBg.rectTransform, 236f, 5f, 20f, 18f);

            VectorResources.CreateButton("QwToggle", root, "›", 10f, ToggleQuickWarp, out _wingBtnBg, out _wingBtnLbl);
            VectorResources.SetTopLeft(_wingBtnBg.rectTransform, 259f, 5f, 19f, 18f);

            var seam = VectorResources.CreatePanel("Seam", root, VectorResources.LineSoft, Color.clear, 0f);
            VectorResources.SetTopLeft(seam.rectTransform, 0f, 28f, 284f, 1f);

            // Row 2 (y = 33..52): RAIL/PHYS pill + 1x Kill + Clickable Warp Pips + Rate Readout
            _modeBg = VectorResources.CreatePanel("ModePill", root, VectorResources.WellBg, VectorResources.Line, 1f);
            VectorResources.SetTopLeft(_modeBg.rectTransform, 6f, 34f, 38f, 18f);
            _modeLbl = VectorResources.CreateText("ModeLbl", _modeBg.transform, "RAIL", 7.5f, VectorResources.FgMuted, TextAlignmentOptions.Center, FontStyles.Bold);
            VectorResources.Stretch(_modeLbl.rectTransform);

            VectorResources.CreateButton("KillWarp", root, "1×", 8f, () =>
            {
                if (TimeWarp.fetch != null) TimeWarp.SetRate(0, false);
            }, out _killBg, out var kLbl);
            VectorResources.SetButtonStyle(_killBg, kLbl, VectorResources.Surface1, VectorResources.Line, VectorResources.Fg2);
            VectorResources.SetTopLeft(_killBg.rectTransform, 47f, 34f, 24f, 18f);

            // Pre-allocated clickable warp pip pool (resized automatically for stock 8x or BetterTimeWarp!)
            for (int i = 0; i < MaxPips; i++)
            {
                int rateIdx = i;
                VectorResources.CreateButton("Pip_" + i, root, "", 6f, () => SetWarpIndex(rateIdx), out _pipBgs[i], out _);
                _pipObjs[i] = _pipBgs[i].gameObject;
                _pipObjs[i].SetActive(false);
            }

            _rateLbl = VectorResources.CreateText("RateLbl", root, "1×", 9f, VectorResources.Fg2, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
            VectorResources.SetTopLeft(_rateLbl.rectTransform, 224f, 34f, 54f, 18f);
        }

        private void BuildQuickWarpWing(bool hasTrj)
        {
            Transform w = Frame.WingRect;

            VectorResources.CreateButton("WarpAp", w, "WARP AP", 7.5f, WarpToAp, out var apBg, out _);
            VectorResources.SetTopLeft(apBg.rectTransform, 6f, 6f, 70f, 21f);

            VectorResources.CreateButton("WarpPe", w, "WARP PE", 7.5f, WarpToPe, out var peBg, out _);
            VectorResources.SetTopLeft(peBg.rectTransform, 80f, 6f, 70f, 21f);

            VectorResources.CreateButton("WarpNode", w, "WARP NODE", 7.5f, WarpToNode, out _warpNodeBg, out _warpNodeLbl);
            VectorResources.SetTopLeft(_warpNodeBg.rectTransform, 6f, 31f, 70f, 21f);

            VectorResources.CreateButton("WarpDawn", w, "DAWN", 7.5f, WarpToDawn, out var dnBg, out _);
            VectorResources.SetTopLeft(dnBg.rectTransform, 80f, 31f, 70f, 21f);

            if (hasTrj)
            {
                VectorResources.CreateButton("WarpEntry", w, "ENTRY", 7.6f, WarpToEntry, out _warpEntryBg, out _warpEntryLbl);
                VectorResources.SetTopLeft(_warpEntryBg.rectTransform, 154f, 6f, 52f, 46f);
                VectorResources.Stretch(_warpEntryLbl.rectTransform, 1f, 6f, 1f, 18f);

                _warpEntrySubLbl = VectorResources.CreateText("EntrySub", _warpEntryBg.transform, "--", 6.8f, VectorResources.FgDim, TextAlignmentOptions.Center, FontStyles.Bold);
                VectorResources.SetTopLeft(_warpEntrySubLbl.rectTransform, 1f, 26f, 50f, 14f);
            }
        }

        private void WarpToEntry()
        {
            if (TimeWarp.fetch == null || _trj == null || !_trj.IsInstalled) return;
            double now = Planetarium.GetUniversalTime();
            if (_trj.HasAtmoEntry && _trj.AtmoEntryUT > now + 10.0)
            {
                TimeWarp.fetch.WarpTo(Math.Max(now, _trj.AtmoEntryUT - 60.0));
            }
            else if (_trj.HasImpact && _trj.TimeTillImpact > 65.0)
            {
                TimeWarp.fetch.WarpTo(now + _trj.TimeTillImpact - 60.0);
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
                _onOpenPlanner?.Invoke();
        }

        private void ToggleQuickWarp()
        {
            bool next = !Frame.IsWingOpen;
            Frame.SetWingOpen(next);
            UpdateWingToggleVisual();
        }

        private void ApplySideLayout(bool flippedLeft)
        {
            if (flippedLeft)
            {
                VectorResources.SetTopLeft(_wingBtnBg.rectTransform, 6f, 5f, 19f, 18f);
                VectorResources.SetTopLeft(_metBg.rectTransform, 28f, 5f, 36f, 18f);
                VectorResources.SetTopLeft(_clockLbl.rectTransform, 70f, 4f, 182f, 20f);
                VectorResources.SetTopLeft(_pauseBg.rectTransform, 258f, 5f, 20f, 18f);
            }
            else
            {
                VectorResources.SetTopLeft(_metBg.rectTransform, 6f, 5f, 36f, 18f);
                VectorResources.SetTopLeft(_clockLbl.rectTransform, 48f, 4f, 182f, 20f);
                VectorResources.SetTopLeft(_pauseBg.rectTransform, 236f, 5f, 20f, 18f);
                VectorResources.SetTopLeft(_wingBtnBg.rectTransform, 259f, 5f, 19f, 18f);
            }
            UpdateWingToggleVisual();
        }

        private void UpdateWingToggleVisual()
        {
            bool open = Frame.IsWingOpen;
            bool left = Frame.IsWingFlippedLeft;
            _wingBtnLbl.text = left ? (open ? "›" : "‹") : (open ? "‹" : "›");
            VectorResources.SetButtonStyle(_wingBtnBg, _wingBtnLbl,
                open ? VectorResources.AccentFill : VectorResources.Surface1,
                open ? VectorResources.Accent : VectorResources.Line,
                open ? VectorResources.Accent : VectorResources.FgMuted);
        }

        private static void SetWarpIndex(int idx)
        {
            if (TimeWarp.fetch == null) return;
            TimeWarp.SetRate(idx, false);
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

            // Project onto equatorial plane to find angle to dawn (90 deg ahead of solar noon)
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

            if (isTrackingStation && _onOpenPlanner != null)
            {
                // Tracking Station cannot pause flight — reuse slot as amber Transfer Window Planner trigger!
                if (_pauseBg.Glyph != VectorGlyphType.ManeuverNode)
                {
                    _pauseBg.Glyph = VectorGlyphType.ManeuverNode;
                    _pauseBg.SetVerticesDirty();
                }
                VectorResources.SetIconButtonStyle(_pauseBg, _pauseLbl, VectorResources.Surface1,
                    new Color(0.961f, 0.620f, 0.043f, 0.50f), VectorResources.Amber);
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
                VectorResources.SetIconButtonStyle(_pauseBg, _pauseLbl,
                    paused ? VectorResources.AmberFill : VectorResources.Surface1,
                    paused ? VectorResources.Amber : VectorResources.Line,
                    paused ? VectorResources.Amber : VectorResources.Fg2);
            }

            if (TimeWarp.fetch == null) return;

            bool isPhys = TimeWarp.WarpMode == TimeWarp.Modes.LOW;
            int curIdx = TimeWarp.CurrentRateIndex;
            float rate = TimeWarp.CurrentRate;
            float[] rates = isPhys ? TimeWarp.fetch.physicsWarpRates : TimeWarp.fetch.warpRates;
            int count = rates != null ? Math.Min(MaxPips, rates.Length) : 1;

            if (count != _lastPipCount)
            {
                _lastPipCount = count;
                float totalW = 148f;
                float gap = 2f;
                float pipW = Mathf.Max(6f, (totalW - gap * (count - 1)) / Math.Max(1, count));
                for (int i = 0; i < MaxPips; i++)
                {
                    bool vis = i < count;
                    _pipObjs[i].SetActive(vis);
                    if (vis)
                        VectorResources.SetTopLeft(_pipBgs[i].rectTransform, 75f + i * (pipW + gap), 37f, pipW, 12f);
                }
            }

            Color activeCol = isPhys ? VectorResources.Amber : VectorResources.Ok;
            for (int i = 0; i < count; i++)
            {
                bool lit = i <= curIdx && curIdx > 0;
                bool isFirst = i == 0 && curIdx == 0;
                _pipBgs[i].FillColor = lit ? activeCol : (isFirst ? new Color(1f, 1f, 1f, 0.28f) : VectorResources.WellBg);
                _pipBgs[i].BorderColor = lit ? activeCol : VectorResources.Line;
                _pipBgs[i].SetVerticesDirty();
            }

            bool pausedMode = HighLogic.LoadedSceneIsFlight && FlightDriver.Pause;
            _modeLbl.text = pausedMode ? "PAUS" : (isPhys ? "PHYS" : "RAIL");
            Color modeCol = pausedMode ? VectorResources.Amber : (isPhys ? VectorResources.Amber : (curIdx > 0 ? VectorResources.Ok : VectorResources.FgMuted));
            _modeLbl.color = modeCol;
            Color modeBorder = curIdx > 0 || pausedMode ? modeCol : VectorResources.Line;
            if (_modeBg.BorderColor != modeBorder)
            {
                _modeBg.BorderColor = modeBorder;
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
                    hasNode ? VectorResources.Amber : VectorResources.LineSoft,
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
                        active ? VectorResources.Amber : VectorResources.LineSoft,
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
