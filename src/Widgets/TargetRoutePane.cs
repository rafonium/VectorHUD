using System;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using VectorHUD.Integrations;
using VectorHUD.Rendering;
using VectorHUD.Windowing;

namespace VectorHUD.Widgets
{
    /// <summary>
    /// Unified mission-goal Target &amp; Route Planner hosted inside FMC TARGET tab (420x268):
    /// - Mode 0 (ROUTE): Adaptive mission objectives by target type (Moon: FLYBY/ORBIT/FREE RET,
    ///   Planet: FLYBY/CAPTURE/ASSIST, Vessel: INTERCEPT/RENDEZVOUS/MATCH V) with 1-click Auto-Seed
    ///   + Auto-Tune, EFFICIENT/FAST profiles, and non-destructive Map Preview -> APPLY / CANCEL.
    /// - Mode 1 (LAMBERT): Smart auto-ranged 60 FPS non-destructive Lambert explorer + BEST ΔV grid search.
    /// - Mode 2 (PHASING): Multi-Orbit Encounter Scanner with 1-click JUMP / PHASE.
    /// - Mode 3 (CLASSIC): Full MechJeb2 Target operations fallback (hosted by FlightPlannerPopup).
    /// Zero allocations per steady-state frame; zero raw mod jargon.
    /// </summary>
    internal sealed class TargetRoutePane
    {
        public const int ModeRoute = 0;
        public const int ModeLambert = 1;
        public const int ModePhasing = 2;
        public const int ModeClassic = 3;

        private readonly MoarConicsBridge _mc;
        private readonly Action<string, bool> _setStatus;
        private readonly Action _onNodesChanged;
        private readonly Action<bool> _onClassicVisibilityChanged;

        private readonly GameObject _rootGo;
        private readonly VectorRectGraphic[] _modeBgs = new VectorRectGraphic[4];
        private readonly TextMeshProUGUI[] _modeLbls = new TextMeshProUGUI[4];
        private readonly GameObject[] _subPanes = new GameObject[3]; // 0=Route, 1=Lambert, 2=Phasing
        private readonly TextMeshProUGUI _tgtBadgeLbl;

        public int ActiveMode { get; private set; } = ModeRoute;
        private bool _tabActive;

        // ==================== MODE 0: ROUTE ====================
        private readonly VectorRectGraphic[] _objBgs = new VectorRectGraphic[3];
        private readonly TextMeshProUGUI[] _objLbls = new TextMeshProUGUI[3];
        private int _objSlot; // 0, 1, 2 (mapped per target kind)
        private int _lastTargetKind = -1; // 0=None, 1=Vessel, 2=Moon, 3=Planet
        private bool _fastProfile;
        private bool _replaceExisting;
        private bool _lockInc;
        private int _assistBodyIdx;

        private GameObject _bodyRow1Go, _retRowGo, _assistRowGo;
        private TMP_InputField _peInp, _incInp, _retPeInp;
        private VectorRectGraphic _incLockBg, _profEffBg, _profFastBg, _repModeBg, _findBtnBg, _undoBg, _redoBg;
        private TextMeshProUGUI _incLockLbl, _profEffLbl, _profFastLbl, _repModeLbl, _findBtnLbl, _undoLbl, _redoLbl;
        private TextMeshProUGUI _retBodyLbl, _assistBodyLbl;

        // Solution / Arrival card
        private TextMeshProUGUI _solHdrLbl, _solTagLbl;
        private TextMeshProUGUI _solDepLbl, _solArrLbl, _solTotLbl, _solTrvLbl, _solPeIncLbl, _solLightLbl, _solFuelLbl;
        private GameObject _routeCommitGo;
        private VectorRectGraphic _routeRefineBg;
        private TextMeshProUGUI _routeRefineLbl;

        // ==================== MODE 1: LAMBERT (NON-DESTRUCTIVE PREVIEW) ====================
        private TextMeshProUGUI _lamRangeLbl;
        private Slider _lamDepSlider, _lamTofSlider;
        private TextMeshProUGUI _lamDepLbl, _lamTofLbl;
        private TextMeshProUGUI _lamDvLbl, _lamMarginLbl, _lamSummaryLbl;
        private readonly VectorRectGraphic[] _lamRevBgs = new VectorRectGraphic[3];
        private readonly TextMeshProUGUI[] _lamRevLbls = new TextMeshProUGUI[3];
        private VectorRectGraphic _lamArrBg;
        private TextMeshProUGUI _lamArrLbl;
        private GameObject _lamCommitGo;
        private int _lamRevs;
        private bool _lamIncludeArr = true;
        private double _lamMinDep = 120.0, _lamMaxDep = 14400.0;
        private double _lamMinTof = 600.0, _lamMaxTof = 21600.0;
        private double _lamCurDep = 600.0, _lamCurTof = 3600.0;
        private bool _lamDirtyScrub;
        private float _lamLastSolveTime;
        private string _lastLambertTargetId = string.Empty;

        // ==================== MODE 2: PHASING (MULTI-ORBIT SCAN) ====================
        private int _scanMaxOrbits = 25;
        private readonly VectorRectGraphic[] _scanOrbBgs = new VectorRectGraphic[3];
        private readonly TextMeshProUGUI[] _scanOrbLbls = new TextMeshProUGUI[3];
        private TextMeshProUGUI _scanTgtLbl;
        private RectTransform _scanListContent;

        public TargetRoutePane(
            Transform parent,
            MoarConicsBridge mc,
            Action<string, bool> setStatus,
            Action onNodesChanged,
            Action<bool> onClassicVisibilityChanged)
        {
            _mc = mc;
            _setStatus = setStatus;
            _onNodesChanged = onNodesChanged;
            _onClassicVisibilityChanged = onClassicVisibilityChanged;

            _rootGo = VectorResources.CreateUIObject("TargetRoutePane", parent);
            VectorResources.Stretch(_rootGo.GetComponent<RectTransform>());

            // Top mode bar (y = 0..20)
            string[] modes = { "ROUTE", "LAMBERT", "PHASING", "CLASSIC" };
            float[] mw = { 56f, 64f, 64f, 62f };
            float x = 0f;
            for (int i = 0; i < 4; i++)
            {
                int m = i;
                VectorResources.CreateButton("TgtM_" + modes[i], _rootGo.transform, modes[i], 7.3f,
                    () => SelectMode(m), out _modeBgs[i], out _modeLbls[i]);
                VectorResources.SetTopLeft(_modeBgs[i].rectTransform, x, 0f, mw[i], 20f);
                x += mw[i] + 3f;
            }

            _tgtBadgeLbl = VectorResources.CreateText("TgtBadge", _rootGo.transform, "NO TARGET", 7.6f,
                VectorResources.Accent, TextAlignmentOptions.MidlineRight, FontStyles.Bold, true);
            VectorResources.SetTopLeft(_tgtBadgeLbl.rectTransform, 260f, 0f, 160f, 20f);

            for (int i = 0; i < 3; i++)
            {
                _subPanes[i] = VectorResources.CreateUIObject("TgtSub_" + i, _rootGo.transform);
                VectorResources.SetTopLeft(_subPanes[i].GetComponent<RectTransform>(), 0f, 24f, 420f, 244f);
                _subPanes[i].SetActive(false);
            }

            BuildRoutePane(_subPanes[0].transform);
            BuildLambertPane(_subPanes[1].transform);
            BuildPhasingPane(_subPanes[2].transform);

            SelectMode(ModeRoute);
        }

