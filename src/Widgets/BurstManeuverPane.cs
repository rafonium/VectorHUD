using System;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using VectorHUD.Core;
using VectorHUD.Integrations;
using VectorHUD.Rendering;
using VectorHUD.Windowing;

namespace VectorHUD.Widgets
{
    /// <summary>
    /// Native VectorHUD matte-vector BURST tab hosted inside FlightPlannerPopup (420x268 fixed footprint, 0px drift):
    /// - Sub 0 OPT:    Burst Multi-SOI Nelder-Mead Auto-Tune (Fine-Tune Pe/Inc, Apollo Free-Return, Assist Chain) + Live Arrival Card.
    /// - Sub 1 SCAN:   Multi-Orbit Encounter Scanner (1..50 orbits) with 1-click JUMP / PHASE rows.
    /// - Sub 2 LAMB:   Real-Time 60 FPS Interactive Gooding Lambert Slider (Same-SOI & Interplanetary, 0..2 revs) + Arrival Match Node.
    /// - Sub 3 FINITE: Multi-Stage RK4 Finite-Burn Telemetry, Map Ghost Toggle, Auto-Compensate, & Auto Periapsis-Kick Splitter.
    /// - Sub 4 CFG:    Burst Engine Master A/B Toggle, SOI Mode (Auto/BSP/Conic), & Live Burst-vs-Stock us/call Telemetry.
    /// Strictly zero per-frame work and zero Stopwatch overhead when closed or on other tabs.
    /// </summary>
    internal sealed class BurstManeuverPane
    {
        private readonly MoarConicsBridge _mc;
        private readonly Action<string, bool> _setStatus;
        private readonly Action _onNodesChanged;

        // Top sub-mode bar + node switcher + Undo/Redo
        private readonly VectorRectGraphic[] _subBgs = new VectorRectGraphic[5];
        private readonly TextMeshProUGUI[] _subLbls = new TextMeshProUGUI[5];
        private readonly GameObject[] _subPanes = new GameObject[5];
        private VectorRectGraphic _ndPrevBg, _ndNextBg, _undoBg, _redoBg;
        private TextMeshProUGUI _ndIdxLbl, _undoLbl, _redoLbl;

        private int _activeSub;
        private int _selectedNodeIdx;
        private bool _tabActive;

        // SUB 0: OPT
        private int _optGoal; // 0=FineTune, 1=FreeReturn, 2=Chain
        private readonly VectorRectGraphic[] _optModeBgs = new VectorRectGraphic[3];
        private readonly TextMeshProUGUI[] _optModeLbls = new TextMeshProUGUI[3];
        private TextMeshProUGUI _optTgtLbl, _optLastLbl;
        private TMP_InputField _optPeInp, _optIncInp, _optRetPeInp, _optChainPeInp;
        private VectorRectGraphic _optUtBg, _optIncBg, _optNewNodeBg;
        private TextMeshProUGUI _optUtLbl, _optIncLbl;
        private bool _optAllowUt = true;
        private bool _optLockInc;
        private GameObject _optFreeRetRow, _optChainRow;
        private TextMeshProUGUI _optRetHomeLbl, _optChainBodyLbl;
        private int _optSecondaryIdx;

        // Arrival Telemetry Card inside OPT
        private TextMeshProUGUI _arrHdrLbl, _arrEtaLbl;
        private TextMeshProUGUI _arrPeVal, _arrApVal, _arrIncVal, _arrVinfVal;
        private TextMeshProUGUI _arrCapCVal, _arrCapEVal, _arrLightVal, _arrBurnVal;

        // SUB 1: SCAN
        private int _scanOrbits = 25;
        private readonly int[] _scanPresets = { 10, 25, 50 };
        private readonly VectorRectGraphic[] _scanPreBgs = new VectorRectGraphic[3];
        private readonly TextMeshProUGUI[] _scanPreLbls = new TextMeshProUGUI[3];
        private TextMeshProUGUI _scanInfoLbl;
        private RectTransform _scanContent;

        // SUB 2: LAMB
        private int _lamRangeIdx = 1; // 0=LEO, 1=MOON, 2=PLANET
        private readonly VectorRectGraphic[] _lamRngBgs = new VectorRectGraphic[3];
        private readonly TextMeshProUGUI[] _lamRngLbls = new TextMeshProUGUI[3];
        private readonly VectorRectGraphic[] _lamRevBgs = new VectorRectGraphic[3];
        private readonly TextMeshProUGUI[] _lamRevLbls = new TextMeshProUGUI[3];
        private VectorRectGraphic _lamLiveBg;
        private TextMeshProUGUI _lamLiveLbl, _lamDepValLbl, _lamTofValLbl, _lamModeLbl;
        private TextMeshProUGUI _lamDepDvVal, _lamArrDvVal, _lamTotDvVal;
        private Slider _lamDepSlider, _lamTofSlider;
        private VectorRectGraphic _lamDepFill, _lamTofFill;
        private float _lamDepHours = 1f, _lamTofHours = 96f;
        private float _lamMaxDepHours = 24f, _lamMaxTofHours = 168f;
        private int _lamRevs;
        private bool _lamLiveScrub;
        private bool _lamDirtyForLive;

        // SUB 3: FINITE
        private VectorRectGraphic _fbGhostBg, _fbProBg, _fbHoldBg;
        private TextMeshProUGUI _fbGhostLbl, _fbProLbl, _fbHoldLbl;
        private TextMeshProUGUI _fbBurnVal, _fbStartVal, _fbGlVal, _fbRk4Val;
        private TextMeshProUGUI _fbPeVal, _fbApVal, _fbFuelVal, _fbWarnVal;
        private readonly double[] _kickDurPresets = { 120.0, 240.0, 360.0, 480.0 };
        private readonly VectorRectGraphic[] _kickDurBgs = new VectorRectGraphic[4];
        private readonly TextMeshProUGUI[] _kickDurLbls = new TextMeshProUGUI[4];
        private readonly int[] _kickCntPresets = { 0, 2, 3, 4, 5 };
        private readonly VectorRectGraphic[] _kickCntBgs = new VectorRectGraphic[5];
        private readonly TextMeshProUGUI[] _kickCntLbls = new TextMeshProUGUI[5];
        private int _desiredKicks;

        // SUB 4: CFG
        private VectorRectGraphic _cfgMasterBg;
        private TextMeshProUGUI _cfgMasterLbl, _cfgEngineLbl, _cfgSummaryLbl;
        private readonly VectorRectGraphic[] _cfgSoiBgs = new VectorRectGraphic[3];
        private readonly TextMeshProUGUI[] _cfgSoiLbls = new TextMeshProUGUI[3];
        private readonly TextMeshProUGUI[] _cfgMetricRows = new TextMeshProUGUI[5];
        private TextMeshProUGUI _cfgExtraRow;

        public int ActiveSubTab => _activeSub;

        public BurstManeuverPane(Transform parent, MoarConicsBridge mc, Action<string, bool> setStatus, Action onNodesChanged)
        {
            _mc = mc;
            _setStatus = setStatus;
            _onNodesChanged = onNodesChanged;

            BuildTopBar(parent);
            for (int i = 0; i < 5; i++)
            {
                _subPanes[i] = VectorResources.CreateUIObject("BSub_" + i, parent);
                VectorResources.SetTopLeft(_subPanes[i].GetComponent<RectTransform>(), 0f, 24f, 420f, 244f);
                _subPanes[i].SetActive(false);
            }

            BuildOptPane(_subPanes[0].transform);
            BuildScanPane(_subPanes[1].transform);
            BuildLambertPane(_subPanes[2].transform);
            BuildFinitePane(_subPanes[3].transform);
            BuildCfgPane(_subPanes[4].transform);

            SwitchSubTab(0);
        }

        public void SetTabActive(bool active)
        {
            _tabActive = active;
            SyncDetailedTimingFlag();
        }

        public void SelectSubTab(int subTab)
        {
            SwitchSubTab(Mathf.Clamp(subTab, 0, 4));
            SyncLive(FlightGlobals.ActiveVessel, force: true);
        }

        private void SyncDetailedTimingFlag()
        {
            _mc?.SetCollectDetailedTimings(_tabActive && _activeSub == 4);
        }

        // ==================== TOP BAR (y = 0..20) ====================

