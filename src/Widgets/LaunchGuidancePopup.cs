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
    /// Ultra-Compact Fixed-Height Header-Draggable LAUNCH Guidance Popup (388x222, launch-guidance.html):
    /// Unified Translation Layer over MechJeb2's full Ascent Suite (Classic + PVG + Limits + Autostage)
    /// + pre-launch FMRS Arm sync toggle. Zero spin arrows, zero wasted vertical space, 100% parameter fidelity.
    /// </summary>
    public sealed class LaunchGuidancePopup
    {
        private readonly MechJebAscentBridge _asc;
        private readonly FmrsBridge _fmrs;
        private readonly PopupFrame _popup;

        public bool IsOpen => _popup.IsOpen;
        public event Action OnVisibilityChanged;

        // Header tabs + Profile switch
        private readonly VectorRectGraphic[] _tabBgs = new VectorRectGraphic[4];
        private readonly TextMeshProUGUI[] _tabLbls = new TextMeshProUGUI[4];
        private readonly GameObject[] _panes = new GameObject[4];
        private VectorRectGraphic _profClscBg, _profPvgBg;
        private TextMeshProUGUI _profClscLbl, _profPvgLbl;
        private int _activeTab;

        // TAB 1: TARGET
        private TextMeshProUGUI _profTagLbl, _tgtInfoLbl, _timerLbl;
        private TMP_InputField _inpAlt, _inpInc, _inpAp, _inpAtt, _inpFpa, _inpLan;
        private TMP_InputField _inpTCount, _inpLanDiff, _inpPhase;
        private GameObject _pvgOrbitRow, _classicApGuardQuickRow, _timerRow;
        private VectorRectGraphic _qApgBg, _qApgAutoBg;
        private TextMeshProUGUI _qApgLbl, _qApgAutoLbl, _qApgInfoLbl;
        private VectorRectGraphic _ovrWarpBg, _toPlaneBg, _toRdvBg;
        private TextMeshProUGUI _ovrWarpLbl, _toPlaneLbl, _toRdvLbl;
        private readonly VectorRectGraphic[] _qBgs = new VectorRectGraphic[5];
        private readonly TextMeshProUGUI[] _qLbls = new TextMeshProUGUI[5];

        // TAB 2: PATH (Classic + PVG)
        private GameObject _classicPathGo, _pvgPathGo, _autoTurnBox, _manTurnBox;
        private GameObject _apgWellGo, _apgParamsGo, _apgManTargetGo;
        private VectorAscentCurveGraphic _curve;
        private TextMeshProUGUI _curveMetaLbl, _slAltLbl, _slVelLbl, _slShapeLbl, _pvgStatsLbl;
        private VectorRectGraphic _autoTurnBg, _apgEnBg, _apgAutoBg;
        private TextMeshProUGUI _autoTurnLbl, _apgEnLbl, _apgAutoLbl, _apgAutoTargetLbl, _apgLiveLbl;
        private TMP_InputField _inpEndAng, _inpShape, _inpManStartAlt, _inpManStartVel, _inpManEndAlt;
        private TMP_InputField _inpApgTarget, _inpApgMaxPitch;
        private Slider _slAlt, _slVel, _slShape;
        private bool _suppressSliders;
        private bool _apgUiBuilt;
        private int _lastApgStateHash = int.MinValue;

        // PVG controls
        private TMP_InputField _inpPvgMinDv, _inpPvgLastStg, _inpPvgOptStg, _inpPvgUnguided;
        private TMP_InputField _inpPvgCoastStg, _inpPvgFixLen, _inpPvgUll, _inpPvgPre, _inpPvgQa;
        private VectorRectGraphic _pvgKeepThrBg, _pvgOptBg, _pvgUngBg, _pvgCoastBg, _pvgCoastOrdBg, _pvgFixBg, _pvgQaBg;
        private TextMeshProUGUI _pvgKeepThrLbl, _pvgOptLbl, _pvgUngLbl, _pvgCoastLbl, _pvgCoastOrdLbl, _pvgFixLbl, _pvgQaLbl;

        // TAB 3: LIMITS
        private VectorRectGraphic _limOhBg, _limQBg, _limAccBg, _limMaxThrBg, _limMinThrBg, _limEcBg;
        private TextMeshProUGUI _limOhLbl, _limQLbl, _limAccLbl, _limMaxThrLbl, _limMinThrLbl, _limEcLbl;
        private TMP_InputField _inpMaxQ, _inpMaxAcc, _inpMaxThr, _inpMinThr, _inpEcLo, _inpEcHi;

        private VectorRectGraphic _limRollBg, _limAoaBg, _limCorrBg;
        private TextMeshProUGUI _limRollLbl, _limAoaLbl, _limCorrLbl, _curAoaLbl;
        private TMP_InputField _inpClmRoll, _inpTrnRoll, _inpRollAlt, _inpMaxAoa, _inpQFade, _inpCorrGain;

        // TAB 4: AUTO
        private VectorRectGraphic _asEnBg, _asHotBg, _asSrbBg, _fmrsArmBg;
        private TextMeshProUGUI _asEnLbl, _asHotLbl, _asSrbLbl, _fmrsArmLbl;
        private TMP_InputField _inpAsPre, _inpAsPost, _inpAsStop, _inpAsClamp;
        private TMP_InputField _inpFairQ, _inpFairAlt, _inpFairFlx, _inpHotLead, _inpSrbLead;
        private readonly VectorRectGraphic[] _postBgs = new VectorRectGraphic[4];
        private readonly TextMeshProUGUI[] _postLbls = new TextMeshProUGUI[4];

        // Footer
        private VectorRectGraphic _statusDot, _engageBg;
        private TextMeshProUGUI _statusLbl, _engageLbl;

        private float _nextPoll;

        public LaunchGuidancePopup(
            Transform canvasRoot,
            MechJebAscentBridge asc,
            FmrsBridge fmrs,
            Transform embeddedHost = null,
            Action onRequestHostShow = null,
            Action onRequestHostHide = null)
        {
            _asc = asc;
            _fmrs = fmrs;
            if (embeddedHost != null)
            {
                _popup = PopupFrame.CreateEmbedded("LaunchGuidance", embeddedHost, 436f, 226f, 24f, 26f);
                VectorResources.SetTopLeft(_popup.RootRect, 0f, 0f, 436f, 226f);
                _popup.OnRequestHostShow = onRequestHostShow;
                _popup.OnRequestHostHide = onRequestHostHide;
            }
            else
            {
                _popup = PopupFrame.Create("LaunchGuidance", canvasRoot, 436f, 226f, 24f, 26f);
                _popup.OnClosed += () => OnVisibilityChanged?.Invoke();
            }

            BuildHeader();
            BuildBody();
            BuildFooter();
            SwitchTab(0);
        }

        public void RefreshNow() => SyncFromMechJeb(FlightGlobals.ActiveVessel, true);

        public void Toggle()
        {
            if (_popup.IsOpen) _popup.Hide();
            else
            {
                _popup.Show();
                SyncFromMechJeb(FlightGlobals.ActiveVessel, true);
                OnVisibilityChanged?.Invoke();
            }
        }

        public void Show()
        {
            if (!_popup.IsOpen)
            {
                _popup.Show();
                SyncFromMechJeb(FlightGlobals.ActiveVessel, true);
                OnVisibilityChanged?.Invoke();
            }
        }

        /// <summary>
        /// Seamless 1-click integration from TWP Transfer Window Planner:
        /// Applies target Ejection Inclination & Ejection LAN directly into MechJeb Ascent Guidance
        /// and opens the Launch popup on the TARGET tab.
        /// </summary>
        public void ApplyTransferWindowTarget(double inclinationDeg, double lanDeg)
        {
            if (_asc != null && _asc.IsAvailable)
            {
                _asc.SetSettingDouble("DesiredInclination", Math.Round(inclinationDeg, 2));
                _asc.SetSettingDouble("DesiredLan", Math.Round(((lanDeg % 360.0) + 360.0) % 360.0, 2));
            }
            SwitchTab(0);
            if (!_popup.IsOpen)
            {
                _popup.Show();
                OnVisibilityChanged?.Invoke();
            }
            SyncFromMechJeb(FlightGlobals.ActiveVessel, true);
        }

        public void UpdateFrame(Vessel v)
        {
            if (!_popup.IsOpen || v == null) return;
            if (Time.unscaledTime < _nextPoll) return;
            _nextPoll = Time.unscaledTime + 0.2f; // 5 Hz
            SyncFromMechJeb(v, false);
        }

        private void BuildHeader()
        {
            Transform h = _popup.HeaderRect;
            bool emb = _popup.IsEmbedded;

            // Avoid redundant "LAUNCH" title directly underneath FMC's LAUNCH tab!
            if (!emb)
            {
                var title = VectorResources.CreateText("Title", h, "LAUNCH", 8.8f, VectorResources.Fg, TextAlignmentOptions.Left, FontStyles.Bold);
                VectorResources.SetTopLeft(title.rectTransform, 8f, 5f, 54f, 14f);
            }

            string[] tabs = { "TARGET", "PATH", "LIMITS", "AUTO" };
            float[] widths = { 56f, 46f, 54f, 46f };
            float tx = emb ? 8f : 66f;
            for (int i = 0; i < 4; i++)
            {
                int idx = i;
                VectorResources.CreateButton("LT_" + i, h, tabs[i], 7.4f, () => SwitchTab(idx), out _tabBgs[i], out _tabLbls[i]);
                VectorResources.SetTopLeft(_tabBgs[i].rectTransform, tx, 4f, widths[i], 16f);
                tx += widths[i] + 4f;
            }

            float profX = emb ? 342f : 318f;
            VectorResources.CreateButton("ProfClsc", h, "CLSC", 7.3f, () => { _asc.IsPvg = false; SyncFromMechJeb(FlightGlobals.ActiveVessel, true); }, out _profClscBg, out _profClscLbl);
            VectorResources.SetTopLeft(_profClscBg.rectTransform, profX, 4f, 42f, 16f);

            VectorResources.CreateButton("ProfPvg", h, "PVG", 7.3f, () => { _asc.IsPvg = true; SyncFromMechJeb(FlightGlobals.ActiveVessel, true); }, out _profPvgBg, out _profPvgLbl);
            VectorResources.SetTopLeft(_profPvgBg.rectTransform, profX + 44f, 4f, 42f, 16f);
        }

        private void BuildBody()
        {
            // Full 420 x 166 content area inside 436 x 226 (exact width symmetry with FMC Planner tabs)
            VectorResources.Stretch(_popup.BodyRect, 8f, 29f, 8f, 31f);

            for (int i = 0; i < 4; i++)
            {
                _panes[i] = VectorResources.CreateUIObject("Pane_" + i, _popup.BodyRect);
                VectorResources.Stretch(_panes[i].GetComponent<RectTransform>());
            }

            BuildTargetPane(_panes[0].transform);
            BuildPathPane(_panes[1].transform);
            BuildLimitsPane(_panes[2].transform);
            BuildAutoPane(_panes[3].transform);
        }

        private void BuildFooter()
        {
            Transform f = _popup.FooterRect;

            _statusDot = VectorResources.CreatePanel("SDot", f, VectorResources.FgDim, Color.clear, 0f);
            VectorResources.SetTopLeft(_statusDot.rectTransform, 8f, 10f, 6f, 6f);

            _statusLbl = VectorResources.CreateText("SLbl", f, "PRELAUNCH · READY", 8.2f, VectorResources.Fg2, TextAlignmentOptions.Left, FontStyles.Bold, true);
            VectorResources.SetTopLeft(_statusLbl.rectTransform, 19f, 5f, 300f, 16f);

            VectorResources.CreateButton("EngageBtn", f, "ENGAGE", 8.4f, () =>
            {
                _asc.ToggleEngage(FlightGlobals.ActiveVessel);
                SyncFromMechJeb(FlightGlobals.ActiveVessel, true);
                OnVisibilityChanged?.Invoke();
            }, out _engageBg, out _engageLbl);
            VectorResources.SetTopLeft(_engageBg.rectTransform, 328f, 4f, 100f, 18f);
        }

        // ==================== TAB 1: TARGET ====================
        private void BuildTargetPane(Transform p)
        {
            // Section 1: TARGET ORBIT (y=0..62, full 420 px width)
            var orbWell = VectorResources.CreatePanel("OrbWell", p, VectorResources.WellBg, Color.clear, 0f);
            VectorResources.SetTopLeft(orbWell.rectTransform, 0f, 0f, 420f, 62f);

            var h1 = VectorResources.CreateText("H1", orbWell.transform, "TARGET ORBIT", 7.2f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(h1.rectTransform, 6f, 3f, 120f, 12f);

            _profTagLbl = VectorResources.CreateText("PT", orbWell.transform, "CLASSIC", 7.2f, VectorResources.Amber, TextAlignmentOptions.Right, FontStyles.Bold);
            VectorResources.SetTopLeft(_profTagLbl.rectTransform, 324f, 3f, 90f, 12f);

            CreateLbl(orbWell.transform, "ALT", 6f, 18f, 28f);
            _inpAlt = CreateField(orbWell.transform, "Alt", 36f, 18f, 54f, v => _asc.SetSettingText("DesiredOrbitAltitude", v));
            CreateUnit(orbWell.transform, "km", 93f, 18f, 20f);

            CreateLbl(orbWell.transform, "INC", 204f, 18f, 26f);
            _inpInc = CreateField(orbWell.transform, "Inc", 232f, 18f, 66f, v => _asc.SetSettingText("DesiredInclination", v));
            CreateUnit(orbWell.transform, "°", 301f, 18f, 12f);

            VectorResources.CreateButton("CurInc", orbWell.transform, "CUR", 7.4f, () =>
            {
                Vessel v = FlightGlobals.ActiveVessel;
                if (v != null)
                {
                    _asc.SetSettingDouble("DesiredInclination", Math.Round(v.latitude, 3));
                    SyncFromMechJeb(v, true);
                }
            }, out var curBg, out var curLbl);
            VectorResources.SetButtonStyle(curBg, curLbl, VectorResources.Surface1, VectorResources.Line, VectorResources.Fg2);
            VectorResources.SetTopLeft(curBg.rectTransform, 374f, 18f, 40f, 17f);

            // Row 2 inside ORBIT well (PVG extra targets — hidden in Classic)
            _pvgOrbitRow = VectorResources.CreateUIObject("PvgOrbRow", orbWell.transform);
            VectorResources.SetTopLeft(_pvgOrbitRow.GetComponent<RectTransform>(), 0f, 39f, 420f, 18f);

            CreateLbl(_pvgOrbitRow.transform, "AP", 6f, 0f, 18f);
            _inpAp = CreateField(_pvgOrbitRow.transform, "Ap", 26f, 0f, 48f, v => _asc.SetSettingText("DesiredApoapsis", v));
            CreateUnit(_pvgOrbitRow.transform, "km", 76f, 0f, 18f);

            CreateLbl(_pvgOrbitRow.transform, "ATT", 112f, 0f, 26f);
            _inpAtt = CreateField(_pvgOrbitRow.transform, "Att", 140f, 0f, 46f, v => _asc.SetSettingText("DesiredAttachAlt", v));
            CreateUnit(_pvgOrbitRow.transform, "km", 188f, 0f, 18f);

            CreateLbl(_pvgOrbitRow.transform, "FPA", 220f, 0f, 26f);
            _inpFpa = CreateField(_pvgOrbitRow.transform, "Fpa", 248f, 0f, 42f, v => _asc.SetSettingText("DesiredFPA", v));
            CreateUnit(_pvgOrbitRow.transform, "°", 292f, 0f, 10f);

            CreateLbl(_pvgOrbitRow.transform, "LAN", 316f, 0f, 26f);
            _inpLan = CreateField(_pvgOrbitRow.transform, "Lan", 344f, 0f, 56f, v => _asc.SetSettingText("DesiredLan", v));
            CreateUnit(_pvgOrbitRow.transform, "°", 402f, 0f, 10f);

            // Row 2 inside ORBIT well (Classic Ap Guard quick sync bar — hidden in PVG or when ApGuard absent)
            _classicApGuardQuickRow = VectorResources.CreateUIObject("ClscApgRow", orbWell.transform);
            VectorResources.SetTopLeft(_classicApGuardQuickRow.GetComponent<RectTransform>(), 0f, 39f, 420f, 18f);

            VectorResources.CreateButton("QApgEn", _classicApGuardQuickRow.transform, "AP GUARD", 7.1f, () =>
            {
                _asc.ApGuardEnabled = !_asc.ApGuardEnabled;
                SyncFromMechJeb(FlightGlobals.ActiveVessel, false);
            }, out _qApgBg, out _qApgLbl);
            VectorResources.SetTopLeft(_qApgBg.rectTransform, 6f, 0f, 68f, 17f);

            VectorResources.CreateButton("QApgAuto", _classicApGuardQuickRow.transform, "AUTO", 7.1f, () =>
            {
                _asc.ApGuardAutoTarget = !_asc.ApGuardAutoTarget;
                SyncFromMechJeb(FlightGlobals.ActiveVessel, true);
            }, out _qApgAutoBg, out _qApgAutoLbl);
            VectorResources.SetTopLeft(_qApgAutoBg.rectTransform, 78f, 0f, 40f, 17f);

            _qApgInfoLbl = VectorResources.CreateText("QApgInfo", _classicApGuardQuickRow.transform, "", 7.4f, VectorResources.FgMuted, TextAlignmentOptions.Right, FontStyles.Bold, true);
            VectorResources.SetTopLeft(_qApgInfoLbl.rectTransform, 124f, 0f, 290f, 17f);
            _classicApGuardQuickRow.SetActive(false);

            // Section 2: LAUNCH WINDOW (y=66..130, full 420 px width)
            var winWell = VectorResources.CreatePanel("WinWell", p, VectorResources.WellBg, Color.clear, 0f);
            VectorResources.SetTopLeft(winWell.rectTransform, 0f, 66f, 420f, 64f);

            var h2 = VectorResources.CreateText("H2", winWell.transform, "WINDOW", 7.2f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(h2.rectTransform, 6f, 3f, 80f, 12f);

            _tgtInfoLbl = VectorResources.CreateText("TgtInfo", winWell.transform, "NO TARGET", 7.4f, VectorResources.FgMuted, TextAlignmentOptions.Right, FontStyles.Bold, true);
            VectorResources.SetTopLeft(_tgtInfoLbl.rectTransform, 140f, 3f, 274f, 12f);

            CreateLbl(winWell.transform, "T-CNT", 6f, 19f, 40f);
            _inpTCount = CreateField(winWell.transform, "TCnt", 48f, 19f, 44f, v => _asc.SetSettingText("WarpCountDown", v));
            CreateUnit(winWell.transform, "s", 95f, 19f, 12f);

            VectorResources.CreateButton("OvrWarp", winWell.transform, "OVR WARP PLANE", 7.4f, () =>
            {
                _asc.SetSettingBool("OverrideWarpToPlane", !_asc.GetSettingBool("OverrideWarpToPlane"));
                SyncFromMechJeb(FlightGlobals.ActiveVessel, false);
            }, out _ovrWarpBg, out _ovrWarpLbl);
            VectorResources.SetTopLeft(_ovrWarpBg.rectTransform, 284f, 19f, 130f, 17f);

            // Inline active countdown override row
            _timerRow = VectorResources.CreateUIObject("TimerRow", winWell.transform);
            VectorResources.SetTopLeft(_timerRow.GetComponent<RectTransform>(), 116f, 19f, 298f, 17f);
            _timerLbl = VectorResources.CreateText("TL", _timerRow.transform, "T-00m00s", 8f, VectorResources.Amber, TextAlignmentOptions.Right, FontStyles.Bold);
            VectorResources.SetTopLeft(_timerLbl.rectTransform, 0f, 0f, 228f, 17f);
            VectorResources.CreateButton("AbortTmr", _timerRow.transform, "ABORT", 7.4f, () =>
            {
                _asc.AbortTimedLaunch();
                SyncFromMechJeb(FlightGlobals.ActiveVessel, false);
                OnVisibilityChanged?.Invoke();
            }, out var abBg, out var abLbl);
            VectorResources.SetButtonStyle(abBg, abLbl, VectorResources.DangerFill, VectorResources.Danger, VectorResources.Danger);
            VectorResources.SetTopLeft(abBg.rectTransform, 234f, 0f, 64f, 17f);
            _timerRow.SetActive(false);

            // Row 2: LAN offset (widened to 58 px so negative decimals never clip!) + TO PLANE | PHS (58 px) + TO RDV
            CreateLbl(winWell.transform, "LAN+", 6f, 41f, 36f);
            _inpLanDiff = CreateField(winWell.transform, "LanD", 44f, 41f, 58f, v => _asc.SetSettingText("LaunchLANDifference", v));
            CreateUnit(winWell.transform, "°", 104f, 41f, 10f);

            VectorResources.CreateButton("ToPlane", winWell.transform, "TO PLANE", 7.4f, () =>
            {
                Vessel v = FlightGlobals.ActiveVessel;
                bool ok = _asc.LaunchToPlane(v);
                if (!ok && _asc.IsPvg) _asc.LaunchToLan(v);
                SyncFromMechJeb(v, false);
                OnVisibilityChanged?.Invoke();
            }, out _toPlaneBg, out _toPlaneLbl);
            VectorResources.SetButtonStyle(_toPlaneBg, _toPlaneLbl, VectorResources.AmberFill, VectorResources.Amber, VectorResources.Amber);
            VectorResources.SetTopLeft(_toPlaneBg.rectTransform, 116f, 41f, 78f, 17f);

            CreateLbl(winWell.transform, "PHS", 212f, 41f, 28f);
            _inpPhase = CreateField(winWell.transform, "Phs", 242f, 41f, 58f, v => _asc.SetSettingText("LaunchPhaseAngle", v));
            CreateUnit(winWell.transform, "°", 302f, 41f, 10f);

            VectorResources.CreateButton("ToRdv", winWell.transform, "TO RDV", 7.4f, () =>
            {
                _asc.LaunchToRendezvous(FlightGlobals.ActiveVessel);
                SyncFromMechJeb(FlightGlobals.ActiveVessel, false);
                OnVisibilityChanged?.Invoke();
            }, out _toRdvBg, out _toRdvLbl);
            VectorResources.SetButtonStyle(_toRdvBg, _toRdvLbl, VectorResources.AmberFill, VectorResources.Amber, VectorResources.Amber);
            VectorResources.SetTopLeft(_toRdvBg.rectTransform, 314f, 41f, 100f, 17f);

            // Section 3: QUICK MISSION TOGGLES (y=134..162, 5 synced toggles across 420 px)
            var qWell = VectorResources.CreatePanel("QWell", p, VectorResources.WellBg, Color.clear, 0f);
            VectorResources.SetTopLeft(qWell.rectTransform, 0f, 134f, 420f, 28f);

            string[] qNames = { "AUTOSTG", "SOLAR", "ANTENNA", "WARP", "NO CIRC" };
            for (int i = 0; i < 5; i++)
            {
                int idx = i;
                VectorResources.CreateButton("Q_" + i, qWell.transform, qNames[i], 7.2f, () => ToggleQuickFlag(idx), out _qBgs[i], out _qLbls[i]);
                VectorResources.SetTopLeft(_qBgs[i].rectTransform, 5f + i * 83f, 5f, 78f, 18f);
            }
        }

        // ==================== TAB 2: PATH ====================
        private void BuildPathPane(Transform p)
        {
            // CLASSIC PATH PANE (420 px width)
            _classicPathGo = VectorResources.CreateUIObject("ClassicPath", p);
            VectorResources.Stretch(_classicPathGo.GetComponent<RectTransform>());

            _apgUiBuilt = _asc != null && _asc.IsApGuardInstalled;
            float curveH = _apgUiBuilt ? 48f : 66f;
            float ctrlY = _apgUiBuilt ? 51f : 70f;
            float ctrlH = _apgUiBuilt ? 84f : 92f;
            float row1Y = _apgUiBuilt ? 4f : 5f;
            float boxY = _apgUiBuilt ? 23f : 26f;
            float subRow2Y = _apgUiBuilt ? 19f : 21f;
            float shpY = _apgUiBuilt ? 63f : 70f;

            var cvGo = VectorResources.CreateUIObject("CurveBox", _classicPathGo.transform);
            VectorResources.SetTopLeft(cvGo.GetComponent<RectTransform>(), 0f, 0f, 420f, curveH);
            _curve = cvGo.AddComponent<VectorAscentCurveGraphic>();
            _curve.raycastTarget = false;

            var metaBg = VectorResources.CreatePanel("MetaBg", cvGo.transform, new Color(0.024f, 0.031f, 0.043f, 0.78f), Color.clear, 0f);
            VectorResources.SetTopLeft(metaBg.rectTransform, 188f, curveH - 16f, 228f, 13f);
            _curveMetaLbl = VectorResources.CreateText("CM", metaBg.transform, "START 11 km · 178 m/s · END 119 km", 7.1f, VectorResources.Fg2, TextAlignmentOptions.Right);
            VectorResources.Stretch(_curveMetaLbl.rectTransform, 3f, 0f, 4f, 0f);

            var ctrlWell = VectorResources.CreatePanel("CtrlWell", _classicPathGo.transform, VectorResources.WellBg, Color.clear, 0f);
            VectorResources.SetTopLeft(ctrlWell.rectTransform, 0f, ctrlY, 420f, ctrlH);

            // Row 1: AUTO TURN | END° | SHP%
            VectorResources.CreateButton("AutoTurn", ctrlWell.transform, "AUTO TURN", 7.4f, () =>
            {
                _asc.SetSettingBool("AutoPath", !_asc.GetSettingBool("AutoPath"));
                SyncFromMechJeb(FlightGlobals.ActiveVessel, true);
            }, out _autoTurnBg, out _autoTurnLbl);
            VectorResources.SetTopLeft(_autoTurnBg.rectTransform, 6f, row1Y, 88f, 17f);

            CreateLbl(ctrlWell.transform, "END", 232f, row1Y, 28f);
            _inpEndAng = CreateField(ctrlWell.transform, "EndA", 262f, row1Y, 40f, v => { _asc.SetSettingText("TurnEndAngle", v); RedrawCurve(FlightGlobals.ActiveVessel); });
            CreateUnit(ctrlWell.transform, "°", 304f, row1Y, 10f);

            CreateLbl(ctrlWell.transform, "SHP", 322f, row1Y, 28f);
            _inpShape = CreateField(ctrlWell.transform, "Shp", 352f, row1Y, 46f, v =>
            {
                _asc.SetSettingText("TurnShapeExponent", v);
                if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double pct))
                {
                    _suppressSliders = true;
                    _slShape.value = Mathf.Clamp((float)pct, 0f, 100f);
                    _suppressSliders = false;
                }
                RedrawCurve(FlightGlobals.ActiveVessel);
            });
            CreateUnit(ctrlWell.transform, "%", 400f, row1Y, 12f);

            // Auto-Turn sliders (exact MechJeb2 AutoTurnPerc & AutoTurnSpdFactor ranges!)
            _autoTurnBox = VectorResources.CreateUIObject("AutoSliders", ctrlWell.transform);
            VectorResources.SetTopLeft(_autoTurnBox.GetComponent<RectTransform>(), 6f, boxY, 408f, 38f);

            CreateLbl(_autoTurnBox.transform, "ALT", 0f, 0f, 34f);
            _slAlt = CreateCompactSlider(_autoTurnBox.transform, "SlAlt", 38f, 3f, 304f, 1f, 210f, val =>
            {
                if (_suppressSliders) return;
                _asc.SetSettingFloat("AutoTurnPerc", Mathf.Floor(val) / 200f);
                RedrawCurve(FlightGlobals.ActiveVessel);
            });
            _slAltLbl = VectorResources.CreateText("AlL", _autoTurnBox.transform, "11 km", 7.6f, VectorResources.FgMuted, TextAlignmentOptions.Right);
            VectorResources.SetTopLeft(_slAltLbl.rectTransform, 346f, 0f, 62f, 16f);

            CreateLbl(_autoTurnBox.transform, "VEL", 0f, subRow2Y, 34f);
            _slVel = CreateCompactSlider(_autoTurnBox.transform, "SlVel", 38f, subRow2Y + 3f, 304f, 8f, 160f, val =>
            {
                if (_suppressSliders) return;
                _asc.SetSettingFloat("AutoTurnSpdFactor", Mathf.Floor(val) / 2f);
                RedrawCurve(FlightGlobals.ActiveVessel);
            });
            _slVelLbl = VectorResources.CreateText("VeL", _autoTurnBox.transform, "178 m/s", 7.6f, VectorResources.FgMuted, TextAlignmentOptions.Right);
            VectorResources.SetTopLeft(_slVelLbl.rectTransform, 346f, subRow2Y, 62f, 16f);

            // Manual-Turn direct fields (shown when AUTO TURN is OFF)
            _manTurnBox = VectorResources.CreateUIObject("ManInputs", ctrlWell.transform);
            VectorResources.SetTopLeft(_manTurnBox.GetComponent<RectTransform>(), 6f, boxY, 408f, 38f);

            CreateLbl(_manTurnBox.transform, "START", 0f, 0f, 44f);
            _inpManStartAlt = CreateField(_manTurnBox.transform, "Msa", 48f, 0f, 52f, v => { _asc.SetSettingText("TurnStartAltitude", v); RedrawCurve(FlightGlobals.ActiveVessel); });
            CreateUnit(_manTurnBox.transform, "km", 103f, 0f, 18f);
            _inpManStartVel = CreateField(_manTurnBox.transform, "Msv", 132f, 0f, 54f, v => { _asc.SetSettingText("TurnStartVelocity", v); RedrawCurve(FlightGlobals.ActiveVessel); });
            CreateUnit(_manTurnBox.transform, "m/s", 189f, 0f, 24f);

            CreateLbl(_manTurnBox.transform, "END ALT", 0f, subRow2Y, 52f);
            _inpManEndAlt = CreateField(_manTurnBox.transform, "Mea", 56f, subRow2Y, 56f, v => { _asc.SetSettingText("TurnEndAltitude", v); RedrawCurve(FlightGlobals.ActiveVessel); });
            CreateUnit(_manTurnBox.transform, "km", 115f, subRow2Y, 18f);
            _manTurnBox.SetActive(false);

            // Bottom Shape slider (always visible in Classic)
            CreateLbl(ctrlWell.transform, "SHP", 6f, shpY, 34f);
            _slShape = CreateCompactSlider(ctrlWell.transform, "SlShp", 44f, shpY + 3f, 304f, 0f, 100f, val =>
            {
                if (_suppressSliders) return;
                double rounded = Math.Round(val, 1);
                _asc.SetSettingDouble("TurnShapeExponent", rounded / 100.0);
                VectorResources.SetInputTextQuiet(_inpShape, rounded.ToString("0.#", CultureInfo.InvariantCulture));
                RedrawCurve(FlightGlobals.ActiveVessel);
            });
            _slShapeLbl = VectorResources.CreateText("ShL", ctrlWell.transform, "50%", 7.6f, VectorResources.FgMuted, TextAlignmentOptions.Right);
            VectorResources.SetTopLeft(_slShapeLbl.rectTransform, 352f, shpY, 62f, 16f);

            // Classic Ap Guard bar (soft-optional; zero dead space if MechJebClassicApGuard is not installed)
            if (_apgUiBuilt)
            {
                var apgWell = VectorResources.CreatePanel("ApGuardWell", _classicPathGo.transform, VectorResources.WellBg, Color.clear, 0f);
                VectorResources.SetTopLeft(apgWell.rectTransform, 0f, 138f, 420f, 26f);
                _apgWellGo = apgWell.gameObject;

                VectorResources.CreateButton("ApgEn", apgWell.transform, "AP GUARD", 7.1f, () =>
                {
                    _asc.ApGuardEnabled = !_asc.ApGuardEnabled;
                    SyncFromMechJeb(FlightGlobals.ActiveVessel, false);
                }, out _apgEnBg, out _apgEnLbl);
                VectorResources.SetTopLeft(_apgEnBg.rectTransform, 6f, 4f, 66f, 18f);

                _apgParamsGo = VectorResources.CreateUIObject("ApgParams", apgWell.transform);
                VectorResources.Stretch(_apgParamsGo.GetComponent<RectTransform>());

                VectorResources.CreateButton("ApgAuto", _apgParamsGo.transform, "AUTO", 7.1f, () =>
                {
                    _asc.ApGuardAutoTarget = !_asc.ApGuardAutoTarget;
                    SyncFromMechJeb(FlightGlobals.ActiveVessel, true);
                }, out _apgAutoBg, out _apgAutoLbl);
                VectorResources.SetTopLeft(_apgAutoBg.rectTransform, 76f, 4f, 40f, 18f);

                // Fixed-width T-AP slot (120..204) so switching AUTO <-> MAN never shifts MAX or live readout
                _apgAutoTargetLbl = VectorResources.CreateText("ApgAutoT", _apgParamsGo.transform, "12-35s", 7.4f, VectorResources.FgMuted, TextAlignmentOptions.Left);
                VectorResources.SetTopLeft(_apgAutoTargetLbl.rectTransform, 122f, 4f, 82f, 18f);

                _apgManTargetGo = VectorResources.CreateUIObject("ApgManT", _apgParamsGo.transform);
                VectorResources.Stretch(_apgManTargetGo.GetComponent<RectTransform>());
                CreateLbl(_apgManTargetGo.transform, "TAP", 120f, 4f, 24f);
                _inpApgTarget = CreateField(_apgManTargetGo.transform, "ApgT", 146f, 4f, 42f, v =>
                {
                    if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double sec))
                    {
                        _asc.ApGuardManualTarget = sec;
                    }
                    Quiet(_inpApgTarget, _asc.ApGuardManualTarget.ToString("0.#", CultureInfo.InvariantCulture));
                    _lastApgStateHash = int.MinValue;
                    SyncFromMechJeb(FlightGlobals.ActiveVessel, false);
                });
                CreateUnit(_apgManTargetGo.transform, "s", 190f, 4f, 10f);
                _apgManTargetGo.SetActive(false);

                CreateLbl(_apgParamsGo.transform, "MAX", 210f, 4f, 26f);
                _inpApgMaxPitch = CreateField(_apgParamsGo.transform, "ApgM", 238f, 4f, 38f, v =>
                {
                    if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double deg))
                    {
                        _asc.ApGuardMaxPitch = deg;
                    }
                    Quiet(_inpApgMaxPitch, _asc.ApGuardMaxPitch.ToString("0.#", CultureInfo.InvariantCulture));
                    _lastApgStateHash = int.MinValue;
                    SyncFromMechJeb(FlightGlobals.ActiveVessel, false);
                });
                CreateUnit(_apgParamsGo.transform, "°", 278f, 4f, 10f);

                _apgLiveLbl = VectorResources.CreateText("ApgLive", _apgParamsGo.transform, "", 7.3f, VectorResources.FgMuted, TextAlignmentOptions.Right, FontStyles.Bold, true);
                VectorResources.SetTopLeft(_apgLiveLbl.rectTransform, 292f, 4f, 122f, 18f);
            }

            // PVG PATH PANE (420 px width)
            _pvgPathGo = VectorResources.CreateUIObject("PvgPath", p);
            VectorResources.Stretch(_pvgPathGo.GetComponent<RectTransform>());
            var pw = VectorResources.CreatePanel("PvgWell", _pvgPathGo.transform, VectorResources.WellBg, Color.clear, 0f);
            VectorResources.Stretch(pw.rectTransform);

            var ph = VectorResources.CreateText("PH", pw.transform, "PVG SOLVER", 7.4f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(ph.rectTransform, 6f, 5f, 92f, 13f);
            _pvgStatsLbl = VectorResources.CreateText("PS", pw.transform, "PVG IDLE", 7.6f, VectorResources.Ok, TextAlignmentOptions.Right, FontStyles.Bold, true);
            VectorResources.SetTopLeft(_pvgStatsLbl.rectTransform, 110f, 5f, 304f, 13f);

            // Row 1: MIN dV | LAST STG | KEEP THR (RSS)
            CreateLbl(pw.transform, "MIN dV", 6f, 27f, 46f);
            _inpPvgMinDv = CreateField(pw.transform, "PMdv", 54f, 27f, 46f, v => _asc.SetSettingText("MinDeltaV", v));
            CreateUnit(pw.transform, "m/s", 103f, 27f, 24f);

            CreateLbl(pw.transform, "LAST", 142f, 27f, 34f);
            _inpPvgLastStg = CreateField(pw.transform, "PLst", 178f, 27f, 36f, v => _asc.SetSettingText("LastStage", v));

            VectorResources.CreateButton("PvgKeep", pw.transform, "KEEP THR (RSS)", 7.2f, () =>
            {
                _asc.RssKeepThrottle = !_asc.RssKeepThrottle;
                SyncFromMechJeb(FlightGlobals.ActiveVessel, false);
            }, out _pvgKeepThrBg, out _pvgKeepThrLbl);
            VectorResources.SetTopLeft(_pvgKeepThrBg.rectTransform, 294f, 27f, 120f, 18f);

            // Row 2: OPT SHUTOFF + STG | UNGUIDED + list
            VectorResources.CreateButton("PvgOpt", pw.transform, "OPT SHUTOFF", 7.2f, () =>
            {
                _asc.SetSettingBool("OptimizeStageFlag", !_asc.GetSettingBool("OptimizeStageFlag"));
                SyncFromMechJeb(FlightGlobals.ActiveVessel, false);
            }, out _pvgOptBg, out _pvgOptLbl);
            VectorResources.SetTopLeft(_pvgOptBg.rectTransform, 6f, 58f, 102f, 18f);
            _inpPvgOptStg = CreateField(pw.transform, "POptS", 112f, 58f, 38f, v => _asc.SetSettingText("OptimizeStageInternal", v));

            VectorResources.CreateButton("PvgUng", pw.transform, "UNGUIDED", 7.2f, () =>
            {
                _asc.SetSettingBool("UnguidedStagesFlag", !_asc.GetSettingBool("UnguidedStagesFlag"));
                SyncFromMechJeb(FlightGlobals.ActiveVessel, false);
            }, out _pvgUngBg, out _pvgUngLbl);
            VectorResources.SetTopLeft(_pvgUngBg.rectTransform, 196f, 58f, 86f, 18f);
            _inpPvgUnguided = CreateField(pw.transform, "PUngL", 286f, 58f, 128f, v => _asc.SetSettingText("UnguidedStagesInternal", v), TMP_InputField.ContentType.Standard);

            // Row 3: COAST STG + AFTER/BEFORE | FIX + s
            VectorResources.CreateButton("PvgCst", pw.transform, "COAST STG", 7.2f, () =>
            {
                _asc.SetSettingBool("CoastStageFlag", !_asc.GetSettingBool("CoastStageFlag"));
                SyncFromMechJeb(FlightGlobals.ActiveVessel, false);
            }, out _pvgCoastBg, out _pvgCoastLbl);
            VectorResources.SetTopLeft(_pvgCoastBg.rectTransform, 6f, 89f, 88f, 18f);
            _inpPvgCoastStg = CreateField(pw.transform, "PCstS", 98f, 89f, 36f, v => _asc.SetSettingText("CoastStageInternal", v));

            VectorResources.CreateButton("PvgOrd", pw.transform, "AFTER", 7.2f, () =>
            {
                _asc.SetSettingBool("CoastBeforeFlag", !_asc.GetSettingBool("CoastBeforeFlag"));
                SyncFromMechJeb(FlightGlobals.ActiveVessel, false);
            }, out _pvgCoastOrdBg, out _pvgCoastOrdLbl);
            VectorResources.SetTopLeft(_pvgCoastOrdBg.rectTransform, 138f, 89f, 60f, 18f);

            VectorResources.CreateButton("PvgFix", pw.transform, "FIXED", 7.2f, () =>
            {
                _asc.SetSettingBool("FixedCoast", !_asc.GetSettingBool("FixedCoast"));
                SyncFromMechJeb(FlightGlobals.ActiveVessel, false);
            }, out _pvgFixBg, out _pvgFixLbl);
            VectorResources.SetTopLeft(_pvgFixBg.rectTransform, 244f, 89f, 68f, 18f);
            _inpPvgFixLen = CreateField(pw.transform, "PFix", 316f, 89f, 76f, v => _asc.SetSettingText("FixedCoastLength", v));
            CreateUnit(pw.transform, "s", 396f, 89f, 14f);

            // Row 4: ULL | PRE | Qa
            CreateLbl(pw.transform, "ULL", 6f, 122f, 28f);
            _inpPvgUll = CreateField(pw.transform, "PUll", 36f, 122f, 44f, v => _asc.UllageLeadText = v);
            CreateUnit(pw.transform, "s", 82f, 122f, 12f);

            CreateLbl(pw.transform, "PRE", 112f, 122f, 28f);
            _inpPvgPre = CreateField(pw.transform, "PPre", 142f, 122f, 44f, v => _asc.SetSettingText("PreStageTime", v));
            CreateUnit(pw.transform, "s", 188f, 122f, 12f);

            VectorResources.CreateButton("PvgQa", pw.transform, "Q-ALPHA", 7.2f, () =>
            {
                _asc.SetSettingBool("LimitQaEnabled", !_asc.GetSettingBool("LimitQaEnabled"));
                SyncFromMechJeb(FlightGlobals.ActiveVessel, false);
            }, out _pvgQaBg, out _pvgQaLbl);
            VectorResources.SetTopLeft(_pvgQaBg.rectTransform, 228f, 122f, 70f, 18f);
            _inpPvgQa = CreateField(pw.transform, "PQa", 302f, 122f, 84f, v => _asc.SetSettingText("LimitQa", v));
            CreateUnit(pw.transform, "Pa", 390f, 122f, 22f);

            _pvgPathGo.SetActive(false);
        }

        // ==================== TAB 3: LIMITS ====================
        private void BuildLimitsPane(Transform p)
        {
            // Left Column: PROPULSION (208 x 164)
            var left = VectorResources.CreatePanel("PropCol", p, VectorResources.WellBg, Color.clear, 0f);
            VectorResources.SetTopLeft(left.rectTransform, 0f, 0f, 208f, 164f);
            var lh = VectorResources.CreateText("LH", left.transform, "PROPULSION", 7.2f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(lh.rectTransform, 6f, 4f, 120f, 12f);

            // 6 balanced rows (y = 20, 43, 66, 89, 112, 135)
            VectorResources.CreateButton("LimOh", left.transform, "PREVENT OVERHEAT", 7.2f, () =>
            {
                _asc.SetThrustBool("LimitToPreventOverheats", !_asc.GetThrustBool("LimitToPreventOverheats"));
                SyncFromMechJeb(FlightGlobals.ActiveVessel, false);
            }, out _limOhBg, out _limOhLbl);
            VectorResources.SetTopLeft(_limOhBg.rectTransform, 6f, 20f, 196f, 18f);

            VectorResources.CreateButton("LimQ", left.transform, "MAX Q", 7.2f, () =>
            {
                _asc.SetThrustBool("LimitDynamicPressure", !_asc.GetThrustBool("LimitDynamicPressure"));
                SyncFromMechJeb(FlightGlobals.ActiveVessel, false);
            }, out _limQBg, out _limQLbl);
            VectorResources.SetTopLeft(_limQBg.rectTransform, 6f, 43f, 76f, 18f);
            _inpMaxQ = CreateField(left.transform, "MaxQ", 122f, 43f, 58f, v => _asc.SetThrustText("MaxDynamicPressure", v));
            CreateUnit(left.transform, "Pa", 183f, 43f, 18f);

            VectorResources.CreateButton("LimAcc", left.transform, "ACCEL", 7.2f, () =>
            {
                _asc.SetThrustBool("LimitAcceleration", !_asc.GetThrustBool("LimitAcceleration"));
                SyncFromMechJeb(FlightGlobals.ActiveVessel, false);
            }, out _limAccBg, out _limAccLbl);
            VectorResources.SetTopLeft(_limAccBg.rectTransform, 6f, 66f, 76f, 18f);
            _inpMaxAcc = CreateField(left.transform, "MaxA", 122f, 66f, 46f, v => _asc.SetThrustText("MaxAcceleration", v));
            CreateUnit(left.transform, "m/s2", 171f, 66f, 32f);

            VectorResources.CreateButton("LimMaxT", left.transform, "MAX THR", 7.2f, () =>
            {
                _asc.SetThrustBool("LimitThrottle", !_asc.GetThrustBool("LimitThrottle"));
                SyncFromMechJeb(FlightGlobals.ActiveVessel, false);
            }, out _limMaxThrBg, out _limMaxThrLbl);
            VectorResources.SetTopLeft(_limMaxThrBg.rectTransform, 6f, 89f, 76f, 18f);
            _inpMaxThr = CreateField(left.transform, "MaxT", 134f, 89f, 50f, v => _asc.SetThrustText("MaxThrottle", v));
            CreateUnit(left.transform, "%", 187f, 89f, 14f);

            VectorResources.CreateButton("LimMinT", left.transform, "MIN THR", 7.2f, () =>
            {
                _asc.SetThrustBool("LimiterMinThrottle", !_asc.GetThrustBool("LimiterMinThrottle"));
                SyncFromMechJeb(FlightGlobals.ActiveVessel, false);
            }, out _limMinThrBg, out _limMinThrLbl);
            VectorResources.SetTopLeft(_limMinThrBg.rectTransform, 6f, 112f, 76f, 18f);
            _inpMinThr = CreateField(left.transform, "MinT", 134f, 112f, 50f, v => _asc.SetThrustText("MinThrottle", v));
            CreateUnit(left.transform, "%", 187f, 112f, 14f);

            VectorResources.CreateButton("LimEc", left.transform, "EC LO/HI", 7.2f, () =>
            {
                _asc.SetThrustBool("ElectricThrottle", !_asc.GetThrustBool("ElectricThrottle"));
                SyncFromMechJeb(FlightGlobals.ActiveVessel, false);
            }, out _limEcBg, out _limEcLbl);
            VectorResources.SetTopLeft(_limEcBg.rectTransform, 6f, 135f, 76f, 18f);
            _inpEcLo = CreateField(left.transform, "EcL", 104f, 135f, 40f, v => _asc.SetThrustText("ElectricThrottleLo", v));
            _inpEcHi = CreateField(left.transform, "EcH", 148f, 135f, 40f, v => _asc.SetThrustText("ElectricThrottleHi", v));
            CreateUnit(left.transform, "%", 190f, 135f, 14f);

            // Right Column: ATTITUDE & AERO (208 x 164)
            var right = VectorResources.CreatePanel("AeroCol", p, VectorResources.WellBg, Color.clear, 0f);
            VectorResources.SetTopLeft(right.rectTransform, 212f, 0f, 208f, 164f);
            var rh = VectorResources.CreateText("RH", right.transform, "ATTITUDE & AERO", 7.2f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(rh.rectTransform, 6f, 4f, 140f, 12f);

            VectorResources.CreateButton("LimRoll", right.transform, "FORCE ROLL", 7.2f, () =>
            {
                _asc.SetSettingBool("ForceRoll", !_asc.GetSettingBool("ForceRoll"));
                SyncFromMechJeb(FlightGlobals.ActiveVessel, false);
            }, out _limRollBg, out _limRollLbl);
            VectorResources.SetTopLeft(_limRollBg.rectTransform, 6f, 20f, 196f, 18f);

            CreateLbl(right.transform, "CLM", 6f, 43f, 28f);
            _inpClmRoll = CreateField(right.transform, "CRol", 38f, 43f, 48f, v => _asc.SetSettingText("VerticalRoll", v));
            CreateUnit(right.transform, "°", 88f, 43f, 10f);
            CreateLbl(right.transform, "TRN", 106f, 43f, 28f);
            _inpTrnRoll = CreateField(right.transform, "TRol", 138f, 43f, 48f, v => _asc.SetSettingText("TurnRoll", v));
            CreateUnit(right.transform, "°", 188f, 43f, 10f);

            CreateLbl(right.transform, "ROLL ALT", 6f, 66f, 64f);
            _inpRollAlt = CreateField(right.transform, "RAlt", 122f, 66f, 60f, v => _asc.SetSettingText("RollAltitude", v));
            CreateUnit(right.transform, "m", 185f, 66f, 16f);

            VectorResources.CreateButton("LimAoa", right.transform, "AoA", 7.2f, () =>
            {
                _asc.SetSettingBool("LimitAoA", !_asc.GetSettingBool("LimitAoA"));
                SyncFromMechJeb(FlightGlobals.ActiveVessel, false);
            }, out _limAoaBg, out _limAoaLbl);
            VectorResources.SetTopLeft(_limAoaBg.rectTransform, 6f, 89f, 54f, 18f);
            _inpMaxAoa = CreateField(right.transform, "MAoa", 68f, 89f, 46f, v => _asc.SetSettingText("MaxAoA", v));
            CreateUnit(right.transform, "°", 116f, 89f, 10f);
            _curAoaLbl = VectorResources.CreateText("CAoa", right.transform, "(0.0°)", 7.4f, VectorResources.Ok, TextAlignmentOptions.Right);
            VectorResources.SetTopLeft(_curAoaLbl.rectTransform, 130f, 89f, 72f, 18f);

            CreateLbl(right.transform, "Q FADE", 6f, 112f, 54f);
            _inpQFade = CreateField(right.transform, "QFd", 122f, 112f, 58f, v => _asc.SetSettingText("AOALimitFadeoutPressure", v));
            CreateUnit(right.transform, "Pa", 183f, 112f, 18f);

            VectorResources.CreateButton("LimCorr", right.transform, "CORR STR", 7.2f, () =>
            {
                _asc.SetSettingBool("CorrectiveSteering", !_asc.GetSettingBool("CorrectiveSteering"));
                SyncFromMechJeb(FlightGlobals.ActiveVessel, false);
            }, out _limCorrBg, out _limCorrLbl);
            VectorResources.SetTopLeft(_limCorrBg.rectTransform, 6f, 135f, 86f, 18f);
            CreateLbl(right.transform, "G", 124f, 135f, 14f);
            _inpCorrGain = CreateField(right.transform, "CGn", 142f, 135f, 60f, v => _asc.SetSettingText("CorrectiveSteeringGain", v));
        }

        // ==================== TAB 4: AUTO ====================
        private void BuildAutoPane(Transform p)
        {
            var asWell = VectorResources.CreatePanel("AsWell", p, VectorResources.WellBg, Color.clear, 0f);
            VectorResources.SetTopLeft(asWell.rectTransform, 0f, 0f, 420f, 114f);

            var ah = VectorResources.CreateText("AH", asWell.transform, "AUTOSTAGE", 7.2f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(ah.rectTransform, 6f, 5f, 86f, 14f);

            // Pre-launch FMRS Arm sync pill right next to AUTOSTAGE ENABLED (only shown when FMRS installed!)
            VectorResources.CreateButton("FmrsArm", asWell.transform, "FMRS ARM", 7.2f, () =>
            {
                if (_fmrs != null && _fmrs.IsInstalled)
                {
                    _fmrs.IsArmed = !_fmrs.IsArmed;
                    SyncFromMechJeb(FlightGlobals.ActiveVessel, false);
                }
            }, out _fmrsArmBg, out _fmrsArmLbl);
            VectorResources.SetTopLeft(_fmrsArmBg.rectTransform, 244f, 4f, 82f, 17f);
            _fmrsArmBg.gameObject.SetActive(_fmrs != null && _fmrs.IsInstalled);

            VectorResources.CreateButton("AsEn", asWell.transform, "ENABLED", 7.2f, () =>
            {
                _asc.Autostage = !_asc.Autostage;
                SyncFromMechJeb(FlightGlobals.ActiveVessel, false);
            }, out _asEnBg, out _asEnLbl);
            VectorResources.SetTopLeft(_asEnBg.rectTransform, 332f, 4f, 82f, 17f);

            // Row 1: PRE | POST | STOP STG | CLAMP %
            CreateLbl(asWell.transform, "PRE", 6f, 29f, 28f);
            _inpAsPre = CreateField(asWell.transform, "AsPr", 36f, 29f, 44f, v => _asc.SetStagingText("AutostagePreDelay", v));
            CreateUnit(asWell.transform, "s", 82f, 29f, 12f);

            CreateLbl(asWell.transform, "POST", 108f, 29f, 34f);
            _inpAsPost = CreateField(asWell.transform, "AsPo", 144f, 29f, 44f, v => _asc.SetStagingText("AutostagePostDelay", v));
            CreateUnit(asWell.transform, "s", 190f, 29f, 12f);

            CreateLbl(asWell.transform, "STOP", 216f, 29f, 34f);
            _inpAsStop = CreateField(asWell.transform, "AsSt", 252f, 29f, 40f, v => _asc.SetStagingText("AutostageLimit", v));

            CreateLbl(asWell.transform, "CLMP", 310f, 29f, 36f);
            _inpAsClamp = CreateField(asWell.transform, "AsCl", 350f, 29f, 46f, v => _asc.SetStagingText("ClampAutoStageThrustPct", v));
            CreateUnit(asWell.transform, "%", 399f, 29f, 12f);

            // Row 2: FAIRING Q | ALT | FLUX
            CreateLbl(asWell.transform, "FAIRING", 6f, 57f, 54f);
            CreateLbl(asWell.transform, "Q", 76f, 57f, 14f);
            _inpFairQ = CreateField(asWell.transform, "FrQ", 92f, 57f, 46f, v => _asc.SetStagingText("FairingMaxDynamicPressure", v));
            CreateUnit(asWell.transform, "kPa", 141f, 57f, 26f);

            CreateLbl(asWell.transform, "ALT", 184f, 57f, 26f);
            _inpFairAlt = CreateField(asWell.transform, "FrA", 212f, 57f, 46f, v => _asc.SetStagingText("FairingMinAltitude", v));
            CreateUnit(asWell.transform, "km", 261f, 57f, 20f);

            CreateLbl(asWell.transform, "FLX", 296f, 57f, 26f);
            _inpFairFlx = CreateField(asWell.transform, "FrF", 324f, 57f, 68f, v => _asc.SetStagingText("FairingMaxAerothermalFlux", v));
            CreateUnit(asWell.transform, "W", 396f, 57f, 16f);

            // Row 3: HOTSTAGE + s | DROP SRB + s
            VectorResources.CreateButton("AsHot", asWell.transform, "HOTSTAGE", 7.2f, () =>
            {
                _asc.SetStagingBool("HotStaging", !_asc.GetStagingBool("HotStaging"));
                SyncFromMechJeb(FlightGlobals.ActiveVessel, false);
            }, out _asHotBg, out _asHotLbl);
            VectorResources.SetTopLeft(_asHotBg.rectTransform, 6f, 86f, 88f, 18f);
            _inpHotLead = CreateField(asWell.transform, "HotL", 98f, 86f, 46f, v => _asc.SetStagingText("HotStagingLeadTime", v));
            CreateUnit(asWell.transform, "s", 147f, 86f, 12f);

            VectorResources.CreateButton("AsSrb", asWell.transform, "DROP SRB", 7.2f, () =>
            {
                _asc.SetStagingBool("DropSolids", !_asc.GetStagingBool("DropSolids"));
                SyncFromMechJeb(FlightGlobals.ActiveVessel, false);
            }, out _asSrbBg, out _asSrbLbl);
            VectorResources.SetTopLeft(_asSrbBg.rectTransform, 244f, 86f, 88f, 18f);
            _inpSrbLead = CreateField(asWell.transform, "SrbL", 336f, 86f, 54f, v => _asc.SetStagingText("DropSolidsLeadTime", v));
            CreateUnit(asWell.transform, "s", 394f, 86f, 14f);

            // POST-ASCENT (y=118..162, full 420 px width)
            var postWell = VectorResources.CreatePanel("PostWell", p, VectorResources.WellBg, Color.clear, 0f);
            VectorResources.SetTopLeft(postWell.rectTransform, 0f, 118f, 420f, 44f);

            var ph2 = VectorResources.CreateText("PH2", postWell.transform, "POST-ASCENT", 7.2f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(ph2.rectTransform, 6f, 4f, 120f, 12f);

            string[] postNames = { "SOLAR", "ANTENNA", "AUTO-WARP", "SKIP CIRC" };
            for (int i = 0; i < 4; i++)
            {
                int idx = i;
                VectorResources.CreateButton("Post_" + i, postWell.transform, postNames[i], 7.2f, () => ToggleQuickFlag(idx + 1), out _postBgs[i], out _postLbls[i]);
                VectorResources.SetTopLeft(_postBgs[i].rectTransform, 6f + i * 103f, 20f, 99f, 18f);
            }
        }

        private void ToggleQuickFlag(int idx)
        {
            switch (idx)
            {
                case 0: _asc.Autostage = !_asc.Autostage; break;
                case 1: _asc.SetSettingBool("AutodeploySolarPanels", !_asc.GetSettingBool("AutodeploySolarPanels")); break;
                case 2: _asc.SetSettingBool("AutoDeployAntennas", !_asc.GetSettingBool("AutoDeployAntennas")); break;
                case 3: _asc.Autowarp = !_asc.Autowarp; break;
                case 4: _asc.SetSettingBool("SkipCircularization", !_asc.GetSettingBool("SkipCircularization")); break;
            }
            SyncFromMechJeb(FlightGlobals.ActiveVessel, false);
        }

        private void SwitchTab(int idx)
        {
            _activeTab = idx;
            for (int i = 0; i < 4; i++)
            {
                bool on = i == idx;
                _panes[i].SetActive(on);
                VectorResources.SetButtonStyle(_tabBgs[i], _tabLbls[i],
                    on ? VectorResources.AccentFill : VectorResources.WellBg,
                    on ? VectorResources.Accent : VectorResources.Line,
                    on ? VectorResources.Accent : VectorResources.FgMuted);
            }
            if (_popup.IsOpen) SyncFromMechJeb(FlightGlobals.ActiveVessel, true);
        }

        private void SyncFromMechJeb(Vessel v, bool syncInputs)
        {
            bool avail = _asc.IsAvailable;
            bool pvg = avail && _asc.IsPvg;
            bool engaged = avail && _asc.IsEngaged;
            bool timed = avail && _asc.IsTimedLaunch;

            // Header profile segment
            VectorResources.SetButtonStyle(_profClscBg, _profClscLbl,
                !pvg ? VectorResources.AmberFill : VectorResources.WellBg,
                !pvg ? VectorResources.Amber : VectorResources.Line,
                !pvg ? VectorResources.Amber : VectorResources.FgMuted);
            VectorResources.SetButtonStyle(_profPvgBg, _profPvgLbl,
                pvg ? VectorResources.AmberFill : VectorResources.WellBg,
                pvg ? VectorResources.Amber : VectorResources.Line,
                pvg ? VectorResources.Amber : VectorResources.FgMuted);

            // Footer status & Engage button
            if (!avail)
            {
                _statusDot.FillColor = VectorResources.FgDim;
                _statusLbl.text = "MECHJEB CORE NOT FOUND ON VESSEL";
                _engageLbl.text = "UNAVAILABLE";
                VectorResources.SetButtonStyle(_engageBg, _engageLbl, VectorResources.Surface1, VectorResources.Line, VectorResources.FgMuted);
            }
            else if (timed)
            {
                double tm = Math.Max(0.0, _asc.TMinus);
                _statusDot.FillColor = VectorResources.Amber;
                _statusLbl.text = $"COUNTDOWN · T-{(int)(tm / 60):00}m{(int)(tm % 60):00}s";
                _engageLbl.text = "DISENGAGE";
                VectorResources.SetButtonStyle(_engageBg, _engageLbl, VectorResources.DangerFill, VectorResources.Danger, VectorResources.Danger);
            }
            else if (engaged)
            {
                _statusDot.FillColor = VectorResources.Ok;
                _statusLbl.text = pvg ? _asc.GetPvgReadout() : _asc.Status.ToUpperInvariant();
                _engageLbl.text = "DISENGAGE";
                VectorResources.SetButtonStyle(_engageBg, _engageLbl, VectorResources.DangerFill, VectorResources.Danger, VectorResources.Danger);
            }
            else
            {
                _statusDot.FillColor = VectorResources.FgDim;
                _statusLbl.text = "PRELAUNCH · READY";
                _engageLbl.text = "ENGAGE";
                VectorResources.SetButtonStyle(_engageBg, _engageLbl, VectorResources.OkFill, VectorResources.Ok, VectorResources.Ok);
            }
            _statusDot.SetVerticesDirty();

            if (!avail) return;

            // Shared synced flags
            bool asOn = _asc.Autostage;
            bool solOn = _asc.GetSettingBool("AutodeploySolarPanels");
            bool antOn = _asc.GetSettingBool("AutoDeployAntennas");
            bool warpOn = _asc.Autowarp;
            bool skipOn = _asc.GetSettingBool("SkipCircularization");

            // TAB 1: TARGET
            _profTagLbl.text = pvg ? "PVG" : "CLASSIC";
            _pvgOrbitRow.SetActive(pvg);
            bool showApGuard = !pvg && _apgUiBuilt;
            _classicApGuardQuickRow.SetActive(showApGuard);
            if (showApGuard)
            {
                SyncApGuardControls(engaged);
            }
            _timerRow.SetActive(timed);
            _ovrWarpBg.gameObject.SetActive(!timed);
            if (timed)
            {
                double tm = Math.Max(0.0, _asc.TMinus);
                _timerLbl.text = $"WARPING · T-{(int)(tm / 60):00}m{(int)(tm % 60):00}s";
            }

            Orbit tgt = v?.targetObject?.GetOrbit();
            if (tgt != null && v.mainBody != null && tgt.referenceBody == v.mainBody)
            {
                _tgtInfoLbl.text = $"TGT · {v.targetObject.GetName()} ({tgt.inclination:0.0}°)";
                _tgtInfoLbl.color = VectorResources.Accent;
                _toPlaneLbl.text = "TO PLANE";
            }
            else
            {
                _tgtInfoLbl.text = pvg ? "NO TARGET · LAN LAUNCH" : "SELECT TARGET FOR TIMED LAUNCH";
                _tgtInfoLbl.color = VectorResources.FgMuted;
                _toPlaneLbl.text = pvg ? "TO LAN" : "TO PLANE";
            }

            StyleToggle(_ovrWarpBg, _ovrWarpLbl, _asc.GetSettingBool("OverrideWarpToPlane"), false);
            StyleToggle(_qBgs[0], _qLbls[0], asOn, false);
            StyleToggle(_qBgs[1], _qLbls[1], solOn, false);
            StyleToggle(_qBgs[2], _qLbls[2], antOn, false);
            StyleToggle(_qBgs[3], _qLbls[3], warpOn, false);
            StyleToggle(_qBgs[4], _qLbls[4], skipOn, true);

            // TAB 2: PATH
            _classicPathGo.SetActive(!pvg);
            _pvgPathGo.SetActive(pvg);
            if (!pvg)
            {
                bool autoP = _asc.GetSettingBool("AutoPath");
                StyleToggle(_autoTurnBg, _autoTurnLbl, autoP, false);
                _autoTurnBox.SetActive(autoP);
                _manTurnBox.SetActive(!autoP);
                if (syncInputs)
                {
                    _suppressSliders = true;
                    _slAlt.value = Mathf.Clamp(_asc.GetSettingFloat("AutoTurnPerc") * 200f, 1f, 210f);
                    _slVel.value = Mathf.Clamp(_asc.GetSettingFloat("AutoTurnSpdFactor") * 2f, 8f, 160f);
                    _slShape.value = Mathf.Clamp((float)(_asc.GetSettingDouble("TurnShapeExponent") * 100.0), 0f, 100f);
                    _suppressSliders = false;
                }
                if (_activeTab == 1) RedrawCurve(v);
            }
            else
            {
                _pvgStatsLbl.text = _asc.GetPvgReadout();
                StyleToggle(_pvgKeepThrBg, _pvgKeepThrLbl, _asc.RssKeepThrottle, false);
                StyleToggle(_pvgOptBg, _pvgOptLbl, _asc.GetSettingBool("OptimizeStageFlag"), false);
                StyleToggle(_pvgUngBg, _pvgUngLbl, _asc.GetSettingBool("UnguidedStagesFlag"), false);
                StyleToggle(_pvgCoastBg, _pvgCoastLbl, _asc.GetSettingBool("CoastStageFlag"), false);
                bool before = _asc.GetSettingBool("CoastBeforeFlag");
                _pvgCoastOrdLbl.text = before ? "BEFORE" : "AFTER";
                VectorResources.SetButtonStyle(_pvgCoastOrdBg, _pvgCoastOrdLbl, VectorResources.AccentFill, VectorResources.Accent, VectorResources.Accent);
                StyleToggle(_pvgFixBg, _pvgFixLbl, _asc.GetSettingBool("FixedCoast"), false);
                StyleToggle(_pvgQaBg, _pvgQaLbl, _asc.GetSettingBool("LimitQaEnabled"), false);
            }

            // TAB 3: LIMITS
            StyleToggle(_limOhBg, _limOhLbl, _asc.GetThrustBool("LimitToPreventOverheats"), false);
            StyleToggle(_limQBg, _limQLbl, _asc.GetThrustBool("LimitDynamicPressure"), false);
            StyleToggle(_limAccBg, _limAccLbl, _asc.GetThrustBool("LimitAcceleration"), false);
            StyleToggle(_limMaxThrBg, _limMaxThrLbl, _asc.GetThrustBool("LimitThrottle"), false);
            StyleToggle(_limMinThrBg, _limMinThrLbl, _asc.GetThrustBool("LimiterMinThrottle"), false);
            StyleToggle(_limEcBg, _limEcLbl, _asc.GetThrustBool("ElectricThrottle"), false);
            StyleToggle(_limRollBg, _limRollLbl, _asc.GetSettingBool("ForceRoll"), false);
            bool aoaLim = _asc.GetSettingBool("LimitAoA");
            StyleToggle(_limAoaBg, _limAoaLbl, aoaLim, false);
            _curAoaLbl.text = $"({_asc.CurrentMaxAoA:0.0}°)";
            _curAoaLbl.color = _asc.GetSettingBool("LimitingAoA") ? VectorResources.Amber : VectorResources.Ok;
            StyleToggle(_limCorrBg, _limCorrLbl, _asc.GetSettingBool("CorrectiveSteering"), false);

            // TAB 4: AUTO
            StyleToggle(_asEnBg, _asEnLbl, asOn, false);
            StyleToggle(_asHotBg, _asHotLbl, _asc.GetStagingBool("HotStaging"), false);
            StyleToggle(_asSrbBg, _asSrbLbl, _asc.GetStagingBool("DropSolids"), false);
            StyleToggle(_postBgs[0], _postLbls[0], solOn, false);
            StyleToggle(_postBgs[1], _postLbls[1], antOn, false);
            StyleToggle(_postBgs[2], _postLbls[2], warpOn, false);
            StyleToggle(_postBgs[3], _postLbls[3], skipOn, true);

            if (_fmrs != null && _fmrs.IsInstalled)
            {
                _fmrsArmBg.gameObject.SetActive(true);
                StyleToggle(_fmrsArmBg, _fmrsArmLbl, _fmrs.IsArmed, false);
            }

            if (syncInputs) SyncAllTextInputs();
        }

        private void SyncAllTextInputs()
        {
            Quiet(_inpAlt, _asc.GetSettingText("DesiredOrbitAltitude"));
            Quiet(_inpInc, _asc.GetSettingText("DesiredInclination"));
            Quiet(_inpAp, _asc.GetSettingText("DesiredApoapsis"));
            Quiet(_inpAtt, _asc.GetSettingText("DesiredAttachAlt"));
            Quiet(_inpFpa, _asc.GetSettingText("DesiredFPA"));
            Quiet(_inpLan, _asc.GetSettingText("DesiredLan"));
            Quiet(_inpTCount, _asc.GetSettingText("WarpCountDown"));
            Quiet(_inpLanDiff, _asc.GetSettingText("LaunchLANDifference"));
            Quiet(_inpPhase, _asc.GetSettingText("LaunchPhaseAngle"));

            Quiet(_inpEndAng, _asc.GetSettingText("TurnEndAngle"));
            Quiet(_inpShape, _asc.GetSettingText("TurnShapeExponent"));
            Quiet(_inpManStartAlt, _asc.GetSettingText("TurnStartAltitude"));
            Quiet(_inpManStartVel, _asc.GetSettingText("TurnStartVelocity"));
            Quiet(_inpManEndAlt, _asc.GetSettingText("TurnEndAltitude"));
            if (_apgUiBuilt)
            {
                Quiet(_inpApgTarget, _asc.ApGuardManualTarget.ToString("0.#", CultureInfo.InvariantCulture));
                Quiet(_inpApgMaxPitch, _asc.ApGuardMaxPitch.ToString("0.#", CultureInfo.InvariantCulture));
            }

            Quiet(_inpPvgMinDv, _asc.GetSettingText("MinDeltaV"));
            Quiet(_inpPvgLastStg, _asc.GetSettingText("LastStage"));
            Quiet(_inpPvgOptStg, _asc.GetSettingText("OptimizeStageInternal"));
            Quiet(_inpPvgUnguided, _asc.GetSettingText("UnguidedStagesInternal"));
            Quiet(_inpPvgCoastStg, _asc.GetSettingText("CoastStageInternal"));
            Quiet(_inpPvgFixLen, _asc.GetSettingText("FixedCoastLength"));
            Quiet(_inpPvgUll, _asc.UllageLeadText);
            Quiet(_inpPvgPre, _asc.GetSettingText("PreStageTime"));
            Quiet(_inpPvgQa, _asc.GetSettingText("LimitQa"));

            Quiet(_inpMaxQ, _asc.GetThrustText("MaxDynamicPressure"));
            Quiet(_inpMaxAcc, _asc.GetThrustText("MaxAcceleration"));
            Quiet(_inpMaxThr, _asc.GetThrustText("MaxThrottle"));
            Quiet(_inpMinThr, _asc.GetThrustText("MinThrottle"));
            Quiet(_inpEcLo, _asc.GetThrustText("ElectricThrottleLo"));
            Quiet(_inpEcHi, _asc.GetThrustText("ElectricThrottleHi"));

            Quiet(_inpClmRoll, _asc.GetSettingText("VerticalRoll"));
            Quiet(_inpTrnRoll, _asc.GetSettingText("TurnRoll"));
            Quiet(_inpRollAlt, _asc.GetSettingText("RollAltitude"));
            Quiet(_inpMaxAoa, _asc.GetSettingText("MaxAoA"));
            Quiet(_inpQFade, _asc.GetSettingText("AOALimitFadeoutPressure"));
            Quiet(_inpCorrGain, _asc.GetSettingText("CorrectiveSteeringGain"));

            Quiet(_inpAsPre, _asc.GetStagingText("AutostagePreDelay"));
            Quiet(_inpAsPost, _asc.GetStagingText("AutostagePostDelay"));
            Quiet(_inpAsStop, _asc.GetStagingText("AutostageLimit"));
            Quiet(_inpAsClamp, _asc.GetStagingText("ClampAutoStageThrustPct"));
            Quiet(_inpFairQ, _asc.GetStagingText("FairingMaxDynamicPressure"));
            Quiet(_inpFairAlt, _asc.GetStagingText("FairingMinAltitude"));
            Quiet(_inpFairFlx, _asc.GetStagingText("FairingMaxAerothermalFlux"));
            Quiet(_inpHotLead, _asc.GetStagingText("HotStagingLeadTime"));
            Quiet(_inpSrbLead, _asc.GetStagingText("DropSolidsLeadTime"));
        }

        private void SyncApGuardControls(bool engaged)
        {
            bool enabled = _asc.ApGuardEnabled;
            bool autoTarget = _asc.ApGuardAutoTarget;
            double manualSec = _asc.ApGuardManualTarget;
            double maxPitch = _asc.ApGuardMaxPitch;

            bool isActive = false;
            bool isArmed = false;
            double liftDeg = 0.0;
            double signedTAp = 0.0;
            double targetTAp = 0.0;
            bool hasTel = engaged && enabled && _asc.TryGetApGuardTelemetry(
                out isActive,
                out isArmed,
                out liftDeg,
                out _,
                out signedTAp,
                out targetTAp);

            if (!hasTel)
            {
                isActive = false;
                isArmed = false;
                liftDeg = 0.0;
                signedTAp = 0.0;
                targetTAp = 0.0;
            }

            // Tab 1 quick row + Tab 2 path row toggles
            StyleToggle(_qApgBg, _qApgLbl, enabled, isActive);
            StyleToggle(_apgEnBg, _apgEnLbl, enabled, isActive);

            _qApgAutoBg.gameObject.SetActive(enabled);
            _apgParamsGo.SetActive(enabled);

            if (enabled)
            {
                string modeStr = autoTarget ? "AUTO" : "MAN";
                _qApgAutoLbl.text = modeStr;
                _apgAutoLbl.text = modeStr;
                Color modeFill = autoTarget ? VectorResources.AccentFill : VectorResources.Surface1;
                Color modeBorder = autoTarget ? VectorResources.Accent : VectorResources.Line;
                Color modeFg = autoTarget ? VectorResources.Accent : VectorResources.Fg2;
                VectorResources.SetButtonStyle(_qApgAutoBg, _qApgAutoLbl, modeFill, modeBorder, modeFg);
                VectorResources.SetButtonStyle(_apgAutoBg, _apgAutoLbl, modeFill, modeBorder, modeFg);

                _apgAutoTargetLbl.gameObject.SetActive(autoTarget);
                _apgManTargetGo.SetActive(!autoTarget);
            }

            // Compute compact integer state hash so TMP strings only rebuild when rounded values change
            int liftTenths = (int)Math.Round(liftDeg * 10.0);
            int signedSec = (int)Math.Round(signedTAp);
            int targetSec = (int)Math.Round(targetTAp);
            int manInt = (int)Math.Round(manualSec);
            int maxInt = (int)Math.Round(maxPitch);

            int hash = (enabled ? 1 : 0) |
                       ((autoTarget ? 1 : 0) << 1) |
                       ((hasTel ? 1 : 0) << 2) |
                       ((isActive ? 1 : 0) << 3) |
                       ((isArmed ? 1 : 0) << 4);
            unchecked
            {
                hash = (hash * 397) ^ liftTenths;
                hash = (hash * 397) ^ signedSec;
                hash = (hash * 397) ^ targetSec;
                hash = (hash * 397) ^ manInt;
                hash = (hash * 397) ^ maxInt;
            }

            if (hash == _lastApgStateHash)
            {
                return;
            }
            _lastApgStateHash = hash;

            Quiet(_inpApgTarget, manualSec.ToString("0.#", CultureInfo.InvariantCulture));
            Quiet(_inpApgMaxPitch, maxPitch.ToString("0.#", CultureInfo.InvariantCulture));

            if (!enabled)
            {
                _qApgInfoLbl.text = string.Empty;
                _apgLiveLbl.text = string.Empty;
                return;
            }

            // Auto target label inside PATH well
            if (autoTarget)
            {
                _apgAutoTargetLbl.text = (hasTel && targetSec > 0)
                    ? $"TGT {targetSec}s"
                    : "12-35s";
            }

            // Live status readouts (no idle status filler; amber only on active pitch takeover)
            if (hasTel && isActive)
            {
                string liftStr = (liftTenths * 0.1).ToString("0.0", CultureInfo.InvariantCulture);
                _apgLiveLbl.text = $"+{liftStr}° · {signedSec}s";
                _apgLiveLbl.color = VectorResources.Amber;

                _qApgInfoLbl.text = $"+{liftStr}° · TAP {signedSec}s";
                _qApgInfoLbl.color = VectorResources.Amber;
            }
            else if (hasTel && isArmed)
            {
                _apgLiveLbl.text = $"TAP {signedSec}s";
                _apgLiveLbl.color = VectorResources.FgMuted;

                _qApgInfoLbl.text = $"TAP {signedSec}s · MAX {maxInt}°";
                _qApgInfoLbl.color = VectorResources.FgMuted;
            }
            else
            {
                _apgLiveLbl.text = string.Empty;

                _qApgInfoLbl.text = autoTarget
                    ? $"12-35s · MAX {maxInt}°"
                    : $"{manInt}s · MAX {maxInt}°";
                _qApgInfoLbl.color = VectorResources.FgMuted;
            }
        }

        private void RedrawCurve(Vessel v)
        {
            if (_curve == null || !_asc.IsAvailable) return;
            bool autoP = _asc.GetSettingBool("AutoPath");
            double startKm = autoP ? _asc.AutoTurnStartAltKm : (_asc.GetSettingDouble("TurnStartAltitude") / 1000.0);
            double startVel = autoP ? _asc.AutoTurnStartVelMs : _asc.GetSettingDouble("TurnStartVelocity");
            double endKm = autoP ? _asc.AutoTurnEndAltKm : (_asc.GetSettingDouble("TurnEndAltitude") / 1000.0);
            double exp = _asc.GetSettingDouble("TurnShapeExponent");
            double endAng = _asc.GetSettingDouble("TurnEndAngle");

            if (endKm < 1.0) endKm = 70.0;
            _curve.TurnStartKm = startKm;
            _curve.TurnEndKm = endKm;
            _curve.TurnShapeExponent = exp;
            _curve.TurnEndAngleDeg = endAng;
            _curve.MaxAtmoKm = (v?.mainBody != null && v.mainBody.atmosphere) ? v.mainBody.atmosphereDepth / 1000.0 : 0.0;
            _curve.CurrentAltKm = (v != null && _asc.IsEngaged) ? v.altitude / 1000.0 : -1.0;
            _curve.SetVerticesDirty();

            string sk = startKm >= 10.0 ? $"{startKm:0} km" : $"{startKm:0.0} km";
            string sv = $"{startVel:0} m/s";
            string ek = $"{endKm:0} km";
            _slAltLbl.text = sk;
            _slVelLbl.text = sv;
            _slShapeLbl.text = $"{exp * 100.0:0.#}%";
            _curveMetaLbl.text = $"START {sk} · {sv} · END {ek}";
        }

        private static void Quiet(TMP_InputField f, string val)
        {
            if (f != null && !f.isFocused && !string.IsNullOrEmpty(val))
                VectorResources.SetInputTextQuiet(f, val);
        }

        private static void StyleToggle(VectorRectGraphic bg, TextMeshProUGUI lbl, bool on, bool amber)
        {
            if (on)
            {
                Color fill = amber ? VectorResources.AmberFill : VectorResources.OkFill;
                Color border = amber ? VectorResources.Amber : VectorResources.Ok;
                VectorResources.SetButtonStyle(bg, lbl, fill, border, border);
            }
            else
            {
                VectorResources.SetButtonStyle(bg, lbl, VectorResources.Surface1, VectorResources.Line, VectorResources.FgMuted);
            }
        }

        private static void CreateLbl(Transform p, string txt, float x, float y, float w)
        {
            var l = VectorResources.CreateText("L_" + txt, p, txt, 7.6f, VectorResources.Fg2, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(l.rectTransform, x, y, w, 17f);
        }

        private static void CreateUnit(Transform p, string txt, float x, float y, float w)
        {
            var l = VectorResources.CreateText("U_" + txt, p, txt, 7.3f, VectorResources.FgMuted, TextAlignmentOptions.Left);
            VectorResources.SetTopLeft(l.rectTransform, x, y, w, 17f);
        }

        private static TMP_InputField CreateField(Transform p, string name, float x, float y, float w, Action<string> onEnd,
            TMP_InputField.ContentType ctype = TMP_InputField.ContentType.DecimalNumber)
        {
            var inp = VectorResources.CreateInputField(name, p, "", "", 8.0f, ctype, TextAlignmentOptions.Right);
            VectorResources.SetTopLeft(inp.GetComponent<RectTransform>(), x, y, w, 17f);
            inp.onEndEdit.AddListener(v => onEnd?.Invoke(v));
            return inp;
        }

        private static Slider CreateCompactSlider(Transform p, string name, float x, float y, float w, float min, float max, Action<float> onChanged)
        {
            var go = VectorResources.CreateUIObject(name, p);
            VectorResources.SetTopLeft(go.GetComponent<RectTransform>(), x, y, w, 12f);

            var track = VectorResources.CreatePanel("Track", go.transform, VectorResources.Surface2, Color.clear, 0f);
            VectorResources.Stretch(track.rectTransform, 0f, 4f, 0f, 4f);

            var handleArea = VectorResources.CreateUIObject("HandleArea", go.transform);
            VectorResources.Stretch(handleArea.GetComponent<RectTransform>(), 3f, 0f, 3f, 0f);

            var knob = VectorResources.CreatePanel("Handle", handleArea.transform, VectorResources.Accent, Color.clear, 0f, true);
            knob.rectTransform.sizeDelta = new Vector2(8f, 12f);

            var sl = go.AddComponent<Slider>();
            sl.minValue = min;
            sl.maxValue = max;
            sl.handleRect = knob.rectTransform;
            sl.targetGraphic = knob;
            sl.direction = Slider.Direction.LeftToRight;
            sl.transition = Selectable.Transition.None;
            sl.onValueChanged.AddListener(v => onChanged?.Invoke(v));
            return sl;
        }
    }
}