        public void SetTabActive(bool active)
        {
            if (_tabActive == active) return;
            _tabActive = active;
            if (!active)
                _mc?.CancelPreview();
            else
                SyncLive(FlightGlobals.ActiveVessel, force: true);
        }

        public void SelectMode(int mode)
        {
            ActiveMode = Mathf.Clamp(mode, 0, 3);
            if (ActiveMode != ModeRoute && ActiveMode != ModeLambert)
                _mc?.CancelPreview();

            for (int i = 0; i < 4; i++)
            {
                bool on = i == ActiveMode;
                VectorResources.SetSegmentedStyle(_modeBgs[i], _modeLbls[i], on,
                    i == ModeClassic ? VectorResources.AmberFill : VectorResources.AccentFill,
                    i == ModeClassic ? VectorResources.Amber : VectorResources.Accent);
            }

            for (int i = 0; i < 3; i++)
                _subPanes[i].SetActive(i == ActiveMode);

            _onClassicVisibilityChanged?.Invoke(ActiveMode == ModeClassic);
            if (_tabActive)
                SyncLive(FlightGlobals.ActiveVessel, force: true);
        }

        public void UpdateEveryFrame()
        {
            if (!_tabActive || ActiveMode != ModeLambert || !_lamDirtyScrub) return;
            float now = Time.unscaledTime;
            if (now - _lamLastSolveTime < 0.032f) return; // ~30-60 Hz smooth non-destructive preview
            _lamDirtyScrub = false;
            _lamLastSolveTime = now;
            RunLambertPreview();
        }

        public void SyncLive(Vessel v, bool force)
        {
            if (!_tabActive) return;

            UpdateTargetBadge(v);

            int kind = DetectTargetKind(v);
            if (kind != _lastTargetKind || force)
            {
                _lastTargetKind = kind;
                RefreshObjectiveButtonsForKind(kind);
            }

            if (ActiveMode == ModeRoute)
                RefreshRouteLive(v);
            else if (ActiveMode == ModeLambert)
                RefreshLambertLive(v, force);
        }

        // ==================== MODE 0: ROUTE BUILD & LOGIC ====================