        private void BuildTopBar(Transform p)
        {
            string[] names = { "OPT", "SCAN", "LAMB", "FINITE", "CFG" };
            float[] ws = { 48f, 50f, 52f, 56f, 42f };
            float x = 0f;
            for (int i = 0; i < 5; i++)
            {
                int idx = i;
                VectorResources.CreateButton("BTab_" + i, p, names[i], 7.4f, () =>
                {
                    SwitchSubTab(idx);
                    SyncLive(FlightGlobals.ActiveVessel, force: true);
                }, out _subBgs[i], out _subLbls[i]);
                VectorResources.SetTopLeft(_subBgs[i].rectTransform, x, 0f, ws[i], 20f);
                x += ws[i] + 3f;
            }

            // Right compact node selector + Undo/Redo (x = 272..420)
            VectorResources.CreateButton("BNdPrev", p, "<", 8.0f, () => CycleNode(-1), out _ndPrevBg, out _);
            VectorResources.SetTopLeft(_ndPrevBg.rectTransform, 272f, 0f, 16f, 20f);

            _ndIdxLbl = VectorResources.CreateText("BNdIdx", p, "#0", 7.6f, VectorResources.Fg2, TextAlignmentOptions.Center, FontStyles.Bold);
            VectorResources.SetTopLeft(_ndIdxLbl.rectTransform, 289f, 0f, 36f, 20f);

            VectorResources.CreateButton("BNdNext", p, ">", 8.0f, () => CycleNode(1), out _ndNextBg, out _);
            VectorResources.SetTopLeft(_ndNextBg.rectTransform, 326f, 0f, 16f, 20f);

            VectorResources.CreateButton("BUndo", p, "UND", 7.2f, () =>
            {
                if (_mc != null && _mc.PerformUndo())
                {
                    _setStatus("UNDONE", false);
                    _onNodesChanged?.Invoke();
                    SyncLive(FlightGlobals.ActiveVessel, force: true);
                }
            }, out _undoBg, out _undoLbl);
            VectorResources.SetTopLeft(_undoBg.rectTransform, 348f, 0f, 34f, 20f);

            VectorResources.CreateButton("BRedo", p, "RDO", 7.2f, () =>
            {
                if (_mc != null && _mc.PerformRedo())
                {
                    _setStatus("REDONE", false);
                    _onNodesChanged?.Invoke();
                    SyncLive(FlightGlobals.ActiveVessel, force: true);
                }
            }, out _redoBg, out _redoLbl);
            VectorResources.SetTopLeft(_redoBg.rectTransform, 385f, 0f, 35f, 20f);
        }

        private void SwitchSubTab(int idx)
        {
            _activeSub = idx;
            for (int i = 0; i < 5; i++)
            {
                bool on = i == idx;
                _subPanes[i].SetActive(on);
                VectorResources.SetButtonStyle(_subBgs[i], _subLbls[i],
                    on ? VectorResources.AccentFill : VectorResources.Surface1,
                    on ? VectorResources.Accent : VectorResources.Line,
                    on ? VectorResources.Accent : VectorResources.FgMuted);
            }
            SyncDetailedTimingFlag();
        }

        private void CycleNode(int dir)
        {
            var nodes = FlightGlobals.ActiveVessel?.patchedConicSolver?.maneuverNodes;
            int cnt = nodes != null ? nodes.Count : 0;
            if (cnt <= 1) return;
            _selectedNodeIdx = (_selectedNodeIdx + dir + cnt) % cnt;
            SyncLive(FlightGlobals.ActiveVessel, force: true);
        }

        // ==================== SUB 0: OPT (AUTO-TUNE / FREE-RETURN / CHAIN) ====================

        private void BuildOptPane(Transform p)
        {
            string[] modes = { "FINE-TUNE", "FREE-RET", "CHAIN" };
            float[] ws = { 82f, 78f, 64f };
            float x = 0f;
            for (int i = 0; i < 3; i++)
            {
                int m = i;
                VectorResources.CreateButton("OptM_" + i, p, modes[i], 7.4f, () =>
                {
                    _optGoal = m;
                    RefreshOptControls(FlightGlobals.ActiveVessel);
                }, out _optModeBgs[i], out _optModeLbls[i]);
                VectorResources.SetTopLeft(_optModeBgs[i].rectTransform, x, 0f, ws[i], 20f);
                x += ws[i] + 4f;
            }

            _optTgtLbl = VectorResources.CreateText("OptTgt", p, "TGT: --", 7.8f, VectorResources.Accent, TextAlignmentOptions.MidlineRight, FontStyles.Bold, true);
            VectorResources.SetTopLeft(_optTgtLbl.rectTransform, 236f, 0f, 184f, 20f);

            var well = VectorResources.CreatePanel("OptWell", p, VectorResources.WellBg, VectorResources.Line, 1f);
            VectorResources.SetTopLeft(well.rectTransform, 0f, 24f, 420f, 124f);
            Transform w = well.transform;

            // Row A: Target Pe + Tune UT (4D) + Quick +NODE when empty
            var peL = VectorResources.CreateText("OPeL", w, "TARGET PE (km)", 7.6f, VectorResources.Fg2, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(peL.rectTransform, 8f, 7f, 108f, 20f);
            _optPeInp = VectorResources.CreateInputField("OPeI", w, "150", "km", 8.4f, TMP_InputField.ContentType.DecimalNumber, TextAlignmentOptions.Right);
            VectorResources.SetTopLeft(_optPeInp.GetComponent<RectTransform>(), 120f, 7f, 76f, 20f);

            VectorResources.CreateButton("OptUt", w, "TUNE UT (4D)", 7.3f, () =>
            {
                _optAllowUt = !_optAllowUt;
                RefreshOptControls(FlightGlobals.ActiveVessel);
            }, out _optUtBg, out _optUtLbl);
            VectorResources.SetTopLeft(_optUtBg.rectTransform, 206f, 7f, 102f, 20f);

            VectorResources.CreateButton("OptNew", w, "+ NODE", 7.3f, CreateBlankNode, out _optNewNodeBg, out var nnLbl);
            VectorResources.SetButtonStyle(_optNewNodeBg, nnLbl, VectorResources.Surface1, VectorResources.LineStrong, VectorResources.Fg);
            VectorResources.SetTopLeft(_optNewNodeBg.rectTransform, 344f, 7f, 68f, 20f);

            // Row B: Lock Inc + input + 0° / 90°
            VectorResources.CreateButton("OptInc", w, "LOCK INC (°)", 7.3f, () =>
            {
                _optLockInc = !_optLockInc;
                RefreshOptControls(FlightGlobals.ActiveVessel);
            }, out _optIncBg, out _optIncLbl);
            VectorResources.SetTopLeft(_optIncBg.rectTransform, 8f, 34f, 106f, 20f);

            _optIncInp = VectorResources.CreateInputField("OIncI", w, "0", "°", 8.4f, TMP_InputField.ContentType.DecimalNumber, TextAlignmentOptions.Right);
            VectorResources.SetTopLeft(_optIncInp.GetComponent<RectTransform>(), 120f, 34f, 76f, 20f);

            VectorResources.CreateButton("OInc0", w, "0°", 7.4f, () =>
            {
                _optLockInc = true;
                VectorResources.SetInputTextQuiet(_optIncInp, "0");
                RefreshOptControls(FlightGlobals.ActiveVessel);
            }, out var i0Bg, out _);
            VectorResources.SetTopLeft(i0Bg.rectTransform, 206f, 34f, 38f, 20f);

            VectorResources.CreateButton("OInc90", w, "90°", 7.4f, () =>
            {
                _optLockInc = true;
                VectorResources.SetInputTextQuiet(_optIncInp, "90");
                RefreshOptControls(FlightGlobals.ActiveVessel);
            }, out var i90Bg, out _);
            VectorResources.SetTopLeft(i90Bg.rectTransform, 248f, 34f, 42f, 20f);

            // Row C1: Free-Return Row
            _optFreeRetRow = VectorResources.CreateUIObject("OptFreeRetRow", w);
            VectorResources.SetTopLeft(_optFreeRetRow.GetComponent<RectTransform>(), 8f, 61f, 404f, 22f);
            var rpL = VectorResources.CreateText("ORpL", _optFreeRetRow.transform, "RETURN PE (km)", 7.6f, VectorResources.Fg2, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(rpL.rectTransform, 0f, 0f, 108f, 20f);
            _optRetPeInp = VectorResources.CreateInputField("ORpI", _optFreeRetRow.transform, "60", "km", 8.4f, TMP_InputField.ContentType.DecimalNumber, TextAlignmentOptions.Right);
            VectorResources.SetTopLeft(_optRetPeInp.GetComponent<RectTransform>(), 112f, 0f, 76f, 20f);
            _optRetHomeLbl = VectorResources.CreateText("ORpHome", _optFreeRetRow.transform, "HOME: EARTH", 7.5f, VectorResources.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, true);
            VectorResources.SetTopLeft(_optRetHomeLbl.rectTransform, 198f, 0f, 206f, 20f);

            // Row C2: Gravity-Assist Chain Row
            _optChainRow = VectorResources.CreateUIObject("OptChainRow", w);
            VectorResources.SetTopLeft(_optChainRow.GetComponent<RectTransform>(), 8f, 61f, 404f, 22f);
            var chL = VectorResources.CreateText("OChL", _optChainRow.transform, "NEXT BODY", 7.4f, VectorResources.Fg2, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(chL.rectTransform, 0f, 0f, 74f, 20f);
            VectorResources.CreateButton("ChPrev", _optChainRow.transform, "<", 8.0f, () => CycleSecondaryBody(-1), out var cpBg, out _);
            VectorResources.SetTopLeft(cpBg.rectTransform, 76f, 0f, 18f, 20f);
            var cbBox = VectorResources.CreatePanel("ChBox", _optChainRow.transform, VectorResources.Surface1, VectorResources.Line, 1f);
            VectorResources.SetTopLeft(cbBox.rectTransform, 96f, 0f, 94f, 20f);
            _optChainBodyLbl = VectorResources.CreateText("ChBody", cbBox.transform, "--", 7.6f, VectorResources.Accent, TextAlignmentOptions.Center, FontStyles.Bold, true);
            VectorResources.Stretch(_optChainBodyLbl.rectTransform, 2f, 0f, 2f, 0f);
            VectorResources.CreateButton("ChNext", _optChainRow.transform, ">", 8.0f, () => CycleSecondaryBody(1), out var cnBg, out _);
            VectorResources.SetTopLeft(cnBg.rectTransform, 192f, 0f, 18f, 20f);
            var cpeL = VectorResources.CreateText("OCpeL", _optChainRow.transform, "PE (km)", 7.4f, VectorResources.FgMuted, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
            VectorResources.SetTopLeft(cpeL.rectTransform, 218f, 0f, 48f, 20f);
            _optChainPeInp = VectorResources.CreateInputField("OCpeI", _optChainRow.transform, "200", "km", 8.2f, TMP_InputField.ContentType.DecimalNumber, TextAlignmentOptions.Right);
            VectorResources.SetTopLeft(_optChainPeInp.GetComponent<RectTransform>(), 270f, 0f, 70f, 20f);

            // Row D: Run Button + Result Readout
            VectorResources.CreateButton("OptRun", w, "RUN AUTO-TUNE", 7.8f, OnRunAutoTune, out var runBg, out var runLbl);
            VectorResources.SetButtonStyle(runBg, runLbl, VectorResources.AmberFill, VectorResources.Amber, VectorResources.Amber);
            VectorResources.SetTopLeft(runBg.rectTransform, 8f, 93f, 146f, 22f);

            _optLastLbl = VectorResources.CreateText("OptLast", w, "", 7.5f, VectorResources.Fg2, TextAlignmentOptions.MidlineRight, FontStyles.Bold, true);
            VectorResources.SetTopLeft(_optLastLbl.rectTransform, 160f, 94f, 252f, 20f);

            // Arrival Telemetry Card (y = 152..244, h = 92)
            var arrWell = VectorResources.CreatePanel("ArrWell", p, VectorResources.WellBg, VectorResources.Line, 1f);
            VectorResources.SetTopLeft(arrWell.rectTransform, 0f, 152f, 420f, 92f);
            Transform a = arrWell.transform;

            _arrHdrLbl = VectorResources.CreateText("ArrHdr", a, "ARRIVAL TELEMETRY", 7.3f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold, true);
            VectorResources.SetTopLeft(_arrHdrLbl.rectTransform, 8f, 5f, 230f, 13f);
            _arrEtaLbl = VectorResources.CreateText("ArrEta", a, "--", 7.5f, VectorResources.Fg2, TextAlignmentOptions.Right, FontStyles.Bold, true);
            VectorResources.SetTopLeft(_arrEtaLbl.rectTransform, 242f, 5f, 170f, 13f);

            BuildMetricCell(a, "PE",       8f,   21f, 98f, out _arrPeVal);
            BuildMetricCell(a, "AP",       110f, 21f, 98f, out _arrApVal);
            BuildMetricCell(a, "INC",      212f, 21f, 98f, out _arrIncVal);
            BuildMetricCell(a, "V-INF",    314f, 21f, 98f, out _arrVinfVal);

            BuildMetricCell(a, "CAP CIRC", 8f,   56f, 98f, out _arrCapCVal);
            BuildMetricCell(a, "CAP ELL",  110f, 56f, 98f, out _arrCapEVal);
            BuildMetricCell(a, "LIGHTING", 212f, 56f, 98f, out _arrLightVal);
            BuildMetricCell(a, "BURN",     314f, 56f, 98f, out _arrBurnVal);
        }

        private void OnRunAutoTune()
        {
            Vessel v = FlightGlobals.ActiveVessel;
            CelestialBody primary = ResolvePrimaryTarget(v);
            if (primary == null)
            {
                _setStatus("SET TARGET BODY IN MAP VIEW", true);
                return;
            }
            CelestialBody secondary = _optGoal == 2 ? ResolveSecondaryBody(v, primary) : null;
            double peM = ParseDouble(_optPeInp.text, 150.0) * 1000.0;
            double incDeg = ParseDouble(_optIncInp.text, 0.0);
            double retPeM = ParseDouble(_optGoal == 2 ? _optChainPeInp.text : _optRetPeInp.text, 60.0) * 1000.0;

            var res = _mc.RunAutoTune(_selectedNodeIdx, _optGoal, primary, secondary, peM, incDeg, _optLockInc, retPeM, _optAllowUt);
            _optLastLbl.text = res.HitPrimary
                ? $"PE {FormatAlt(res.AchievedPeAlt)} · INC {res.AchievedIncDeg:0.00}° · {res.ElapsedMs:0.1}ms"
                : $"MISS {FormatAlt(res.AchievedMissDist)} · {res.ElapsedMs:0.1}ms";
            _optLastLbl.color = res.HitPrimary ? VectorResources.Ok : VectorResources.Amber;
            _setStatus(res.StatusMessage, !res.Ok);
            _onNodesChanged?.Invoke();
            SyncLive(v, force: true);
        }

        private void CycleSecondaryBody(int dir)
        {
            Vessel v = FlightGlobals.ActiveVessel;
            CelestialBody primary = ResolvePrimaryTarget(v);
            CelestialBody parent = primary != null ? primary.referenceBody : v?.mainBody;
            int cnt = parent?.orbitingBodies != null ? parent.orbitingBodies.Count : 0;
            if (cnt <= 1) return;
            _optSecondaryIdx = (_optSecondaryIdx + dir + cnt) % cnt;
            RefreshOptControls(v);
        }

        // ==================== SUB 1: SCAN (MULTI-ORBIT SCANNER) ====================

        private void BuildScanPane(Transform p)
        {
            var oLbl = VectorResources.CreateText("ScOL", p, "ORBITS", 7.3f, VectorResources.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(oLbl.rectTransform, 0f, 0f, 44f, 20f);

            for (int i = 0; i < 3; i++)
            {
                int val = _scanPresets[i];
                VectorResources.CreateButton("ScPre_" + i, p, val.ToString(), 7.4f, () =>
                {
                    _scanOrbits = val;
                    RefreshScanPresets();
                }, out _scanPreBgs[i], out _scanPreLbls[i]);
                VectorResources.SetTopLeft(_scanPreBgs[i].rectTransform, 46f + i * 38f, 0f, 35f, 20f);
            }

            _scanInfoLbl = VectorResources.CreateText("ScInf", p, "", 7.4f, VectorResources.Fg2, TextAlignmentOptions.MidlineRight, FontStyles.Bold, true);
            VectorResources.SetTopLeft(_scanInfoLbl.rectTransform, 162f, 0f, 164f, 20f);

            VectorResources.CreateButton("ScRun", p, "SCAN NOW", 7.6f, OnRunScan, out var srBg, out var srLbl);
            VectorResources.SetButtonStyle(srBg, srLbl, VectorResources.AccentFill, VectorResources.Accent, VectorResources.Accent);
            VectorResources.SetTopLeft(srBg.rectTransform, 330f, 0f, 90f, 20f);

            var host = VectorResources.CreatePanel("ScHost", p, VectorResources.WellBg, VectorResources.Line, 1f);
            VectorResources.SetTopLeft(host.rectTransform, 0f, 24f, 420f, 220f);
            PopupFrame.CreateOverlayScrollView(host.transform, out _scanContent);

            RefreshScanPresets();
            RebuildScanRows(0);
        }

        private void RefreshScanPresets()
        {
            for (int i = 0; i < 3; i++)
            {
                bool on = _scanOrbits == _scanPresets[i];
                StyleToggle(_scanPreBgs[i], _scanPreLbls[i], on, VectorResources.Accent, VectorResources.AccentFill);
            }
        }

        private void OnRunScan()
        {
            int count = _mc.RunMultiOrbitScan(_selectedNodeIdx, _scanOrbits, out string tgtName, out double ms, out string msg);
            _scanInfoLbl.text = count > 0 ? $"{tgtName.ToUpperInvariant()} · {ms:0.2}ms" : "";
            RebuildScanRows(count);
            _setStatus(msg, count == 0);
        }

        private void RebuildScanRows(int count)
        {
            for (int i = _scanContent.childCount - 1; i >= 0; i--)
                UnityEngine.Object.Destroy(_scanContent.GetChild(i).gameObject);

            if (count <= 0)
            {
                var empty = VectorResources.CreateUIObject("ScEmpty", _scanContent);
                empty.AddComponent<LayoutElement>().preferredHeight = 28f;
                var l = VectorResources.CreateText("SEL", empty.transform, "SET TARGET IN SAME SOI · CLICK SCAN NOW", 7.6f, VectorResources.FgMuted, TextAlignmentOptions.Center);
                VectorResources.Stretch(l.rectTransform);
                return;
            }

            for (int i = 0; i < count; i++)
            {
                int idx = i;
                if (!_mc.GetScanResult(i, out MoarScanCandidate c)) continue;

                var row = VectorResources.CreatePanel("ScRow_" + i, _scanContent, VectorResources.Surface1, VectorResources.LineSoft, 1f);
                row.gameObject.AddComponent<LayoutElement>().preferredHeight = 24f;

                var orbL = VectorResources.CreateText("OrL", row.transform, $"+{c.OrbitNumber}", 8.0f, VectorResources.Fg, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
                VectorResources.SetTopLeft(orbL.rectTransform, 6f, 2f, 34f, 20f);

                var tagL = VectorResources.CreateText("TgL", row.transform, c.InsideSoi ? "SOI" : "CA", 7.2f,
                    c.InsideSoi ? VectorResources.Ok : VectorResources.FgMuted, TextAlignmentOptions.Center, FontStyles.Bold);
                VectorResources.SetTopLeft(tagL.rectTransform, 42f, 2f, 32f, 20f);

                var distL = VectorResources.CreateText("DsL", row.transform, FormatAlt(c.MissDistance), 8.0f,
                    c.InsideSoi ? VectorResources.Ok : VectorResources.Fg, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
                VectorResources.SetTopLeft(distL.rectTransform, 78f, 2f, 84f, 20f);

                var phL = VectorResources.CreateText("PhL", row.transform, $"PH {c.PhasingDv:+0.0;-0.0} m/s", 7.6f, VectorResources.Amber, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
                VectorResources.SetTopLeft(phL.rectTransform, 166f, 2f, 108f, 20f);

                VectorResources.CreateButton("ScJmp", row.transform, "JUMP", 7.1f, () =>
                {
                    string m = _mc.ApplyScanCandidate(_selectedNodeIdx, idx, false);
                    _setStatus(m, false);
                    _onNodesChanged?.Invoke();
                    SyncLive(FlightGlobals.ActiveVessel, force: true);
                }, out var jb, out _);
                VectorResources.SetTopLeft(jb.rectTransform, 280f, 3f, 56f, 18f);

                VectorResources.CreateButton("ScPhs", row.transform, "PHASE", 7.1f, () =>
                {
                    string m = _mc.ApplyScanCandidate(_selectedNodeIdx, idx, true);
                    _setStatus(m, false);
                    _onNodesChanged?.Invoke();
                    SyncLive(FlightGlobals.ActiveVessel, force: true);
                }, out var pb, out var pl);
                VectorResources.SetButtonStyle(pb, pl, VectorResources.AmberFill, VectorResources.Amber, VectorResources.Amber);
                VectorResources.SetTopLeft(pb.rectTransform, 340f, 3f, 60f, 18f);
            }
        }

        // ==================== SUB 2: LAMB (REAL-TIME 60 FPS LAMBERT) ====================

        private void BuildLambertPane(Transform p)
        {
            string[] rngs = { "LEO", "MOON", "PLANET" };
            float[] rws = { 44f, 52f, 60f };
            float x = 0f;
            for (int i = 0; i < 3; i++)
            {
                int r = i;
                VectorResources.CreateButton("LmRng_" + i, p, rngs[i], 7.3f, () => ApplyLambertPreset(r), out _lamRngBgs[i], out _lamRngLbls[i]);
                VectorResources.SetTopLeft(_lamRngBgs[i].rectTransform, x, 0f, rws[i], 20f);
                x += rws[i] + 3f;
            }

            var rvL = VectorResources.CreateText("RvL", p, "REV", 7.1f, VectorResources.FgMuted, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
            VectorResources.SetTopLeft(rvL.rectTransform, 168f, 0f, 26f, 20f);
            for (int i = 0; i < 3; i++)
            {
                int rv = i;
                VectorResources.CreateButton("LmRev_" + i, p, i.ToString(), 7.4f, () =>
                {
                    _lamRevs = rv;
                    RefreshLambertStyles();
                    if (_lamLiveScrub) _lamDirtyForLive = true;
                }, out _lamRevBgs[i], out _lamRevLbls[i]);
                VectorResources.SetTopLeft(_lamRevBgs[i].rectTransform, 198f + i * 24f, 0f, 22f, 20f);
            }

            VectorResources.CreateButton("LmLive", p, "LIVE 60FPS", 7.3f, () =>
            {
                _lamLiveScrub = !_lamLiveScrub;
                RefreshLambertStyles();
                if (_lamLiveScrub) _lamDirtyForLive = true;
            }, out _lamLiveBg, out _lamLiveLbl);
            VectorResources.SetTopLeft(_lamLiveBg.rectTransform, 330f, 0f, 90f, 20f);

            // Sliders Well (y = 24..148, h = 124)
            var sw = VectorResources.CreatePanel("LamSlWell", p, VectorResources.WellBg, VectorResources.Line, 1f);
            VectorResources.SetTopLeft(sw.rectTransform, 0f, 24f, 420f, 124f);
            Transform s = sw.transform;

            BuildMatteSlider(s, "DEPART", 12f, out _lamDepSlider, out _lamDepFill, out _lamDepValLbl, v =>
            {
                _lamDepHours = v;
                UpdateLambertSliderVisuals();
                if (_lamLiveScrub) _lamDirtyForLive = true;
            });

            BuildMatteSlider(s, "TRANSIT", 54f, out _lamTofSlider, out _lamTofFill, out _lamTofValLbl, v =>
            {
                _lamTofHours = v;
                UpdateLambertSliderVisuals();
                if (_lamLiveScrub) _lamDirtyForLive = true;
            });

            var midSeam = VectorResources.CreatePanel("LmSeam", s, VectorResources.LineSoft, Color.clear, 0f);
            VectorResources.SetTopLeft(midSeam.rectTransform, 8f, 94f, 404f, 1f);

            _lamModeLbl = VectorResources.CreateText("LmMode", s, "SET TARGET IN MAP VIEW", 7.6f, VectorResources.Fg2, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, true);
            VectorResources.SetTopLeft(_lamModeLbl.rectTransform, 8f, 100f, 404f, 18f);

            // Solution & Action Well (y = 152..244, h = 92)
            var resWell = VectorResources.CreatePanel("LamResWell", p, VectorResources.WellBg, VectorResources.Line, 1f);
            VectorResources.SetTopLeft(resWell.rectTransform, 0f, 152f, 420f, 92f);
            Transform rw = resWell.transform;

            BuildMetricCell(rw, "DEPART ΔV",  8f,   8f, 132f, out _lamDepDvVal);
            BuildMetricCell(rw, "ARRIVAL ΔV", 144f, 8f, 132f, out _lamArrDvVal);
            BuildMetricCell(rw, "TOTAL ΔV",   280f, 8f, 132f, out _lamTotDvVal);

            VectorResources.CreateButton("LmApply", rw, "SOLVE & APPLY NODE", 7.8f, () => RunLambertSolve(apply: true, recordUndo: true), out var apBg, out var apLbl);
            VectorResources.SetButtonStyle(apBg, apLbl, VectorResources.AmberFill, VectorResources.Amber, VectorResources.Amber);
            VectorResources.SetTopLeft(apBg.rectTransform, 8f, 58f, 198f, 24f);

            VectorResources.CreateButton("LmArrNode", rw, "+ ARRIVAL MATCH NODE", 7.8f, () =>
            {
                bool ok = _mc.CreateLambertArrivalNode(_selectedNodeIdx, out string msg);
                _setStatus(ok ? msg : "SOLVE LAMBERT FIRST", !ok);
                if (ok) _onNodesChanged?.Invoke();
            }, out var arBg, out var arLbl);
            VectorResources.SetButtonStyle(arBg, arLbl, VectorResources.AccentFill, VectorResources.Accent, VectorResources.Accent);
            VectorResources.SetTopLeft(arBg.rectTransform, 214f, 58f, 198f, 24f);

            ApplyLambertPreset(1);
        }

        private void ApplyLambertPreset(int idx)
        {
            _lamRangeIdx = idx;
            if (idx == 0) { _lamMaxDepHours = 4f; _lamMaxTofHours = 6f; _lamDepHours = 0.25f; _lamTofHours = 1.5f; }
            else if (idx == 1) { _lamMaxDepHours = 24f; _lamMaxTofHours = 168f; _lamDepHours = 1f; _lamTofHours = 96f; }
            else { _lamMaxDepHours = 720f; _lamMaxTofHours = 9600f; _lamDepHours = 24f; _lamTofHours = 4800f; }

            _lamDepSlider.minValue = 0.05f;
            _lamDepSlider.maxValue = _lamMaxDepHours;
            _lamDepSlider.SetValueWithoutNotify(_lamDepHours);

            _lamTofSlider.minValue = 0.1f;
            _lamTofSlider.maxValue = _lamMaxTofHours;
            _lamTofSlider.SetValueWithoutNotify(_lamTofHours);

            UpdateLambertSliderVisuals();
            RefreshLambertStyles();
            if (_lamLiveScrub) _lamDirtyForLive = true;
        }

        private void UpdateLambertSliderVisuals()
        {
            float dn = Mathf.InverseLerp(_lamDepSlider.minValue, _lamDepSlider.maxValue, _lamDepHours);
            _lamDepFill.ProgressEnd = dn;
            _lamDepFill.SetVerticesDirty();
            _lamDepValLbl.text = "+" + FormatHoursCompact(_lamDepHours);

            float tn = Mathf.InverseLerp(_lamTofSlider.minValue, _lamTofSlider.maxValue, _lamTofHours);
            _lamTofFill.ProgressEnd = tn;
            _lamTofFill.SetVerticesDirty();
            _lamTofValLbl.text = FormatHoursCompact(_lamTofHours);
        }

        private void RefreshLambertStyles()
        {
            for (int i = 0; i < 3; i++)
                StyleToggle(_lamRngBgs[i], _lamRngLbls[i], i == _lamRangeIdx, VectorResources.Accent, VectorResources.AccentFill);
            for (int i = 0; i < 3; i++)
                StyleToggle(_lamRevBgs[i], _lamRevLbls[i], i == _lamRevs, VectorResources.Amber, VectorResources.AmberFill);
            StyleToggle(_lamLiveBg, _lamLiveLbl, _lamLiveScrub, VectorResources.Ok, VectorResources.OkFill);
        }

        private void RunLambertSolve(bool apply, bool recordUndo)
        {
            var res = _mc.SolveInteractiveLambert(_selectedNodeIdx, _lamDepHours * 3600.0, _lamTofHours * 3600.0, _lamRevs, apply, recordUndo);
            if (res.Valid)
            {
                _lamDepDvVal.text = $"{res.DepDv:N1} m/s";
                _lamDepDvVal.color = VectorResources.Amber;
                _lamArrDvVal.text = $"{res.ArrDv:N1} m/s";
                _lamArrDvVal.color = VectorResources.Accent;
                _lamTotDvVal.text = $"{(res.DepDv + res.ArrDv):N1} m/s";
                _lamTotDvVal.color = VectorResources.Ok;
                if (recordUndo)
                {
                    _setStatus($"LAMBERT APPLIED ({res.DepDv:0.1} m/s)", false);
                    _onNodesChanged?.Invoke();
                }
            }
            else
            {
                _lamDepDvVal.text = _lamArrDvVal.text = _lamTotDvVal.text = "--";
                if (recordUndo) _setStatus(res.StatusMessage, true);
            }
        }

        // ==================== SUB 3: FINITE (RK4 + PE-KICK SPLITTER) ====================

        private void BuildFinitePane(Transform p)
        {
            VectorResources.CreateButton("FbGhost", p, "MAP GHOST", 7.3f, () =>
            {
                _mc.ShowFiniteBurnGhost = !_mc.ShowFiniteBurnGhost;
                RefreshFiniteControls(FlightGlobals.ActiveVessel);
            }, out _fbGhostBg, out _fbGhostLbl);
            VectorResources.SetTopLeft(_fbGhostBg.rectTransform, 0f, 0f, 84f, 20f);

            VectorResources.CreateButton("FbPro", p, "PROGRADE", 7.3f, () =>
            {
                _mc.FiniteBurnSteeringMode = 0;
                RefreshFiniteControls(FlightGlobals.ActiveVessel);
            }, out _fbProBg, out _fbProLbl);
            VectorResources.SetTopLeft(_fbProBg.rectTransform, 92f, 0f, 84f, 20f);

            VectorResources.CreateButton("FbHold", p, "HOLD NODE", 7.3f, () =>
            {
                _mc.FiniteBurnSteeringMode = 1;
                RefreshFiniteControls(FlightGlobals.ActiveVessel);
            }, out _fbHoldBg, out _fbHoldLbl);
            VectorResources.SetTopLeft(_fbHoldBg.rectTransform, 180f, 0f, 86f, 20f);

            VectorResources.CreateButton("FbComp", p, "COMPENSATE", 7.5f, () =>
            {
                bool ok = _mc.RunFiniteBurnCompensate(_selectedNodeIdx, out string msg);
                _setStatus(msg, !ok);
                _onNodesChanged?.Invoke();
                SyncLive(FlightGlobals.ActiveVessel, force: true);
            }, out var compBg, out var compLbl);
            VectorResources.SetButtonStyle(compBg, compLbl, VectorResources.AmberFill, VectorResources.Amber, VectorResources.Amber);
            VectorResources.SetTopLeft(compBg.rectTransform, 314f, 0f, 106f, 20f);

            // RK4 Telemetry Card (y = 24..118, h = 94)
            var fbWell = VectorResources.CreatePanel("FbWell", p, VectorResources.WellBg, VectorResources.Line, 1f);
            VectorResources.SetTopLeft(fbWell.rectTransform, 0f, 24f, 420f, 94f);
            Transform fw = fbWell.transform;

            BuildMetricCell(fw, "BURN TIME",  8f,   8f, 98f, out _fbBurnVal);
            BuildMetricCell(fw, "START T-",   110f, 8f, 98f, out _fbStartVal);
            BuildMetricCell(fw, "GRAV LOSS",  212f, 8f, 98f, out _fbGlVal);
            BuildMetricCell(fw, "RK4 SOLVE",  314f, 8f, 98f, out _fbRk4Val);

            BuildMetricCell(fw, "FINITE PE",  8f,   50f, 98f, out _fbPeVal);
            BuildMetricCell(fw, "FINITE AP",  110f, 50f, 98f, out _fbApVal);
            BuildMetricCell(fw, "FUEL",       212f, 50f, 98f, out _fbFuelVal);
            BuildMetricCell(fw, "CLEARANCE",  314f, 50f, 98f, out _fbWarnVal);

            // Periapsis-Kick Splitter Card (y = 124..244, h = 120)
            var pkWell = VectorResources.CreatePanel("PkWell", p, VectorResources.WellBg, VectorResources.Line, 1f);
            VectorResources.SetTopLeft(pkWell.rectTransform, 0f, 124f, 420f, 120f);
            Transform kw = pkWell.transform;

            var pkHdr = VectorResources.CreateText("PkHdr", kw, "PERIAPSIS-KICK SPLITTER", 7.5f, VectorResources.Accent, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(pkHdr.rectTransform, 8f, 6f, 240f, 14f);

            var mdL = VectorResources.CreateText("MdL", kw, "MAX / KICK", 7.4f, VectorResources.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(mdL.rectTransform, 8f, 28f, 74f, 20f);
            string[] durNames = { "2m", "4m", "6m", "8m" };
            for (int i = 0; i < 4; i++)
            {
                double sec = _kickDurPresets[i];
                VectorResources.CreateButton("PkD_" + i, kw, durNames[i], 7.4f, () =>
                {
                    _mc.MaxKickBurnSeconds = sec;
                    RefreshFiniteControls(FlightGlobals.ActiveVessel);
                }, out _kickDurBgs[i], out _kickDurLbls[i]);
                VectorResources.SetTopLeft(_kickDurBgs[i].rectTransform, 86f + i * 54f, 28f, 50f, 20f);
            }

            var kcL = VectorResources.CreateText("KcL", kw, "KICKS", 7.4f, VectorResources.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(kcL.rectTransform, 8f, 56f, 74f, 20f);
            string[] cntNames = { "AUTO", "2", "3", "4", "5" };
            for (int i = 0; i < 5; i++)
            {
                int k = _kickCntPresets[i];
                VectorResources.CreateButton("PkK_" + i, kw, cntNames[i], 7.4f, () =>
                {
                    _desiredKicks = k;
                    RefreshFiniteControls(FlightGlobals.ActiveVessel);
                }, out _kickCntBgs[i], out _kickCntLbls[i]);
                VectorResources.SetTopLeft(_kickCntBgs[i].rectTransform, 86f + i * 54f, 56f, 50f, 20f);
            }

            VectorResources.CreateButton("PkSplit", kw, "SPLIT INTO PERIAPSIS KICKS", 7.8f, () =>
            {
                bool ok = _mc.RunSplitPeriapsisKicks(_selectedNodeIdx, _desiredKicks, out string msg);
                _setStatus(msg, !ok);
                if (ok) _selectedNodeIdx = 0;
                _onNodesChanged?.Invoke();
                SyncLive(FlightGlobals.ActiveVessel, force: true);
            }, out var spBg, out var spLbl);
            VectorResources.SetButtonStyle(spBg, spLbl, VectorResources.AccentFill, VectorResources.Accent, VectorResources.Accent);
            VectorResources.SetTopLeft(spBg.rectTransform, 8f, 88f, 260f, 24f);
        }

        // ==================== SUB 4: CFG (BURST ENGINE & A/B TELEMETRY) ====================

        private void BuildCfgPane(Transform p)
        {
            VectorResources.CreateButton("CfgMaster", p, "BURST ON", 7.5f, () =>
            {
                _mc.MasterEnabled = !_mc.MasterEnabled;
                RefreshCfgPane();
            }, out _cfgMasterBg, out _cfgMasterLbl);
            VectorResources.SetTopLeft(_cfgMasterBg.rectTransform, 0f, 0f, 94f, 20f);

            var sL = VectorResources.CreateText("CSL", p, "SOI", 7.2f, VectorResources.FgMuted, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
            VectorResources.SetTopLeft(sL.rectTransform, 100f, 0f, 26f, 20f);
            string[] soiNames = { "AUTO", "BSP", "CONIC" };
            for (int i = 0; i < 3; i++)
            {
                int m = i;
                VectorResources.CreateButton("CSoi_" + i, p, soiNames[i], 7.3f, () =>
                {
                    _mc.SoiSolverMode = m;
                    RefreshCfgPane();
                }, out _cfgSoiBgs[i], out _cfgSoiLbls[i]);
                VectorResources.SetTopLeft(_cfgSoiBgs[i].rectTransform, 130f + i * 54f, 0f, 51f, 20f);
            }

            VectorResources.CreateButton("CRst", p, "RESET", 7.3f, () =>
            {
                _mc.ResetStats();
                RefreshCfgPane();
            }, out var rBg, out _);
            VectorResources.SetTopLeft(rBg.rectTransform, 306f, 0f, 54f, 20f);

            VectorResources.CreateButton("CSav", p, "SAVE", 7.3f, () =>
            {
                _mc.SaveSettings();
                _setStatus("MOARCONICS SETTINGS SAVED", false);
            }, out var svBg, out var svLbl);
            VectorResources.SetButtonStyle(svBg, svLbl, VectorResources.OkFill, VectorResources.Ok, VectorResources.Ok);
            VectorResources.SetTopLeft(svBg.rectTransform, 364f, 0f, 56f, 20f);

            var infoWell = VectorResources.CreatePanel("CfgInfo", p, VectorResources.WellBg, VectorResources.Line, 1f);
            VectorResources.SetTopLeft(infoWell.rectTransform, 0f, 24f, 420f, 40f);
            _cfgEngineLbl = VectorResources.CreateText("CfgEng", infoWell.transform, "KSPBURST AVX2", 8.0f, VectorResources.Ok, TextAlignmentOptions.Left, FontStyles.Bold, true);
            VectorResources.SetTopLeft(_cfgEngineLbl.rectTransform, 8f, 4f, 404f, 15f);
            _cfgSummaryLbl = VectorResources.CreateText("CfgSum", infoWell.transform, "--", 7.3f, VectorResources.Fg2, TextAlignmentOptions.Left, FontStyles.Normal, true);
            VectorResources.SetTopLeft(_cfgSummaryLbl.rectTransform, 8f, 21f, 404f, 15f);

            var tblWell = VectorResources.CreatePanel("CfgTbl", p, VectorResources.WellBg, VectorResources.Line, 1f);
            VectorResources.SetTopLeft(tblWell.rectTransform, 0f, 68f, 420f, 176f);
            Transform tw = tblWell.transform;

            var hdr = VectorResources.CreateText("TblH", tw, "SOLVER            BURST (µs / CALLS)      STOCK (µs / CALLS)", 7.1f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(hdr.rectTransform, 8f, 6f, 404f, 14f);

            var sep = VectorResources.CreatePanel("TblS", tw, VectorResources.LineSoft, Color.clear, 0f);
            VectorResources.SetTopLeft(sep.rectTransform, 8f, 22f, 404f, 1f);

            for (int i = 0; i < 5; i++)
            {
                _cfgMetricRows[i] = VectorResources.CreateText("CRow_" + i, tw, "--", 7.6f, VectorResources.Fg, TextAlignmentOptions.MidlineLeft, FontStyles.Normal, true);
                VectorResources.SetTopLeft(_cfgMetricRows[i].rectTransform, 8f, 27f + i * 24f, 404f, 20f);
            }

            var sep2 = VectorResources.CreatePanel("TblS2", tw, VectorResources.LineSoft, Color.clear, 0f);
            VectorResources.SetTopLeft(sep2.rectTransform, 8f, 148f, 404f, 1f);

            _cfgExtraRow = VectorResources.CreateText("CExtra", tw, "--", 7.2f, VectorResources.Accent, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, true);
            VectorResources.SetTopLeft(_cfgExtraRow.rectTransform, 8f, 153f, 404f, 18f);
        }

        // ==================== LIVE UPDATES ====================

        public void UpdateEveryFrame()
        {
            if (!_tabActive || _activeSub != 2 || !_lamLiveScrub || !_lamDirtyForLive)
                return;
            _lamDirtyForLive = false;
            RunLambertSolve(apply: true, recordUndo: false);
        }

        public void SyncLive(Vessel v, bool force)
        {
            if (_mc == null || !_mc.IsInstalled) return;

            var nodes = v?.patchedConicSolver?.maneuverNodes;
            int cnt = nodes != null ? nodes.Count : 0;
            _selectedNodeIdx = cnt > 0 ? Mathf.Clamp(_selectedNodeIdx, 0, cnt - 1) : 0;

            _ndIdxLbl.text = cnt > 0 ? $"#{_selectedNodeIdx + 1}/{cnt}" : "NONE";
            _ndIdxLbl.color = cnt > 0 ? VectorResources.Amber : VectorResources.FgMuted;
            _ndPrevBg.gameObject.SetActive(cnt > 1);
            _ndNextBg.gameObject.SetActive(cnt > 1);

            StyleToggle(_undoBg, _undoLbl, _mc.CanUndo, VectorResources.Accent, VectorResources.AccentFill);
            StyleToggle(_redoBg, _redoLbl, _mc.CanRedo, VectorResources.Accent, VectorResources.AccentFill);

            switch (_activeSub)
            {
                case 0: RefreshOptControls(v); RefreshArrivalCard(); break;
                case 2: RefreshLambertHeader(v); break;
                case 3: RefreshFiniteControls(v); break;
                case 4: RefreshCfgPane(); break;
            }
        }

        private void RefreshOptControls(Vessel v)
        {
            for (int i = 0; i < 3; i++)
                StyleToggle(_optModeBgs[i], _optModeLbls[i], i == _optGoal, VectorResources.Amber, VectorResources.AmberFill);

            StyleToggle(_optUtBg, _optUtLbl, _optAllowUt, VectorResources.Accent, VectorResources.AccentFill);
            StyleToggle(_optIncBg, _optIncLbl, _optLockInc, VectorResources.Accent, VectorResources.AccentFill);

            var nodes = v?.patchedConicSolver?.maneuverNodes;
            bool hasNode = nodes != null && nodes.Count > 0;
            _optNewNodeBg.gameObject.SetActive(!hasNode);

            CelestialBody primary = ResolvePrimaryTarget(v);
            _optTgtLbl.text = primary != null ? $"TGT: {primary.bodyName.ToUpperInvariant()}" : "TGT: SELECT BODY";

            _optFreeRetRow.SetActive(_optGoal == 1);
            _optChainRow.SetActive(_optGoal == 2);

            if (_optGoal == 1)
            {
                string home = v?.mainBody != null ? v.mainBody.bodyName.ToUpperInvariant() : "HOME";
                _optRetHomeLbl.text = "RETURN → " + home;
            }
            else if (_optGoal == 2)
            {
                CelestialBody sec = ResolveSecondaryBody(v, primary);
                _optChainBodyLbl.text = sec != null ? sec.bodyName.ToUpperInvariant() : "--";
            }
        }

        private void RefreshArrivalCard()
        {
            var a = _mc.GetArrivalTelemetry(_selectedNodeIdx);
            if (!a.Valid)
            {
                _arrHdrLbl.text = "NO MANEUVER NODE";
                _arrHdrLbl.color = VectorResources.FgMuted;
                _arrEtaLbl.text = "--";
                _arrPeVal.text = _arrApVal.text = _arrIncVal.text = _arrVinfVal.text = "--";
                _arrCapCVal.text = _arrCapEVal.text = _arrLightVal.text = _arrBurnVal.text = "--";
                return;
            }

            _arrHdrLbl.text = a.HasEncounter
                ? $"ENCOUNTER · {a.BodyName.ToUpperInvariant()}"
                : $"POST-BURN · {a.BodyName.ToUpperInvariant()}";
            _arrHdrLbl.color = a.HasEncounter ? VectorResources.Ok : VectorResources.Accent;

            double eta = Math.Max(0.0, a.ArrivalUT - Planetarium.GetUniversalTime());
            _arrEtaLbl.text = a.HasEncounter ? "ETA +" + FormatDuration(eta) : (a.FuelSufficient ? "FUEL OK" : "SHORT ΔV");
            _arrEtaLbl.color = a.FuelSufficient ? VectorResources.Fg2 : VectorResources.Danger;

            _arrPeVal.text = FormatAlt(a.PeAltitude);
            _arrPeVal.color = a.PeAltitude < 0.0 ? VectorResources.Danger : VectorResources.Fg;
            _arrApVal.text = double.IsInfinity(a.ApAltitude) ? "ESCAPE" : FormatAlt(a.ApAltitude);
            _arrIncVal.text = $"{a.InclinationDeg:0.00}°";
            _arrVinfVal.text = a.VInfinity > 0.1 ? $"{a.VInfinity:0} m/s" : "--";

            _arrCapCVal.text = a.HasEncounter ? $"{a.CaptureDvCircular:N0} m/s" : "--";
            _arrCapCVal.color = a.HasEncounter ? VectorResources.Amber : VectorResources.FgMuted;
            _arrCapEVal.text = a.HasEncounter ? $"{a.CaptureDvElliptical:N0} m/s" : "--";

            if (a.HasEncounter)
            {
                string lt = a.SunPhaseDeg < 75.0 ? "DAY" : (a.SunPhaseDeg > 105.0 ? "NIGHT" : "TERM");
                _arrLightVal.text = $"{lt} {a.SunPhaseDeg:0}°";
                _arrLightVal.color = a.SunPhaseDeg < 75.0 ? VectorResources.Ok : (a.SunPhaseDeg > 105.0 ? VectorResources.FgMuted : VectorResources.Amber);
            }
            else
            {
                _arrLightVal.text = "--";
                _arrLightVal.color = VectorResources.FgMuted;
            }

            _arrBurnVal.text = a.BurnDurationSec > 0.01 ? FormatDuration(a.BurnDurationSec) : "--";
            _arrBurnVal.color = a.FuelSufficient ? VectorResources.Fg : VectorResources.Danger;
        }

        private void RefreshLambertHeader(Vessel v)
        {
            ITargetable tgt = FlightGlobals.fetch?.VesselTarget;
            if (tgt == null || tgt.GetOrbit() == null || v?.orbit == null)
            {
                _lamModeLbl.text = "TARGET A BODY OR VESSEL IN MAP VIEW";
                _lamModeLbl.color = VectorResources.FgMuted;
                return;
            }

            Orbit to = tgt.GetOrbit();
            if (to.referenceBody == v.orbit.referenceBody)
            {
                _lamModeLbl.text = $"SAME-SOI RENDEZVOUS → {tgt.GetDisplayName().ToUpperInvariant()}";
                _lamModeLbl.color = VectorResources.Accent;
            }
            else if (v.orbit.referenceBody?.referenceBody != null && to.referenceBody == v.orbit.referenceBody.referenceBody)
            {
                _lamModeLbl.text = $"INTERPLANETARY → {tgt.GetDisplayName().ToUpperInvariant()}";
                _lamModeLbl.color = VectorResources.Amber;
            }
            else
            {
                _lamModeLbl.text = $"TARGET {tgt.GetDisplayName().ToUpperInvariant()} NOT IN CURRENT OR PARENT SOI";
                _lamModeLbl.color = VectorResources.Danger;
            }
        }

        private void RefreshFiniteControls(Vessel v)
        {
            StyleToggle(_fbGhostBg, _fbGhostLbl, _mc.ShowFiniteBurnGhost, VectorResources.Accent, VectorResources.AccentFill);
            int steer = _mc.FiniteBurnSteeringMode;
            StyleToggle(_fbProBg, _fbProLbl, steer == 0, VectorResources.Ok, VectorResources.OkFill);
            StyleToggle(_fbHoldBg, _fbHoldLbl, steer == 1, VectorResources.Amber, VectorResources.AmberFill);

            double maxKick = _mc.MaxKickBurnSeconds;
            for (int i = 0; i < 4; i++)
                StyleToggle(_kickDurBgs[i], _kickDurLbls[i], Math.Abs(maxKick - _kickDurPresets[i]) < 5.0, VectorResources.Accent, VectorResources.AccentFill);

            for (int i = 0; i < 5; i++)
                StyleToggle(_kickCntBgs[i], _kickCntLbls[i], _desiredKicks == _kickCntPresets[i], VectorResources.Amber, VectorResources.AmberFill);

            var fb = _mc.GetFiniteBurnTelemetry(_selectedNodeIdx);
            if (!fb.Valid)
            {
                _fbBurnVal.text = _fbStartVal.text = _fbGlVal.text = _fbRk4Val.text = "--";
                _fbPeVal.text = _fbApVal.text = _fbFuelVal.text = _fbWarnVal.text = "--";
                return;
            }

            _fbBurnVal.text = FormatDuration(fb.TotalBurnSec);
            _fbStartVal.text = "T-" + FormatDuration(fb.PreBurnSec);
            _fbGlVal.text = $"{fb.GravLossDv:0.1} m/s";
            _fbGlVal.color = fb.GravLossDv >= 50.0 ? VectorResources.Amber : VectorResources.Ok;
            _fbRk4Val.text = $"{fb.Rk4Ms:0.2} ms";

            _fbPeVal.text = FormatAlt(fb.PostPeAlt);
            _fbPeVal.color = fb.ImpactWarning ? VectorResources.Danger : VectorResources.Fg;
            _fbApVal.text = double.IsInfinity(fb.PostApAlt) ? "ESCAPE" : FormatAlt(fb.PostApAlt);
            _fbFuelVal.text = fb.FuelSufficient ? "OK" : "SHORT";
            _fbFuelVal.color = fb.FuelSufficient ? VectorResources.Ok : VectorResources.Danger;
            _fbWarnVal.text = fb.ImpactWarning ? "IMPACT!" : "NOMINAL";
            _fbWarnVal.color = fb.ImpactWarning ? VectorResources.Danger : VectorResources.Ok;
        }

        private void RefreshCfgPane()
        {
            var s = _mc.GetPerfSnapshot();
            _cfgMasterLbl.text = s.MasterEnabled ? "BURST ON" : "STOCK A/B";
            StyleToggle(_cfgMasterBg, _cfgMasterLbl, s.MasterEnabled, VectorResources.Ok, VectorResources.OkFill);

            int mode = _mc.SoiSolverMode;
            for (int i = 0; i < 3; i++)
                StyleToggle(_cfgSoiBgs[i], _cfgSoiLbls[i], i == mode, VectorResources.Accent, VectorResources.AccentFill);

            _cfgEngineLbl.text = s.AllBurstActive ? "ALL 14 KERNELS ACTIVE · LLVM-12 AVX2 NATIVE" : "MANAGED FALLBACK (BURST INACTIVE)";
            _cfgEngineLbl.color = s.AllBurstActive ? VectorResources.Ok : VectorResources.Amber;
            _cfgSummaryLbl.text = $"SOI: {s.SoiDesc}  ·  BODIES: {s.CachedBodies}  ·  MJ PORKCHOP: {(s.MjPorkchopHooked ? "AVX2" : "OFF")}";

            _cfgMetricRows[0].text = FormatPerfRow("CalculatePatch", s.CpBurstUs, s.CpBurstCalls, s.CpStockUs, s.CpStockCalls);
            _cfgMetricRows[1].text = FormatPerfRow("FindClosestPts", s.FcpBurstUs, s.FcpBurstCalls, s.FcpStockUs, s.FcpStockCalls);
            _cfgMetricRows[2].text = FormatPerfRow("ClosestAppr",    s.CaBurstUs, s.CaBurstCalls, s.CaStockUs, s.CaStockCalls);
            _cfgMetricRows[3].text = FormatPerfRow("SolveSOI",       s.SoiBurstUs, s.SoiBurstCalls, s.SoiStockUs, s.SoiStockCalls);
            _cfgMetricRows[4].text = FormatPerfRow("NextCloseAppr",  s.NcaBurstUs, s.NcaBurstCalls, s.NcaStockUs, s.NcaStockCalls);

            _cfgExtraRow.text = $"OPT {s.OptRuns} ({s.LastOptMs:0.1}ms) · SCAN {s.ScanRuns} ({s.LastScanMs:0.2}ms) · RK4 {s.Rk4Runs} ({s.LastRk4Ms:0.2}ms) · PORK {s.PorkGrids} ({s.LastPorkMs:0.1}ms)";
        }

        // ==================== HELPERS ====================

        private void CreateBlankNode()
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (v?.patchedConicSolver == null) return;
            _mc?.RecordUndoBeforeEdit(_selectedNodeIdx);
            double ut = Planetarium.GetUniversalTime() + 120.0;
            ManeuverNode n = v.patchedConicSolver.AddManeuverNode(ut);
            n.OnGizmoUpdated(Vector3d.zero, ut);
            _selectedNodeIdx = Math.Max(0, v.patchedConicSolver.maneuverNodes.IndexOf(n));
            _onNodesChanged?.Invoke();
            SyncLive(v, force: true);
        }

        private static CelestialBody ResolvePrimaryTarget(Vessel v)
        {
            if (FlightGlobals.fetch?.VesselTarget is CelestialBody cb) return cb;
            if (v?.mainBody?.orbitingBodies != null && v.mainBody.orbitingBodies.Count > 0)
                return v.mainBody.orbitingBodies[0];
            return null;
        }

        private CelestialBody ResolveSecondaryBody(Vessel v, CelestialBody primary)
        {
            CelestialBody parent = primary != null ? primary.referenceBody : v?.mainBody;
            if (parent?.orbitingBodies == null || parent.orbitingBodies.Count == 0) return null;
            int idx = Mathf.Clamp(_optSecondaryIdx, 0, parent.orbitingBodies.Count - 1);
            return parent.orbitingBodies[idx];
        }

        private static void BuildMetricCell(Transform parent, string label, float x, float y, float w, out TextMeshProUGUI valLbl)
        {
            var k = VectorResources.CreateText("K_" + label, parent, label, 6.8f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(k.rectTransform, x, y, w, 12f);
            valLbl = VectorResources.CreateText("V_" + label, parent, "--", 8.6f, VectorResources.Fg, TextAlignmentOptions.Left, FontStyles.Bold, true);
            VectorResources.SetTopLeft(valLbl.rectTransform, x, y + 12f, w, 18f);
        }

        private static void BuildMatteSlider(
            Transform parent, string label, float y,
            out Slider slider, out VectorRectGraphic fill, out TextMeshProUGUI valLbl, Action<float> onChanged)
        {
            var lbl = VectorResources.CreateText("SL_" + label, parent, label, 7.4f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(lbl.rectTransform, 8f, y, 76f, 14f);

            valLbl = VectorResources.CreateText("SV_" + label, parent, "--", 8.2f, VectorResources.Accent, TextAlignmentOptions.Right, FontStyles.Bold);
            VectorResources.SetTopLeft(valLbl.rectTransform, 300f, y - 1f, 112f, 16f);

            var slGo = VectorResources.CreateUIObject("Sl_" + label, parent);
            VectorResources.SetTopLeft(slGo.GetComponent<RectTransform>(), 8f, y + 17f, 404f, 16f);

            var track = VectorResources.CreatePanel("Track", slGo.transform, VectorResources.Surface2, VectorResources.Line, 1f, true);
            VectorResources.Stretch(track.rectTransform, 0f, 5f, 0f, 5f);

            fill = VectorResources.CreatePanel("Fill", track.transform, Color.clear, Color.clear, 0f, false);
            fill.UseProgressFill = true;
            fill.ProgressColor = VectorResources.Accent;
            VectorResources.Stretch(fill.rectTransform, 1f, 1f, 1f, 1f);

            var ha = VectorResources.CreateUIObject("HandleArea", slGo.transform);
            VectorResources.Stretch(ha.GetComponent<RectTransform>(), 4f, 0f, 4f, 0f);
            var hImg = VectorResources.CreatePanel("Handle", ha.transform, VectorResources.Accent, VectorResources.WellBg, 1f, true);
            hImg.rectTransform.sizeDelta = new Vector2(8f, 14f);

            slider = slGo.AddComponent<Slider>();
            slider.handleRect = hImg.rectTransform;
            slider.onValueChanged.AddListener(v => onChanged(v));
        }

        private static void StyleToggle(VectorRectGraphic bg, TextMeshProUGUI lbl, bool on, Color acc, Color fill)
        {
            VectorResources.SetButtonStyle(bg, lbl,
                on ? fill : VectorResources.Surface1,
                on ? acc : VectorResources.Line,
                on ? acc : VectorResources.FgMuted);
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
            if (a >= 1e3) return $"{m * 1e-3:0.1} km";
            return $"{m:0} m";
        }

        private static string FormatDuration(double sec)
        {
            if (double.IsNaN(sec) || double.IsInfinity(sec)) return "--";
            double s = Math.Abs(sec);
            if (s < 60.0) return $"{s:0.1}s";
            if (s < 3600.0) return $"{(int)(s / 60)}m {(int)(s % 60):00}s";
            if (s < 86400.0) return $"{(int)(s / 3600)}h {(int)((s % 3600) / 60):00}m";
            return $"{(int)(s / 86400)}d {(int)((s % 86400) / 3600):00}h";
        }

        private static string FormatHoursCompact(float h)
        {
            if (h >= 48f) return $"{h / 24f:0.1} d";
            return $"{h:0.2} h";
        }

        private static string FormatPerfRow(string name, double bUs, long bCalls, double sUs, long sCalls)
        {
            return $"{name,-15}  {bUs,6:0.1} µs ({bCalls,6})    {sUs,6:0.1} µs ({sCalls,6})";
        }
    }
}