        private void BuildRoutePane(Transform p)
        {
            // Adaptive 3-pill objective bar (y = 0..20)
            for (int i = 0; i < 3; i++)
            {
                int slot = i;
                VectorResources.CreateButton("Obj_" + i, p, "FLYBY", 7.6f, () =>
                {
                    _objSlot = slot;
                    RefreshObjectiveVisuals();
                }, out _objBgs[i], out _objLbls[i]);
                VectorResources.SetTopLeft(_objBgs[i].rectTransform, i * 142f, 0f, 136f, 20f);
            }

            // Config Well (y = 24..104, h = 80)
            var cfg = VectorResources.CreatePanel("RouteCfg", p, VectorResources.WellBg, Color.clear, 0f);
            VectorResources.SetTopLeft(cfg.rectTransform, 0f, 24f, 420f, 80f);
            Transform c = cfg.transform;

            // Row 1 (y = 6..26): Body Pe & Inc inputs (hidden on vessel targets) + Profile toggle (right)
            _bodyRow1Go = VectorResources.CreateUIObject("BodyRow1", c);
            VectorResources.SetTopLeft(_bodyRow1Go.GetComponent<RectTransform>(), 8f, 6f, 290f, 20f);

            var peL = VectorResources.CreateText("PeL", _bodyRow1Go.transform, "PE km", 7.2f, VectorResources.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(peL.rectTransform, 0f, 0f, 36f, 20f);
            _peInp = VectorResources.CreateInputField("PeI", _bodyRow1Go.transform, "150", "km", 8.0f, TMP_InputField.ContentType.DecimalNumber, TextAlignmentOptions.Right);
            VectorResources.SetTopLeft(_peInp.GetComponent<RectTransform>(), 38f, 0f, 54f, 20f);

            VectorResources.CreateButton("IncLock", _bodyRow1Go.transform, "INC", 7.2f, () =>
            {
                _lockInc = !_lockInc;
                RefreshRouteToggles();
            }, out _incLockBg, out _incLockLbl);
            VectorResources.SetTopLeft(_incLockBg.rectTransform, 98f, 0f, 36f, 20f);

            _incInp = VectorResources.CreateInputField("IncI", _bodyRow1Go.transform, "0", "°", 8.0f, TMP_InputField.ContentType.DecimalNumber, TextAlignmentOptions.Right);
            VectorResources.SetTopLeft(_incInp.GetComponent<RectTransform>(), 137f, 0f, 40f, 20f);

            VectorResources.CreateButton("Inc0", _bodyRow1Go.transform, "0°", 7.0f, () =>
            {
                _lockInc = true;
                VectorResources.SetInputTextQuiet(_incInp, "0");
                RefreshRouteToggles();
            }, out var i0b, out _);
            VectorResources.SetTopLeft(i0b.rectTransform, 180f, 0f, 26f, 20f);

            VectorResources.CreateButton("Inc90", _bodyRow1Go.transform, "90°", 7.0f, () =>
            {
                _lockInc = true;
                VectorResources.SetInputTextQuiet(_incInp, "90");
                RefreshRouteToggles();
            }, out var i90b, out _);
            VectorResources.SetTopLeft(i90b.rectTransform, 209f, 0f, 30f, 20f);

            // Profile toggle (right side of Row 1, always visible)
            VectorResources.CreateButton("ProfEff", c, "EFFICIENT", 7.0f, () => { _fastProfile = false; RefreshRouteToggles(); }, out _profEffBg, out _profEffLbl);
            VectorResources.SetTopLeft(_profEffBg.rectTransform, 302f, 6f, 62f, 20f);

            VectorResources.CreateButton("ProfFast", c, "FAST", 7.0f, () => { _fastProfile = true; RefreshRouteToggles(); }, out _profFastBg, out _profFastLbl);
            VectorResources.SetTopLeft(_profFastBg.rectTransform, 367f, 6f, 45f, 20f);

            // Row 2 (y = 30..50): Conditional Return Pe / Assist Next Body + Node placement mode (right)
            _retRowGo = VectorResources.CreateUIObject("RetRow", c);
            VectorResources.SetTopLeft(_retRowGo.GetComponent<RectTransform>(), 8f, 30f, 286f, 20f);
            _retBodyLbl = VectorResources.CreateText("RetBL", _retRowGo.transform, "RETURN PE km", 7.2f, VectorResources.Fg2, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(_retBodyLbl.rectTransform, 0f, 0f, 110f, 20f);
            _retPeInp = VectorResources.CreateInputField("RetPeI", _retRowGo.transform, "60", "km", 8.0f, TMP_InputField.ContentType.DecimalNumber, TextAlignmentOptions.Right);
            VectorResources.SetTopLeft(_retPeInp.GetComponent<RectTransform>(), 112f, 0f, 56f, 20f);

            _assistRowGo = VectorResources.CreateUIObject("AssistRow", c);
            VectorResources.SetTopLeft(_assistRowGo.GetComponent<RectTransform>(), 8f, 30f, 286f, 20f);
            var nbl = VectorResources.CreateText("NextBL", _assistRowGo.transform, "NEXT BODY", 7.2f, VectorResources.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(nbl.rectTransform, 0f, 0f, 66f, 20f);
            VectorResources.CreateButton("AstP", _assistRowGo.transform, "<", 8.2f, () => CycleAssistBody(-1), out var apb, out _);
            VectorResources.SetTopLeft(apb.rectTransform, 68f, 0f, 18f, 20f);
            _assistBodyLbl = VectorResources.CreateText("AstN", _assistRowGo.transform, "--", 7.6f, VectorResources.Accent, TextAlignmentOptions.Center, FontStyles.Bold, true);
            VectorResources.SetTopLeft(_assistBodyLbl.rectTransform, 88f, 0f, 92f, 20f);
            VectorResources.CreateButton("AstN", _assistRowGo.transform, ">", 8.2f, () => CycleAssistBody(1), out var anb, out _);
            VectorResources.SetTopLeft(anb.rectTransform, 182f, 0f, 18f, 20f);

            VectorResources.CreateButton("RepMode", c, "+ NEW NODE", 7.0f, () =>
            {
                _replaceExisting = !_replaceExisting;
                RefreshRouteToggles();
            }, out _repModeBg, out _repModeLbl);
            VectorResources.SetTopLeft(_repModeBg.rectTransform, 302f, 30f, 110f, 20f);

            // Row 3 (y = 54..75): FIND ROUTE + UNDO / REDO
            VectorResources.CreateButton("FindRoute", c, "FIND ROUTE (PREVIEW)", 7.8f, OnFindRouteClicked, out _findBtnBg, out _findBtnLbl);
            VectorResources.SetButtonStyle(_findBtnBg, _findBtnLbl, VectorResources.AccentFill, Color.clear, VectorResources.Accent);
            VectorResources.SetTopLeft(_findBtnBg.rectTransform, 8f, 54f, 286f, 21f);

            VectorResources.CreateButton("RtUndo", c, "UNDO", 7.2f, () =>
            {
                if (_mc.PerformUndo()) { _onNodesChanged?.Invoke(); SyncLive(FlightGlobals.ActiveVessel, true); }
            }, out _undoBg, out _undoLbl);
            VectorResources.SetTopLeft(_undoBg.rectTransform, 302f, 54f, 53f, 21f);

            VectorResources.CreateButton("RtRedo", c, "REDO", 7.2f, () =>
            {
                if (_mc.PerformRedo()) { _onNodesChanged?.Invoke(); SyncLive(FlightGlobals.ActiveVessel, true); }
            }, out _redoBg, out _redoLbl);
            VectorResources.SetTopLeft(_redoBg.rectTransform, 359f, 54f, 53f, 21f);

            // Solution / Live Arrival Telemetry Card (y = 109..213, h = 104)
            var sol = VectorResources.CreatePanel("RouteSol", p, VectorResources.WellBg, Color.clear, 0f);
            VectorResources.SetTopLeft(sol.rectTransform, 0f, 109f, 420f, 104f);
            Transform s = sol.transform;

            _solHdrLbl = VectorResources.CreateText("SolH", s, "TRANSFER SOLUTION", 7.3f, VectorResources.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(_solHdrLbl.rectTransform, 8f, 5f, 230f, 15f);
            _solTagLbl = VectorResources.CreateText("SolT", s, "", 7.3f, VectorResources.Accent, TextAlignmentOptions.MidlineRight, FontStyles.Bold, true);
            VectorResources.SetTopLeft(_solTagLbl.rectTransform, 240f, 5f, 172f, 15f);

            _solDepLbl = VectorResources.CreateText("SolDep", s, "DEPART ΔV   --", 8.0f, VectorResources.Fg, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(_solDepLbl.rectTransform, 8f, 24f, 200f, 17f);
            _solArrLbl = VectorResources.CreateText("SolArr", s, "CAPTURE ΔV  --", 8.0f, VectorResources.Fg2, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
            VectorResources.SetTopLeft(_solArrLbl.rectTransform, 212f, 24f, 200f, 17f);

            _solTotLbl = VectorResources.CreateText("SolTot", s, "TOTAL ΔV    --", 8.2f, VectorResources.Amber, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(_solTotLbl.rectTransform, 8f, 43f, 200f, 17f);
            _solTrvLbl = VectorResources.CreateText("SolTrv", s, "TRAVEL  --", 8.0f, VectorResources.Fg2, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
            VectorResources.SetTopLeft(_solTrvLbl.rectTransform, 212f, 43f, 200f, 17f);

            _solPeIncLbl = VectorResources.CreateText("SolPe", s, "ARRIVAL  --", 7.8f, VectorResources.Fg, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, true);
            VectorResources.SetTopLeft(_solPeIncLbl.rectTransform, 8f, 62f, 250f, 17f);
            _solLightLbl = VectorResources.CreateText("SolLt", s, "", 7.6f, VectorResources.Accent, TextAlignmentOptions.MidlineRight, FontStyles.Bold, true);
            VectorResources.SetTopLeft(_solLightLbl.rectTransform, 260f, 62f, 152f, 17f);

            _solFuelLbl = VectorResources.CreateText("SolFl", s, "", 7.8f, VectorResources.Ok, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, true);
            VectorResources.SetTopLeft(_solFuelLbl.rectTransform, 8f, 82f, 404f, 17f);

            // Bottom Commit Strip (y = 219..242): APPLY / CANCEL when preview active, else REFINE NODE when node exists
            _routeCommitGo = VectorResources.CreateUIObject("RouteCommit", p);
            VectorResources.SetTopLeft(_routeCommitGo.GetComponent<RectTransform>(), 0f, 219f, 420f, 23f);

            VectorResources.CreateButton("RtApply", _routeCommitGo.transform, "APPLY ROUTE", 8.0f, OnApplyPreviewClicked, out var appBg, out var appLbl);
            VectorResources.SetButtonStyle(appBg, appLbl, VectorResources.OkFill, Color.clear, VectorResources.Ok);
            VectorResources.SetTopLeft(appBg.rectTransform, 0f, 0f, 278f, 23f);

            VectorResources.CreateButton("RtCancel", _routeCommitGo.transform, "CANCEL", 8.0f, OnCancelPreviewClicked, out var canBg, out var canLbl);
            VectorResources.SetButtonStyle(canBg, canLbl, VectorResources.DangerFill, Color.clear, VectorResources.Danger);
            VectorResources.SetTopLeft(canBg.rectTransform, 284f, 0f, 136f, 23f);
            _routeCommitGo.SetActive(false);

            VectorResources.CreateButton("RtRefine", p, "REFINE EXISTING NODE #1", 7.8f, OnRefineExistingClicked, out _routeRefineBg, out _routeRefineLbl);
            VectorResources.SetButtonStyle(_routeRefineBg, _routeRefineLbl, VectorResources.Surface1, Color.clear, VectorResources.Fg2);
            VectorResources.SetTopLeft(_routeRefineBg.rectTransform, 0f, 219f, 420f, 23f);
            _routeRefineBg.gameObject.SetActive(false);

            RefreshRouteToggles();
        }

        private int MapSlotToObjectiveCode()
        {
            if (_lastTargetKind == 1) // Vessel
                return _objSlot == 0 ? 4 : (_objSlot == 1 ? 5 : 6); // Intercept, Rendezvous, MatchVelocity
            if (_lastTargetKind == 3) // Planet
                return _objSlot == 0 ? 0 : (_objSlot == 1 ? 1 : 3); // Flyby, Orbit (Capture), GravityAssist
            // Moon or default body
            return _objSlot == 0 ? 0 : (_objSlot == 1 ? 1 : 2); // Flyby, Orbit, FreeReturn
        }

        private void RefreshObjectiveButtonsForKind(int kind)
        {
            string[] labels;
            if (kind == 1) labels = new[] { "INTERCEPT", "RENDEZVOUS", "MATCH V" };
            else if (kind == 3) labels = new[] { "FLYBY", "CAPTURE", "GRAVITY ASSIST" };
            else labels = new[] { "FLYBY", "ORBIT", "FREE RETURN" };

            for (int i = 0; i < 3; i++)
                _objLbls[i].text = labels[i];

            RefreshObjectiveVisuals();
        }

        private void RefreshObjectiveVisuals()
        {
            for (int i = 0; i < 3; i++)
                VectorResources.SetSegmentedStyle(_objBgs[i], _objLbls[i], i == _objSlot, VectorResources.AccentFill, VectorResources.Accent);

            int code = MapSlotToObjectiveCode();
            bool isBodyObj = code <= 3;
            _bodyRow1Go.SetActive(isBodyObj);
            _retRowGo.SetActive(code == 2); // FreeReturn
            _assistRowGo.SetActive(code == 3); // GravityAssist
            if (code == 3) RefreshAssistBodyLabel();
        }

        private void RefreshRouteToggles()
        {
            VectorResources.SetSegmentedStyle(_incLockBg, _incLockLbl, _lockInc, VectorResources.AccentFill, VectorResources.Accent);
            _incInp.interactable = _lockInc;
            VectorResources.SetSegmentedStyle(_profEffBg, _profEffLbl, !_fastProfile, VectorResources.OkFill, VectorResources.Ok);
            VectorResources.SetSegmentedStyle(_profFastBg, _profFastLbl, _fastProfile, VectorResources.AmberFill, VectorResources.Amber);

            _repModeLbl.text = _replaceExisting ? "REPLACE #1" : "+ NEW NODE";
            VectorResources.SetButtonStyle(_repModeBg, _repModeLbl,
                _replaceExisting ? VectorResources.AmberFill : VectorResources.Surface1, Color.clear,
                _replaceExisting ? VectorResources.Amber : VectorResources.Fg2);
        }

        private CelestialBody GetSelectedAssistBody()
        {
            CelestialBody prim = FlightGlobals.fetch?.VesselTarget as CelestialBody;
            CelestialBody parent = prim != null ? prim.referenceBody : FlightGlobals.ActiveVessel?.mainBody;
            if (parent == null || parent.orbitingBodies == null || parent.orbitingBodies.Count == 0)
                return null;
            int idx = ((_assistBodyIdx % parent.orbitingBodies.Count) + parent.orbitingBodies.Count) % parent.orbitingBodies.Count;
            return parent.orbitingBodies[idx];
        }

        private void CycleAssistBody(int dir)
        {
            _assistBodyIdx += dir;
            RefreshAssistBodyLabel();
        }

        private void RefreshAssistBodyLabel()
        {
            CelestialBody b = GetSelectedAssistBody();
            _assistBodyLbl.text = b != null ? b.bodyName.ToUpperInvariant() : "--";
        }

        private void OnFindRouteClicked()
        {
            RunMissionRouteInternal(replaceIdx: _replaceExisting ? 0 : -1);
        }

        private void OnRefineExistingClicked()
        {
            RunMissionRouteInternal(replaceIdx: 0);
        }

        private void RunMissionRouteInternal(int replaceIdx)
        {
            int code = MapSlotToObjectiveCode();
            double peM = ParseDouble(_peInp.text, 150.0) * 1000.0;
            double incDeg = ParseDouble(_incInp.text, 0.0);
            double retPeM = ParseDouble(_retPeInp.text, 60.0) * 1000.0;
            CelestialBody sec = code == 3 ? GetSelectedAssistBody() : null;

            bool ok = _mc.FindMissionRoute(
                code, _fastProfile, peM, incDeg, _lockInc, retPeM, sec,
                previewOnly: true, replaceNodeIndex: replaceIdx, out string msg);

            _setStatus?.Invoke(string.IsNullOrEmpty(msg) ? (ok ? "PREVIEW READY" : "NO ROUTE FOUND") : msg, !ok);
            RefreshRouteLive(FlightGlobals.ActiveVessel);
        }

        private void OnApplyPreviewClicked()
        {
            bool ok = _mc.ApplyPreview(out string msg);
            _setStatus?.Invoke(string.IsNullOrEmpty(msg) ? (ok ? "ROUTE APPLIED" : "APPLY FAILED") : msg, !ok);
            if (ok) _onNodesChanged?.Invoke();
            SyncLive(FlightGlobals.ActiveVessel, true);
        }

        private void OnCancelPreviewClicked()
        {
            _mc.CancelPreview();
            _setStatus?.Invoke("PREVIEW CANCELLED", false);
            SyncLive(FlightGlobals.ActiveVessel, true);
        }

        private void RefreshRouteLive(Vessel v)
        {
            bool canU = _mc.CanUndo;
            bool canR = _mc.CanRedo;
            VectorResources.SetButtonStyle(_undoBg, _undoLbl,
                canU ? VectorResources.Surface2 : VectorResources.WellBg, Color.clear,
                canU ? VectorResources.Fg : VectorResources.FgDim);
            VectorResources.SetButtonStyle(_redoBg, _redoLbl,
                canR ? VectorResources.Surface2 : VectorResources.WellBg, Color.clear,
                canR ? VectorResources.Fg : VectorResources.FgDim);

            bool hasPrev = _mc.HasActivePreview;
            int nodeCnt = v?.patchedConicSolver?.maneuverNodes != null ? v.patchedConicSolver.maneuverNodes.Count : 0;

            _routeCommitGo.SetActive(hasPrev);
            _routeRefineBg.gameObject.SetActive(!hasPrev && nodeCnt > 0 && _lastTargetKind >= 2);

            if (hasPrev)
            {
                MoarPreviewSummary p = _mc.GetPreviewSummary();
                _solHdrLbl.text = "ROUTE PREVIEW (EMERALD ON MAP)";
                _solHdrLbl.color = VectorResources.Ok;
                _solTagLbl.text = $"{p.TargetName.ToUpperInvariant()} · {p.NodeCount} {(p.NodeCount == 1 ? "NODE" : "NODES")}";

                _solDepLbl.text = $"DEPART ΔV   {p.DepDv:N0} m/s";
                _solArrLbl.text = p.ArrDv > 0.5 ? $"ARRIVAL ΔV  {p.ArrDv:N0} m/s" : "ARRIVAL ΔV  --";
                _solTotLbl.text = $"TOTAL ΔV    {p.TotalDv:N0} m/s";
                _solTrvLbl.text = p.TravelSec > 1.0 ? $"TRAVEL  {FormatDur(p.TravelSec)}" : "TRAVEL  --";

                if (p.HasEncounter)
                {
                    _solPeIncLbl.text = $"PE {FormatAlt(p.ArrPeAlt)} · INC {p.ArrIncDeg:0.1}°";
                    _solPeIncLbl.color = p.ArrPeAlt < 0.0 ? VectorResources.Danger : VectorResources.Fg;
                    if (p.HasReturnEncounter)
                    {
                        _solLightLbl.text = $"RET PE {FormatAlt(p.RetPeAlt)}";
                        _solLightLbl.color = VectorResources.Ok;
                    }
                    else
                    {
                        string lt = p.ArrSunPhaseDeg < 75.0 ? "DAY" : (p.ArrSunPhaseDeg > 105.0 ? "NIGHT" : "TERM");
                        _solLightLbl.text = $"PE LIGHT: {lt}";
                        _solLightLbl.color = lt == "DAY" ? VectorResources.Amber : VectorResources.Accent;
                    }
                }
                else
                {
                    _solPeIncLbl.text = p.Summary;
                    _solPeIncLbl.color = VectorResources.Fg2;
                    _solLightLbl.text = "";
                }

                if (p.FuelSufficient)
                {
                    _solFuelLbl.text = $"FUEL MARGIN  +{p.FuelMarginDv:N0} m/s";
                    _solFuelLbl.color = VectorResources.Ok;
                }
                else
                {
                    _solFuelLbl.text = $"FUEL SHORT   {p.FuelMarginDv:N0} m/s";
                    _solFuelLbl.color = VectorResources.Danger;
                }
                return;
            }

            // No active preview -> show live Arrival Telemetry of Node #1 if present
            if (nodeCnt > 0)
            {
                MoarArrivalSnapshot a = _mc.GetArrivalTelemetry(0);
                if (a.Valid)
                {
                    _solHdrLbl.text = a.HasEncounter ? $"NODE #1 ENCOUNTER · {a.BodyName.ToUpperInvariant()}" : $"NODE #1 POST-BURN · {a.BodyName.ToUpperInvariant()}";
                    _solHdrLbl.color = a.HasEncounter ? VectorResources.Accent : VectorResources.FgMuted;
                    _solTagLbl.text = a.HasEncounter ? $"V∞ {a.VInfinity:0} m/s" : "";

                    _solDepLbl.text = $"BURN  {FormatDur(a.BurnDurationSec)}";
                    _solArrLbl.text = a.HasEncounter ? $"CAP CIRC {a.CaptureDvCircular:N0} m/s" : $"AP  {(double.IsInfinity(a.ApAltitude) ? "ESC" : FormatAlt(a.ApAltitude))}";
                    _solTotLbl.text = $"PE    {FormatAlt(a.PeAltitude)}";
                    _solTrvLbl.text = $"INC   {a.InclinationDeg:0.1}°";

                    if (a.HasEncounter)
                    {
                        string lt = a.SunPhaseDeg < 75.0 ? "DAY" : (a.SunPhaseDeg > 105.0 ? "NIGHT" : "TERM");
                        _solPeIncLbl.text = $"CAP ELL  {a.CaptureDvElliptical:N0} m/s";
                        _solPeIncLbl.color = VectorResources.Fg2;
                        _solLightLbl.text = $"PE LIGHT: {lt}";
                        _solLightLbl.color = lt == "DAY" ? VectorResources.Amber : VectorResources.Accent;
                    }
                    else
                    {
                        _solPeIncLbl.text = $"START T-{FormatDur(a.PreBurnLeadSec)}";
                        _solPeIncLbl.color = VectorResources.Fg2;
                        _solLightLbl.text = "";
                    }

                    _solFuelLbl.text = a.FuelSufficient ? "FUEL STATUS  OK" : "FUEL SHORT — INSPECT EXEC → BURN";
                    _solFuelLbl.color = a.FuelSufficient ? VectorResources.Ok : VectorResources.Danger;
                    return;
                }
            }

            _solHdrLbl.text = "TRANSFER SOLUTION";
            _solHdrLbl.color = VectorResources.FgMuted;
            _solTagLbl.text = "";
            _solDepLbl.text = "DEPART ΔV   --";
            _solArrLbl.text = "ARRIVAL ΔV  --";
            _solTotLbl.text = "TOTAL ΔV    --";
            _solTrvLbl.text = "TRAVEL  --";
            _solPeIncLbl.text = _lastTargetKind == 0 ? "SELECT TARGET IN MAP VIEW" : "CLICK FIND ROUTE TO PREVIEW";
            _solPeIncLbl.color = VectorResources.FgMuted;
            _solLightLbl.text = "";
            _solFuelLbl.text = "";
        }

        // ==================== MODE 1: LAMBERT (60 FPS NON-DESTRUCTIVE PREVIEW) ====================

        private void BuildLambertPane(Transform p)
        {
            // Top bar (y = 0..20): Auto-Range badge + BEST ΔV + FAST + REV 0/1/2 + ARR toggle
            _lamRangeLbl = VectorResources.CreateText("LamRng", p, "AUTO", 7.3f, VectorResources.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(_lamRangeLbl.rectTransform, 0f, 0f, 76f, 20f);

            VectorResources.CreateButton("LamBest", p, "BEST ΔV", 7.3f, () => RunFindBestLambert(fastMode: false), out var bb, out var bl);
            VectorResources.SetButtonStyle(bb, bl, VectorResources.AccentFill, Color.clear, VectorResources.Accent);
            VectorResources.SetTopLeft(bb.rectTransform, 78f, 0f, 64f, 20f);

            VectorResources.CreateButton("LamFast", p, "FAST", 7.3f, () => RunFindBestLambert(fastMode: true), out var fb, out var fl);
            VectorResources.SetButtonStyle(fb, fl, VectorResources.AmberFill, Color.clear, VectorResources.Amber);
            VectorResources.SetTopLeft(fb.rectTransform, 145f, 0f, 44f, 20f);

            var rl = VectorResources.CreateText("RevL", p, "REV", 7.0f, VectorResources.FgMuted, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
            VectorResources.SetTopLeft(rl.rectTransform, 192f, 0f, 24f, 20f);
            for (int i = 0; i < 3; i++)
            {
                int r = i;
                VectorResources.CreateButton("Rev_" + i, p, i.ToString(), 7.2f, () =>
                {
                    _lamRevs = r;
                    RefreshLambertButtons();
                    _lamDirtyScrub = true;
                }, out _lamRevBgs[i], out _lamRevLbls[i]);
                VectorResources.SetTopLeft(_lamRevBgs[i].rectTransform, 219f + i * 24f, 0f, 22f, 20f);
            }

            VectorResources.CreateButton("LamArr", p, "+ ARRIVAL", 7.2f, () =>
            {
                _lamIncludeArr = !_lamIncludeArr;
                RefreshLambertButtons();
                _lamDirtyScrub = true;
            }, out _lamArrBg, out _lamArrLbl);
            VectorResources.SetTopLeft(_lamArrBg.rectTransform, 344f, 0f, 76f, 20f);

            // Sliders Well (y = 26..136, h = 110)
            var well = VectorResources.CreatePanel("LamWell", p, VectorResources.WellBg, Color.clear, 0f);
            VectorResources.SetTopLeft(well.rectTransform, 0f, 26f, 420f, 110f);
            Transform w = well.transform;

            _lamDepLbl = VectorResources.CreateText("LamDepL", w, "DEPART  +00m", 7.8f, VectorResources.Fg, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(_lamDepLbl.rectTransform, 8f, 6f, 404f, 16f);
            _lamDepSlider = BuildSteppedSlider("LamDepSl", w, 8f, 25f, 404f, v =>
            {
                _lamCurDep = _lamMinDep + (_lamMaxDep - _lamMinDep) * v;
                _lamDepLbl.text = $"DEPART  +{FormatDur(_lamCurDep)}";
                _lamDirtyScrub = true;
            });

            _lamTofLbl = VectorResources.CreateText("LamTofL", w, "TRANSIT  --", 7.8f, VectorResources.Fg, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(_lamTofLbl.rectTransform, 8f, 52f, 404f, 16f);
            _lamTofSlider = BuildSteppedSlider("LamTofSl", w, 8f, 71f, 404f, v =>
            {
                _lamCurTof = _lamMinTof + (_lamMaxTof - _lamMinTof) * v;
                _lamTofLbl.text = $"TRANSIT  {FormatDur(_lamCurTof)}";
                _lamDirtyScrub = true;
            });

            // Preview Telemetry Well (y = 142..212, h = 70)
            var info = VectorResources.CreatePanel("LamInfo", p, VectorResources.WellBg, Color.clear, 0f);
            VectorResources.SetTopLeft(info.rectTransform, 0f, 142f, 420f, 70f);
            Transform ic = info.transform;

            _lamDvLbl = VectorResources.CreateText("LamDv", ic, "DEP --  ·  ARR --  ·  TOT --", 8.0f, VectorResources.Amber, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, true);
            VectorResources.SetTopLeft(_lamDvLbl.rectTransform, 8f, 8f, 404f, 18f);

            _lamMarginLbl = VectorResources.CreateText("LamMrg", ic, "", 7.8f, VectorResources.Ok, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, true);
            VectorResources.SetTopLeft(_lamMarginLbl.rectTransform, 8f, 28f, 404f, 17f);

            _lamSummaryLbl = VectorResources.CreateText("LamSum", ic, "Scrub sliders or click BEST ΔV to preview on Map", 7.4f, VectorResources.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Normal, true);
            VectorResources.SetTopLeft(_lamSummaryLbl.rectTransform, 8f, 48f, 404f, 16f);

            // Commit Strip (y = 219..242)
            _lamCommitGo = VectorResources.CreateUIObject("LamCommit", p);
            VectorResources.SetTopLeft(_lamCommitGo.GetComponent<RectTransform>(), 0f, 219f, 420f, 23f);

            VectorResources.CreateButton("LamApply", _lamCommitGo.transform, "APPLY PREVIEW", 8.0f, OnApplyPreviewClicked, out var ab, out var al);
            VectorResources.SetButtonStyle(ab, al, VectorResources.OkFill, Color.clear, VectorResources.Ok);
            VectorResources.SetTopLeft(ab.rectTransform, 0f, 0f, 278f, 23f);

            VectorResources.CreateButton("LamCan", _lamCommitGo.transform, "CANCEL", 8.0f, OnCancelPreviewClicked, out var cb, out var cl);
            VectorResources.SetButtonStyle(cb, cl, VectorResources.DangerFill, Color.clear, VectorResources.Danger);
            VectorResources.SetTopLeft(cb.rectTransform, 284f, 0f, 136f, 23f);
            _lamCommitGo.SetActive(false);

            RefreshLambertButtons();
        }

        private static Slider BuildSteppedSlider(string name, Transform parent, float x, float y, float w, Action<float> onChanged)
        {
            var slGo = VectorResources.CreateUIObject(name, parent);
            VectorResources.SetTopLeft(slGo.GetComponent<RectTransform>(), x, y, w, 16f);
            var tr = VectorResources.CreatePanel("Track", slGo.transform, VectorResources.Surface2, Color.clear, 0f, true);
            VectorResources.Stretch(tr.rectTransform, 0f, 5f, 0f, 5f);
            var ha = VectorResources.CreateUIObject("HandleArea", slGo.transform);
            VectorResources.Stretch(ha.GetComponent<RectTransform>(), 4f, 0f, 4f, 0f);
            var hi = VectorResources.CreatePanel("Handle", ha.transform, VectorResources.Accent, Color.clear, 0f, true);
            hi.rectTransform.sizeDelta = new Vector2(8f, 14f);

            var sl = slGo.AddComponent<Slider>();
            sl.minValue = 0f;
            sl.maxValue = 1f;
            sl.handleRect = hi.rectTransform;
            sl.onValueChanged.AddListener(v => onChanged?.Invoke(v));
            return sl;
        }

        private void RefreshLambertButtons()
        {
            for (int i = 0; i < 3; i++)
                VectorResources.SetSegmentedStyle(_lamRevBgs[i], _lamRevLbls[i], i == _lamRevs, VectorResources.AccentFill, VectorResources.Accent);

            VectorResources.SetSegmentedStyle(_lamArrBg, _lamArrLbl, _lamIncludeArr, VectorResources.OkFill, VectorResources.Ok);
        }

        private void RefreshLambertLive(Vessel v, bool force)
        {
            string tgtId = FlightGlobals.fetch?.VesselTarget != null ? FlightGlobals.fetch.VesselTarget.GetDisplayName() : string.Empty;
            if (force || tgtId != _lastLambertTargetId)
            {
                _lastLambertTargetId = tgtId;
                if (_mc.ComputeSmartLambertBounds(out double dMin, out double dMax, out double tMin, out double tMax, out _, out int kind))
                {
                    _lamMinDep = dMin; _lamMaxDep = dMax;
                    _lamMinTof = tMin; _lamMaxTof = tMax;
                    _lamCurDep = dMin + (dMax - dMin) * 0.15;
                    _lamCurTof = tMin + (tMax - tMin) * 0.45;
                    _lamDepSlider.SetValueWithoutNotify(0.15f);
                    _lamTofSlider.SetValueWithoutNotify(0.45f);
                    _lamRangeLbl.text = kind == 3 ? "AUTO: PLANET" : (kind == 2 ? "AUTO: MOON" : "AUTO: ORBIT");
                    _lamDepLbl.text = $"DEPART  +{FormatDur(_lamCurDep)}";
                    _lamTofLbl.text = $"TRANSIT  {FormatDur(_lamCurTof)}";
                }
                else
                {
                    _lamRangeLbl.text = "NO TARGET";
                }
            }

            bool hasPrev = _mc.HasActivePreview;
            _lamCommitGo.SetActive(hasPrev);
            if (hasPrev)
            {
                MoarPreviewSummary p = _mc.GetPreviewSummary();
                _lamDvLbl.text = $"DEP {p.DepDv:N0}  ·  ARR {p.ArrDv:N0}  ·  TOT {p.TotalDv:N0} m/s";
                _lamMarginLbl.text = p.FuelSufficient
                    ? $"FUEL MARGIN  +{p.FuelMarginDv:N0} m/s"
                    : $"FUEL SHORT   {p.FuelMarginDv:N0} m/s";
                _lamMarginLbl.color = p.FuelSufficient ? VectorResources.Ok : VectorResources.Danger;
                _lamSummaryLbl.text = p.HasEncounter
                    ? $"{p.TargetName.ToUpperInvariant()} PE {FormatAlt(p.ArrPeAlt)} · INC {p.ArrIncDeg:0.1}°"
                    : p.Summary;
            }
            else
            {
                _lamDvLbl.text = "DEP --  ·  ARR --  ·  TOT --";
                _lamMarginLbl.text = "";
                _lamSummaryLbl.text = "Scrub sliders or click BEST ΔV to preview on Map";
            }
        }

        private void RunLambertPreview()
        {
            var res = _mc.PreviewInteractiveLambert(_replaceExisting ? 0 : -1, _lamCurDep, _lamCurTof, _lamRevs, _lamIncludeArr);
            if (!res.Valid && !string.IsNullOrEmpty(res.StatusMessage))
                _setStatus?.Invoke(res.StatusMessage, true);
            RefreshLambertLive(FlightGlobals.ActiveVessel, false);
        }

        private void RunFindBestLambert(bool fastMode)
        {
            bool ok = _mc.FindBestLambertWindow(
                _replaceExisting ? 0 : -1, fastMode, _lamRevs, _lamIncludeArr,
                _lamMinDep, _lamMaxDep, _lamMinTof, _lamMaxTof,
                out double bDep, out double bTof, out string msg);

            if (ok)
            {
                _lamCurDep = bDep;
                _lamCurTof = bTof;
                float fd = (float)Math.Max(0.0, Math.Min(1.0, (bDep - _lamMinDep) / Math.Max(1.0, _lamMaxDep - _lamMinDep)));
                float ft = (float)Math.Max(0.0, Math.Min(1.0, (bTof - _lamMinTof) / Math.Max(1.0, _lamMaxTof - _lamMinTof)));
                _lamDepSlider.SetValueWithoutNotify(fd);
                _lamTofSlider.SetValueWithoutNotify(ft);
                _lamDepLbl.text = $"DEPART  +{FormatDur(_lamCurDep)}";
                _lamTofLbl.text = $"TRANSIT  {FormatDur(_lamCurTof)}";
            }
            _setStatus?.Invoke(string.IsNullOrEmpty(msg) ? (ok ? "BEST WINDOW PREVIEW" : "NO WINDOW") : msg, !ok);
            RefreshLambertLive(FlightGlobals.ActiveVessel, false);
        }

        // ==================== MODE 2: PHASING (MULTI-ORBIT SCAN) ====================

        private void BuildPhasingPane(Transform p)
        {
            var l = VectorResources.CreateText("ScL", p, "ORBITS", 7.2f, VectorResources.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(l.rectTransform, 0f, 0f, 44f, 20f);

            int[] counts = { 10, 25, 50 };
            for (int i = 0; i < 3; i++)
            {
                int c = counts[i];
                VectorResources.CreateButton("ScO_" + c, p, c.ToString(), 7.3f, () =>
                {
                    _scanMaxOrbits = c;
                    RefreshScanOrbButtons();
                }, out _scanOrbBgs[i], out _scanOrbLbls[i]);
                VectorResources.SetTopLeft(_scanOrbBgs[i].rectTransform, 46f + i * 34f, 0f, 31f, 20f);
            }

            VectorResources.CreateButton("ScRun", p, "SCAN NOW", 7.6f, RunPhasingScan, out var rb, out var rl);
            VectorResources.SetButtonStyle(rb, rl, VectorResources.AccentFill, Color.clear, VectorResources.Accent);
            VectorResources.SetTopLeft(rb.rectTransform, 154f, 0f, 92f, 20f);

            _scanTgtLbl = VectorResources.CreateText("ScTgt", p, "", 7.4f, VectorResources.Fg2, TextAlignmentOptions.MidlineRight, FontStyles.Bold, true);
            VectorResources.SetTopLeft(_scanTgtLbl.rectTransform, 250f, 0f, 170f, 20f);

            var host = VectorResources.CreatePanel("ScHost", p, VectorResources.WellBg, Color.clear, 0f);
            VectorResources.SetTopLeft(host.rectTransform, 0f, 25f, 420f, 219f);
            PopupFrame.CreateOverlayScrollView(host.transform, out _scanListContent);

            RefreshScanOrbButtons();
        }

        private void RefreshScanOrbButtons()
        {
            int[] counts = { 10, 25, 50 };
            for (int i = 0; i < 3; i++)
                VectorResources.SetSegmentedStyle(_scanOrbBgs[i], _scanOrbLbls[i], _scanMaxOrbits == counts[i], VectorResources.AccentFill, VectorResources.Accent);
        }

        private void RunPhasingScan()
        {
            int cnt = _mc.RunMultiOrbitScan(0, _scanMaxOrbits, out string tgtName, out double ms, out string msg);
            _scanTgtLbl.text = cnt > 0 ? $"{tgtName.ToUpperInvariant()} · {ms:0.0}ms" : "";
            _setStatus?.Invoke(msg, cnt == 0);

            for (int i = _scanListContent.childCount - 1; i >= 0; i--)
                UnityEngine.Object.Destroy(_scanListContent.GetChild(i).gameObject);

            if (cnt == 0)
            {
                var empty = VectorResources.CreateUIObject("ScEmp", _scanListContent);
                empty.AddComponent<LayoutElement>().preferredHeight = 28f;
                var el = VectorResources.CreateText("EL", empty.transform, "NO CLOSE APPROACHES FOUND", 7.8f, VectorResources.FgMuted, TextAlignmentOptions.Center);
                VectorResources.Stretch(el.rectTransform);
                return;
            }

            for (int i = 0; i < cnt; i++)
            {
                if (!_mc.GetScanResult(i, out MoarScanCandidate c)) continue;
                int idx = i;
                var row = VectorResources.CreatePanel("ScR_" + i, _scanListContent, VectorResources.Surface1, Color.clear, 0f);
                row.gameObject.AddComponent<LayoutElement>().preferredHeight = 24f;

                string tag = c.InsideSoi ? "SOI" : "CA ";
                var txt = VectorResources.CreateText("SL", row.transform,
                    $"+{c.OrbitNumber,-2}  {tag}  {FormatAlt(c.MissDistance)}  ·  PH {c.PhasingDv:+0.0;-0.0} m/s",
                    7.6f, c.InsideSoi ? VectorResources.Ok : VectorResources.Fg, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, true);
                VectorResources.SetTopLeft(txt.rectTransform, 6f, 2f, 294f, 20f);

                VectorResources.CreateButton("SJ", row.transform, "JUMP", 7.0f, () =>
                {
                    string sm = _mc.ApplyScanCandidate(0, idx, false);
                    _setStatus?.Invoke(sm, false);
                    _onNodesChanged?.Invoke();
                }, out var jb, out _);
                VectorResources.SetTopLeft(jb.rectTransform, 304f, 3f, 46f, 18f);

                VectorResources.CreateButton("SP", row.transform, "PHASE", 7.0f, () =>
                {
                    string sm = _mc.ApplyScanCandidate(0, idx, true);
                    _setStatus?.Invoke(sm, false);
                    _onNodesChanged?.Invoke();
                }, out var pb, out var pl);
                VectorResources.SetButtonStyle(pb, pl, VectorResources.AccentFill, Color.clear, VectorResources.Accent);
                VectorResources.SetTopLeft(pb.rectTransform, 353f, 3f, 48f, 18f);
            }
        }

        // ==================== HELPERS ====================

        private static int DetectTargetKind(Vessel v)
        {
            ITargetable tgt = FlightGlobals.fetch?.VesselTarget;
            if (tgt == null || v?.orbit?.referenceBody == null || tgt.GetOrbit() == null)
                return 0;

            Orbit to = tgt.GetOrbit();
            CelestialBody cur = v.orbit.referenceBody;
            if (ReferenceEquals(to.referenceBody, cur))
                return tgt is CelestialBody ? 2 : 1; // 2 = Moon, 1 = Vessel
            if (cur.referenceBody != null && ReferenceEquals(to.referenceBody, cur.referenceBody) && tgt is CelestialBody)
                return 3; // Planet
            return tgt is CelestialBody ? 2 : 1;
        }

        private void UpdateTargetBadge(Vessel v)
        {
            ITargetable tgt = FlightGlobals.fetch?.VesselTarget;
            if (tgt == null || v?.orbit == null)
            {
                _tgtBadgeLbl.text = "NO TARGET";
                _tgtBadgeLbl.color = VectorResources.FgMuted;
                return;
            }
            string name = tgt.GetDisplayName().ToUpperInvariant();
            Orbit to = tgt.GetOrbit();
            if (to != null && ReferenceEquals(to.referenceBody, v.orbit.referenceBody))
            {
                double relInc = Vector3d.Angle(v.orbit.GetOrbitNormal(), to.GetOrbitNormal());
                _tgtBadgeLbl.text = $"{name} · {relInc:0.1}°";
                _tgtBadgeLbl.color = VectorResources.Accent;
            }
            else
            {
                _tgtBadgeLbl.text = name;
                _tgtBadgeLbl.color = VectorResources.Amber;
            }
        }

        private static double ParseDouble(string s, double fallback)
        {
            if (string.IsNullOrWhiteSpace(s)) return fallback;
            return double.TryParse(s.Replace(',', '.').Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : fallback;
        }

        private static string FormatAlt(double m)
        {
            double a = Math.Abs(m);
            if (a >= 1e9) return $"{m * 1e-9:0.00} Gm";
            if (a >= 1e6) return $"{m * 1e-6:0.0} Mm";
            if (a >= 1e3) return $"{m * 1e-3:0.0} km";
            return $"{m:0} m";
        }

        private static string FormatDur(double sec)
        {
            if (sec < 0.0) sec = 0.0;
            double daySec = KSPUtil.dateTimeFormatter != null && KSPUtil.dateTimeFormatter.Day > 1000 ? KSPUtil.dateTimeFormatter.Day : 86400.0;
            if (sec >= daySec)
            {
                int d = (int)(sec / daySec);
                int h = (int)((sec % daySec) / 3600.0);
                return $"{d}d {h:00}h";
            }
            if (sec >= 3600.0)
            {
                int h = (int)(sec / 3600.0);
                int m = (int)((sec % 3600.0) / 60.0);
                return $"{h}h {m:00}m";
            }
            if (sec >= 60.0)
            {
                int m = (int)(sec / 60.0);
                int s = (int)(sec % 60.0);
                return $"{m}m {s:00}s";
            }
            return $"{sec:0.0}s";
        }
    }
}
