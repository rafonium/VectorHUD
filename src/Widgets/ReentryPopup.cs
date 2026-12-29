using System;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using VectorHUD.Core;
using VectorHUD.Integrations;
using VectorHUD.Rendering;
using VectorHUD.Windowing;

namespace VectorHUD.Widgets
{
    /// <summary>
    /// Native Fixed-Height Header-Draggable REENTRY & TRAJECTORIES Popup (388x224, exact sibling of LaunchGuidancePopup):
    /// - 5 tabs: IMP | DSC (interactive VectorDescentCurveGraphic) | GUID (Roll Reversal S-Turn + live VectorBankCorridorGraphic)
    ///   | TGT (PICK ON MAP & auto LaunchSites) | CFG.
    /// - Footer includes 1-click TRJ GUID auto-tracking toggle (feeds Direct or Stability-Axis Banked attitude into SmartASS & StarshipFlaps).
    /// - Zero spin arrows, zero filler copy, zero layout drift, 0 B/frame steady-state text updates via ZeroAllocFormatter.
    /// </summary>
    public sealed class ReentryPopup
    {
        private readonly TrajectoriesBridge _trj;
        private readonly FarBridge _far;
        private readonly VectorHudSettings _cfg;
        private readonly PopupFrame _popup;
        private readonly ZeroAllocFormatter _fmt = new ZeroAllocFormatter(64);

        private Func<bool> _getTrjGuidActive;
        private Func<bool> _getCanTrjGuid;
        private Action _onToggleTrjGuid;
        private Func<ReentryBankController> _getBankCtrl;
        private Action _onBankConfigChanged;
        private Action _onManualFlip;

        public bool IsOpen => _popup.IsOpen;
        public bool IsPickingOnMap => _pickingOnMap;
        public event Action OnVisibilityChanged;

        // Header (5 tabs: IMP | DSC | GUID | TGT | CFG)
        private readonly VectorRectGraphic[] _tabBgs = new VectorRectGraphic[5];
        private readonly TextMeshProUGUI[] _tabLbls = new TextMeshProUGUI[5];
        private readonly GameObject[] _panes = new GameObject[5];
        private VectorRectGraphic _hdrMapBg, _hdrFltBg;
        private TextMeshProUGUI _hdrMapLbl, _hdrFltLbl;
        private int _activeTab;

        // TAB 0: IMPACT
        private TextMeshProUGUI _impCoordLbl, _impTimeVal, _impPeakGVal, _impVertVal, _impHorizVal;
        private TextMeshProUGUI _tgtHdrInfo, _tgtDistVal, _tgtNsVal, _tgtEwVal;
        private VectorRectGraphic _btnFixedBg, _btnFullBg, _btnCacheBg, _btnRecalcBg;
        private TextMeshProUGUI _btnFixedLbl, _btnFullLbl, _btnCacheLbl, _btnRecalcLbl;
        private TextMeshProUGUI _aeroLineLbl;
        private VectorRectGraphic _farFlapDnBg, _farFlapUpBg, _farSplBg;
        private TextMeshProUGUI _farFlapDnLbl, _farFlapUpLbl, _farSplLbl;

        // TAB 1: DESCENT (Interactive VectorDescentCurveGraphic + 4 compact band controls)
        private VectorRectGraphic _btnRetroAllBg, _btnProAllBg;
        private TextMeshProUGUI _btnRetroAllLbl, _btnProAllLbl;
        private VectorDescentCurveGraphic _descentCurve;
        private readonly TMP_InputField[] _bandInputs = new TMP_InputField[4];
        private readonly VectorRectGraphic[] _bandModeBgs = new VectorRectGraphic[4];
        private readonly TextMeshProUGUI[] _bandModeLbls = new TextMeshProUGUI[4];
        private readonly VectorRectGraphic[] _bandGradeBgs = new VectorRectGraphic[4];
        private readonly TextMeshProUGUI[] _bandGradeLbls = new TextMeshProUGUI[4];

        // TAB 2: GUID (Roll Reversal / Bank-Angle S-Turn Guidance)
        private VectorRectGraphic _modeDirBg, _modeSTurnBg, _guidPhaseBg, _liftPolBg, _flipBg;
        private TextMeshProUGUI _modeDirLbl, _modeSTurnLbl, _guidPhaseLbl, _liftPolLbl, _flipLbl;
        private VectorBankCorridorGraphic _bankGauge;
        private TextMeshProUGUI _gaugeBankLbl, _gaugeCorrLbl, _guidErrLbl;
        private TMP_InputField _inpMaxBank, _inpCorr, _inpRollRate, _inpCutMach, _inpFixBank;

        // TAB 3: TARGET (PICK ON MAP + Auto LaunchSite/Runway Presets + Manual Coords)
        private TextMeshProUGUI _t2BodyLbl, _t2CoordLbl, _t2ErrLbl;
        private VectorRectGraphic _pickMapBg, _siteApplyBg;
        private TextMeshProUGUI _pickMapLbl, _siteApplyLbl;
        private TMP_InputField _inpLat, _inpLon;
        private readonly List<LandingSitePreset> _sitePresets = new List<LandingSitePreset>();
        private int _sitePresetIdx;
        private int _siteBodyIdx = -1;
        private bool _pickingOnMap;

        // TAB 3: CFG
        private TextMeshProUGUI _cfgEngineVal, _cfgAeroVal, _cfgSolveVal, _cfgErrVal;
        private VectorRectGraphic _cfgCacheBg, _cfgAutoBg, _cfgDefRetBg;
        private TextMeshProUGUI _cfgCacheLbl, _cfgAutoLbl, _cfgDefRetLbl;
        private readonly double[] _dtPresets = { 0.5, 1.0, 1.5, 2.5, 4.0 };
        private readonly VectorRectGraphic[] _dtBgs = new VectorRectGraphic[5];
        private readonly TextMeshProUGUI[] _dtLbls = new TextMeshProUGUI[5];
        private readonly VectorRectGraphic[] _patchBgs = new VectorRectGraphic[4];
        private readonly TextMeshProUGUI[] _patchLbls = new TextMeshProUGUI[4];

        // Footer
        private VectorRectGraphic _statusDot, _footGuidBg, _footToggleBg;
        private TextMeshProUGUI _statusLbl, _footGuidLbl, _footToggleLbl;

        private float _nextPoll;

        public ReentryPopup(Transform canvasRoot, TrajectoriesBridge trj, FarBridge far, VectorHudSettings cfg)
        {
            _trj = trj;
            _far = far;
            _cfg = cfg;
            _popup = PopupFrame.Create("ReentryTrajectories", canvasRoot, 388f, 224f, 24f, 26f);
            _popup.OnClosed += () =>
            {
                _pickingOnMap = false;
                OnVisibilityChanged?.Invoke();
            };

            BuildHeader();
            BuildBody();
            BuildFooter();
            SwitchTab(0);
        }

        public void BindTrjGuidance(
            Func<bool> isActive,
            Func<bool> canUse,
            Action onToggle,
            Func<ReentryBankController> getBankCtrl = null,
            Action onBankConfigChanged = null,
            Action onManualFlip = null)
        {
            _getTrjGuidActive = isActive;
            _getCanTrjGuid = canUse;
            _onToggleTrjGuid = onToggle;
            _getBankCtrl = getBankCtrl;
            _onBankConfigChanged = onBankConfigChanged;
            _onManualFlip = onManualFlip;
            RefreshGuidFooterButton();
        }

        public void Toggle()
        {
            if (_popup.IsOpen) _popup.Hide();
            else
            {
                _popup.Show();
                SyncFromBridge(FlightGlobals.ActiveVessel, true);
                OnVisibilityChanged?.Invoke();
            }
        }

        public void Show()
        {
            if (!_popup.IsOpen)
            {
                _popup.Show();
                SyncFromBridge(FlightGlobals.ActiveVessel, true);
                OnVisibilityChanged?.Invoke();
            }
        }

        /// <summary>
        /// Runs every frame in Flight/MapView so PICK ON MAP clicks work instantaneously even between poll ticks.
        /// </summary>
        public void UpdateFrame(Vessel v)
        {
            if (_pickingOnMap)
                HandleMapPickInput(v);

            if (!_popup.IsOpen || v == null) return;
            if (Time.unscaledTime < _nextPoll) return;
            _nextPoll = Time.unscaledTime + 0.14f; // ~7 Hz
            SyncFromBridge(v, false);
        }

        private void HandleMapPickInput(Vessel v)
        {
            if (Input.GetKeyDown(KeyCode.Escape) || Input.GetMouseButtonDown(1) || !MapView.MapIsEnabled)
            {
                _pickingOnMap = false;
                SyncFromBridge(v, true);
                return;
            }

            if (Input.GetMouseButtonDown(0))
            {
                if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())
                    return;

                if (_trj.TryPickTargetFromMapClick(Input.mousePosition, v, out _, out _, out _))
                {
                    _pickingOnMap = false;
                    SyncFromBridge(v, true);
                }
            }
        }

        private void ToggleMapPickMode()
        {
            if (_pickingOnMap)
            {
                _pickingOnMap = false;
                SyncFromBridge(FlightGlobals.ActiveVessel, true);
                return;
            }

            if (!MapView.MapIsEnabled)
                MapView.EnterMapView();
            _pickingOnMap = true;
            SyncFromBridge(FlightGlobals.ActiveVessel, true);
        }

        private void BuildHeader()
        {
            Transform h = _popup.HeaderRect;

            var title = VectorResources.CreateText("Title", h, "REENTRY", 8.4f, VectorResources.Fg, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(title.rectTransform, 7f, 5f, 48f, 14f);

            string[] tabs = { "IMP", "DSC", "GUID", "TGT", "CFG" };
            float[] widths = { 34f, 34f, 38f, 34f, 32f };
            float tx = 58f;
            for (int i = 0; i < 5; i++)
            {
                int idx = i;
                VectorResources.CreateButton("RT_" + i, h, tabs[i], 7.2f, () => SwitchTab(idx), out _tabBgs[i], out _tabLbls[i]);
                VectorResources.SetTopLeft(_tabBgs[i].rectTransform, tx, 4f, widths[i], 16f);
                tx += widths[i] + 2f;
            }

            VectorResources.CreateButton("HdrMap", h, "MAP", 7.2f, () =>
            {
                _trj.DisplayTrajectories = !_trj.DisplayTrajectories;
                SyncFromBridge(FlightGlobals.ActiveVessel, true);
                OnVisibilityChanged?.Invoke();
            }, out _hdrMapBg, out _hdrMapLbl);
            VectorResources.SetTopLeft(_hdrMapBg.rectTransform, 278f, 4f, 39f, 16f);

            VectorResources.CreateButton("HdrFlt", h, "FLT", 7.2f, () =>
            {
                _trj.DisplayInFlight = !_trj.DisplayInFlight;
                SyncFromBridge(FlightGlobals.ActiveVessel, true);
            }, out _hdrFltBg, out _hdrFltLbl);
            VectorResources.SetTopLeft(_hdrFltBg.rectTransform, 320f, 4f, 38f, 16f);
        }

        private void BuildBody()
        {
            VectorResources.Stretch(_popup.BodyRect, 6f, 29f, 6f, 31f);

            for (int i = 0; i < 5; i++)
            {
                _panes[i] = VectorResources.CreateUIObject("Pane_" + i, _popup.BodyRect);
                VectorResources.Stretch(_panes[i].GetComponent<RectTransform>());
            }

            BuildImpactPane(_panes[0].transform);
            BuildDescentPane(_panes[1].transform);
            BuildGuidPane(_panes[2].transform);
            BuildTargetPane(_panes[3].transform);
            BuildCfgPane(_panes[4].transform);
        }

        private void BuildFooter()
        {
            Transform f = _popup.FooterRect;

            _statusDot = VectorResources.CreatePanel("SDot", f, VectorResources.FgDim, Color.clear, 0f);
            VectorResources.SetTopLeft(_statusDot.rectTransform, 8f, 10f, 6f, 6f);

            _statusLbl = VectorResources.CreateText("SLbl", f, "--", 8.0f, VectorResources.Fg2, TextAlignmentOptions.Left, FontStyles.Bold, true);
            VectorResources.SetTopLeft(_statusLbl.rectTransform, 19f, 5f, 194f, 16f);

            VectorResources.CreateButton("FootGuid", f, "GUID", 7.8f, () =>
            {
                _onToggleTrjGuid?.Invoke();
                RefreshGuidFooterButton();
            }, out _footGuidBg, out _footGuidLbl);
            VectorResources.SetTopLeft(_footGuidBg.rectTransform, 218f, 4f, 60f, 18f);
            _footGuidBg.gameObject.SetActive(false);

            VectorResources.CreateButton("FootToggle", f, "TRAJ ON", 8.0f, () =>
            {
                _trj.DisplayTrajectories = !_trj.DisplayTrajectories;
                SyncFromBridge(FlightGlobals.ActiveVessel, true);
                OnVisibilityChanged?.Invoke();
            }, out _footToggleBg, out _footToggleLbl);
            VectorResources.SetTopLeft(_footToggleBg.rectTransform, 282f, 4f, 98f, 18f);
        }

        // ==================== TAB 0: IMPACT ====================
        private void BuildImpactPane(Transform p)
        {
            var impWell = VectorResources.CreatePanel("ImpWell", p, VectorResources.WellBg, VectorResources.Line, 1f);
            VectorResources.SetTopLeft(impWell.rectTransform, 0f, 0f, 376f, 56f);

            var h1 = VectorResources.CreateText("H1", impWell.transform, "PREDICTED IMPACT", 7.2f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(h1.rectTransform, 6f, 3f, 130f, 12f);

            _impCoordLbl = VectorResources.CreateText("ImpCoord", impWell.transform, "--", 7.6f, VectorResources.Fg2, TextAlignmentOptions.Right, FontStyles.Bold);
            VectorResources.SetTopLeft(_impCoordLbl.rectTransform, 146f, 3f, 224f, 12f);

            BuildMetricCell(impWell.transform, "T-IMP",  6f,   18f, 88f, out _impTimeVal);
            BuildMetricCell(impWell.transform, "PEAK G", 98f,  18f, 88f, out _impPeakGVal);
            BuildMetricCell(impWell.transform, "V-VRT",  190f, 18f, 88f, out _impVertVal);
            BuildMetricCell(impWell.transform, "V-HRZ",  282f, 18f, 88f, out _impHorizVal);

            var tgtWell = VectorResources.CreatePanel("TgtWell", p, VectorResources.WellBg, VectorResources.Line, 1f);
            VectorResources.SetTopLeft(tgtWell.rectTransform, 0f, 60f, 376f, 48f);

            var h2 = VectorResources.CreateText("H2", tgtWell.transform, "LANDING TARGET", 7.2f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(h2.rectTransform, 6f, 3f, 118f, 12f);

            _tgtHdrInfo = VectorResources.CreateText("TgtHdr", tgtWell.transform, "NO TARGET", 7.4f, VectorResources.FgMuted, TextAlignmentOptions.Right, FontStyles.Bold, true);
            VectorResources.SetTopLeft(_tgtHdrInfo.rectTransform, 130f, 3f, 240f, 12f);

            BuildMetricCell(tgtWell.transform, "DIST",  6f,   16f, 118f, out _tgtDistVal);
            BuildMetricCell(tgtWell.transform, "N / S", 128f, 16f, 118f, out _tgtNsVal);
            BuildMetricCell(tgtWell.transform, "E / W", 250f, 16f, 120f, out _tgtEwVal);

            var actWell = VectorResources.CreatePanel("ActWell", p, VectorResources.WellBg, VectorResources.Line, 1f);
            VectorResources.SetTopLeft(actWell.rectTransform, 0f, 112f, 376f, 51f);

            VectorResources.CreateButton("BtnFixed", actWell.transform, "BODY-FIXED", 7.3f, () =>
            {
                _trj.BodyFixedMode = !_trj.BodyFixedMode;
                SyncFromBridge(FlightGlobals.ActiveVessel, false);
            }, out _btnFixedBg, out _btnFixedLbl);
            VectorResources.SetTopLeft(_btnFixedBg.rectTransform, 6f, 5f, 88f, 19f);

            VectorResources.CreateButton("BtnFull", actWell.transform, "COMPLETE", 7.3f, () =>
            {
                _trj.DisplayComplete = !_trj.DisplayComplete;
                SyncFromBridge(FlightGlobals.ActiveVessel, false);
            }, out _btnFullBg, out _btnFullLbl);
            VectorResources.SetTopLeft(_btnFullBg.rectTransform, 98f, 5f, 84f, 19f);

            VectorResources.CreateButton("BtnCache", actWell.transform, "CACHE", 7.3f, () =>
            {
                _trj.UseCache = !_trj.UseCache;
                SyncFromBridge(FlightGlobals.ActiveVessel, false);
            }, out _btnCacheBg, out _btnCacheLbl);
            VectorResources.SetTopLeft(_btnCacheBg.rectTransform, 186f, 5f, 88f, 19f);

            VectorResources.CreateButton("BtnRecalc", actWell.transform, "RECALC", 7.3f, () =>
            {
                _trj.ForceRecalculateAero();
            }, out _btnRecalcBg, out _btnRecalcLbl);
            VectorResources.SetButtonStyle(_btnRecalcBg, _btnRecalcLbl, VectorResources.Surface1, VectorResources.Line, VectorResources.Fg2);
            VectorResources.SetTopLeft(_btnRecalcBg.rectTransform, 278f, 5f, 92f, 19f);

            _aeroLineLbl = VectorResources.CreateText("AeroLine", actWell.transform, "--", 7.7f, VectorResources.Fg2, TextAlignmentOptions.Left, FontStyles.Bold, true);
            VectorResources.SetTopLeft(_aeroLineLbl.rectTransform, 6f, 29f, 250f, 17f);

            VectorResources.CreateButton("FlpDn", actWell.transform, "F-", 7.2f, () =>
            {
                _far?.DecreaseFlaps(FlightGlobals.ActiveVessel);
                SyncFromBridge(FlightGlobals.ActiveVessel, false);
            }, out _farFlapDnBg, out _farFlapDnLbl);
            VectorResources.SetTopLeft(_farFlapDnBg.rectTransform, 260f, 28f, 28f, 18f);

            VectorResources.CreateButton("FlpUp", actWell.transform, "F+", 7.2f, () =>
            {
                _far?.IncreaseFlaps(FlightGlobals.ActiveVessel);
                SyncFromBridge(FlightGlobals.ActiveVessel, false);
            }, out _farFlapUpBg, out _farFlapUpLbl);
            VectorResources.SetTopLeft(_farFlapUpBg.rectTransform, 290f, 28f, 28f, 18f);

            VectorResources.CreateButton("SplBtn", actWell.transform, "SPL", 7.2f, () =>
            {
                _far?.ToggleSpoilers(FlightGlobals.ActiveVessel);
                SyncFromBridge(FlightGlobals.ActiveVessel, false);
            }, out _farSplBg, out _farSplLbl);
            VectorResources.SetTopLeft(_farSplBg.rectTransform, 322f, 28f, 48f, 18f);

            bool hasFar = _far != null && _far.IsInstalled;
            _farFlapDnBg.gameObject.SetActive(hasFar);
            _farFlapUpBg.gameObject.SetActive(hasFar);
            _farSplBg.gameObject.SetActive(hasFar);
        }

        // ==================== TAB 1: DESCENT (Vector Curve + 4 Bands) ====================
        private void BuildDescentPane(Transform p)
        {
            VectorResources.CreateButton("AllRetro", p, "RETROGRADE", 7.6f, () =>
            {
                _trj.SetRetrogradeEntry();
                SyncDescentInputs(true);
            }, out _btnRetroAllBg, out _btnRetroAllLbl);
            VectorResources.SetTopLeft(_btnRetroAllBg.rectTransform, 0f, 0f, 114f, 20f);

            VectorResources.CreateButton("AllPro", p, "PROGRADE", 7.6f, () =>
            {
                _trj.SetProgradeEntry();
                SyncDescentInputs(true);
            }, out _btnProAllBg, out _btnProAllLbl);
            VectorResources.SetTopLeft(_btnProAllBg.rectTransform, 118f, 0f, 114f, 20f);

            var leg = VectorResources.CreateText("Leg", p, "DRAG GRAPH · ±5° · REF", 6.8f, VectorResources.FgMuted, TextAlignmentOptions.Right, FontStyles.Bold);
            VectorResources.SetTopLeft(leg.rectTransform, 236f, 3f, 140f, 14f);

            // LEFT (x=0..126, y=25..162): Interactive pure-vector atmospheric Descent Profile curve!
            var curveGo = VectorResources.CreateUIObject("DescentCurve", p);
            VectorResources.SetTopLeft(curveGo.GetComponent<RectTransform>(), 0f, 25f, 126f, 137f);
            _descentCurve = curveGo.AddComponent<VectorDescentCurveGraphic>();
            _descentCurve.raycastTarget = true;
            _descentCurve.OnBandDragged = (idx, deg) =>
            {
                var cur = _trj.GetDescentBand(idx);
                _trj.SetDescentBand(idx, deg, cur.Horizon, cur.Retrograde);
                if (!_bandInputs[idx].isFocused)
                    VectorResources.SetInputTextQuiet(_bandInputs[idx], deg.ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture));
            };

            // Axis micro-labels overlaid cleanly inside curve corners
            var aTop = VectorResources.CreateText("AT", curveGo.transform, "100%", 6.4f, VectorResources.FgMuted, TextAlignmentOptions.Left);
            VectorResources.SetTopLeft(aTop.rectTransform, 3f, 2f, 32f, 10f);
            var aBot = VectorResources.CreateText("AB", curveGo.transform, "-90   0  +90", 6.2f, VectorResources.FgMuted, TextAlignmentOptions.Center);
            VectorResources.SetTopLeft(aBot.rectTransform, 2f, 125f, 122f, 10f);

            // RIGHT (x=132..376, w=244): 4 compact altitude band rows
            string[] bandNames = { "ENTRY", "HIGH", "LOW", "FINAL" };
            string[] bandAlts  = { ">50%", "25-50", "5-25%", "<5%" };

            for (int i = 0; i < 4; i++)
            {
                int idx = i;
                float y = 25f + i * 35f;
                var row = VectorResources.CreatePanel("Band_" + i, p, VectorResources.WellBg, VectorResources.Line, 1f);
                VectorResources.SetTopLeft(row.rectTransform, 132f, y, 244f, 31f);

                var nm = VectorResources.CreateText("BN", row.transform, bandNames[i], 7.6f, VectorResources.Fg, TextAlignmentOptions.Left, FontStyles.Bold);
                VectorResources.SetTopLeft(nm.rectTransform, 5f, 3f, 38f, 13f);

                var alt = VectorResources.CreateText("BA", row.transform, bandAlts[i], 6.4f, VectorResources.FgMuted, TextAlignmentOptions.Left);
                VectorResources.SetTopLeft(alt.rectTransform, 5f, 17f, 38f, 10f);

                VectorResources.CreateButton("Mn_" + i, row.transform, "-", 9.5f, () => NudgeBand(idx, -5.0), out var mnBg, out _);
                VectorResources.SetTopLeft(mnBg.rectTransform, 45f, 5f, 19f, 21f);

                var inp = VectorResources.CreateInputField("Inp_" + i, row.transform, "0.0", "0", 8.0f, TMP_InputField.ContentType.Standard, TextAlignmentOptions.Center);
                VectorResources.SetTopLeft(inp.GetComponent<RectTransform>(), 66f, 5f, 48f, 21f);
                inp.onEndEdit.AddListener(txt =>
                {
                    string clean = (txt ?? string.Empty).Replace("°", "").Replace(',', '.').Trim();
                    if (double.TryParse(clean, NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
                    {
                        v = Math.Max(-90.0, Math.Min(90.0, v));
                        var cur = _trj.GetDescentBand(idx);
                        _trj.SetDescentBand(idx, v, cur.Horizon, cur.Retrograde);
                    }
                    SyncDescentInputs(true);
                });
                _bandInputs[i] = inp;

                VectorResources.CreateButton("Pl_" + i, row.transform, "+", 9.5f, () => NudgeBand(idx, +5.0), out var plBg, out _);
                VectorResources.SetTopLeft(plBg.rectTransform, 116f, 5f, 19f, 21f);

                VectorResources.CreateButton("Mode_" + i, row.transform, "AoA", 7.1f, () =>
                {
                    var cur = _trj.GetDescentBand(idx);
                    _trj.SetDescentBand(idx, cur.DisplayDeg, !cur.Horizon, cur.Retrograde);
                    SyncDescentInputs(true);
                }, out _bandModeBgs[i], out _bandModeLbls[i]);
                VectorResources.SetTopLeft(_bandModeBgs[i].rectTransform, 141f, 5f, 47f, 21f);

                VectorResources.CreateButton("Grd_" + i, row.transform, "RET", 7.1f, () =>
                {
                    var cur = _trj.GetDescentBand(idx);
                    _trj.SetDescentBand(idx, cur.DisplayDeg, cur.Horizon, !cur.Retrograde);
                    SyncDescentInputs(true);
                }, out _bandGradeBgs[i], out _bandGradeLbls[i]);
                VectorResources.SetTopLeft(_bandGradeBgs[i].rectTransform, 191f, 5f, 47f, 21f);
            }
        }

        private void NudgeBand(int idx, double deltaDeg)
        {
            var cur = _trj.GetDescentBand(idx);
            double next = Math.Max(-90.0, Math.Min(90.0, Math.Round((cur.DisplayDeg + deltaDeg) * 2.0) * 0.5));
            _trj.SetDescentBand(idx, next, cur.Horizon, cur.Retrograde);
            SyncDescentInputs(true);
        }

        // ==================== TAB 2: GUID (Roll Reversal / Bank-Angle S-Turn) ====================
        private void BuildGuidPane(Transform p)
        {
            // Row 1 (y=0..20): Mode toggle + Live phase badge + Lift polarity + Manual FLIP
            VectorResources.CreateButton("ModeDir", p, "DIRECT", 7.3f, () => SetReentryMode(ReentryGuidMode.Direct), out _modeDirBg, out _modeDirLbl);
            VectorResources.SetTopLeft(_modeDirBg.rectTransform, 0f, 0f, 56f, 20f);

            VectorResources.CreateButton("ModeSTurn", p, "S-TURN", 7.3f, () => SetReentryMode(ReentryGuidMode.BankSTurn), out _modeSTurnBg, out _modeSTurnLbl);
            VectorResources.SetTopLeft(_modeSTurnBg.rectTransform, 58f, 0f, 58f, 20f);

            _guidPhaseBg = VectorResources.CreatePanel("GPhaseBg", p, VectorResources.WellBg, VectorResources.Line, 1f);
            VectorResources.SetTopLeft(_guidPhaseBg.rectTransform, 120f, 0f, 128f, 20f);
            _guidPhaseLbl = VectorResources.CreateText("GPhaseL", _guidPhaseBg.transform, "DIRECT MODE", 7.3f, VectorResources.FgMuted, TextAlignmentOptions.Center, FontStyles.Bold, true);
            VectorResources.Stretch(_guidPhaseLbl.rectTransform, 3f, 0f, 3f, 0f);

            VectorResources.CreateButton("LiftPol", p, "LIFT NML", 7.0f, () =>
            {
                _cfg.ReentryInvertLift = !_cfg.ReentryInvertLift;
                NotifyBankConfigChanged();
                SyncGuidTab(true);
            }, out _liftPolBg, out _liftPolLbl);
            VectorResources.SetTopLeft(_liftPolBg.rectTransform, 252f, 0f, 66f, 20f);

            VectorResources.CreateButton("FlipBtn", p, "FLIP", 7.5f, () =>
            {
                if (_cfg.ReentryMode == ReentryGuidMode.BankSTurn)
                {
                    _onManualFlip?.Invoke();
                    SyncGuidTab(false);
                }
            }, out _flipBg, out _flipLbl);
            VectorResources.SetTopLeft(_flipBg.rectTransform, 322f, 0f, 54f, 20f);

            // Row 2 (y=24..68): Pure-vector dual-lane Bank Angle & Crossrange Corridor gauge
            var gaugeGo = VectorResources.CreateUIObject("BankCorridorGauge", p);
            VectorResources.SetTopLeft(gaugeGo.GetComponent<RectTransform>(), 0f, 24f, 376f, 44f);
            _bankGauge = gaugeGo.AddComponent<VectorBankCorridorGraphic>();
            _bankGauge.raycastTarget = false;

            var bTag = VectorResources.CreateText("BTag", gaugeGo.transform, "BANK", 6.2f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(bTag.rectTransform, 6f, 1f, 40f, 10f);
            _gaugeBankLbl = VectorResources.CreateText("GBank", gaugeGo.transform, "CMD 0° · ACT 0°", 6.4f, VectorResources.Fg2, TextAlignmentOptions.Right, FontStyles.Bold);
            VectorResources.SetTopLeft(_gaugeBankLbl.rectTransform, 146f, 1f, 224f, 10f);

            var cTag = VectorResources.CreateText("CTag", gaugeGo.transform, "CORR", 6.2f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(cTag.rectTransform, 6f, 23f, 40f, 10f);
            _gaugeCorrLbl = VectorResources.CreateText("GCorr", gaugeGo.transform, "AZM 0.0° / ±8.0°", 6.4f, VectorResources.Fg2, TextAlignmentOptions.Right, FontStyles.Bold);
            VectorResources.SetTopLeft(_gaugeCorrLbl.rectTransform, 146f, 23f, 224f, 10f);

            // Row 3 (y=72..92): 1-click Vehicle Presets (SHUTTLE / STARSHIP / CAPSULE)
            var preL = VectorResources.CreateText("PreL", p, "PRESET", 7.0f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(preL.rectTransform, 0f, 75f, 46f, 14f);

            VectorResources.CreateButton("PreShuttle", p, "SHUTTLE", 7.4f, () => ApplyBankPreset(80f, 8.0f, 8.0f, 2.0f, 45f, false), out var psBg, out var psL);
            VectorResources.SetButtonStyle(psBg, psL, VectorResources.Surface1, VectorResources.Line, VectorResources.Fg2);
            VectorResources.SetTopLeft(psBg.rectTransform, 48f, 72f, 106f, 20f);

            VectorResources.CreateButton("PreStarship", p, "STARSHIP", 7.4f, () => ApplyBankPreset(50f, 6.0f, 6.0f, 1.5f, 35f, false), out var pstBg, out var pstL);
            VectorResources.SetButtonStyle(pstBg, pstL, VectorResources.Surface1, VectorResources.Line, VectorResources.Fg2);
            VectorResources.SetTopLeft(pstBg.rectTransform, 158f, 72f, 106f, 20f);

            VectorResources.CreateButton("PreCapsule", p, "CAPSULE", 7.4f, () => ApplyBankPreset(165f, 5.0f, 12.0f, 2.5f, 60f, false), out var pcBg, out var pcL);
            VectorResources.SetButtonStyle(pcBg, pcL, VectorResources.Surface1, VectorResources.Line, VectorResources.Fg2);
            VectorResources.SetTopLeft(pcBg.rectTransform, 268f, 72f, 108f, 20f);

            // Row 4 (y=97..162): Direct Parameter Well (5 inputs + live DR/CR solver readout)
            var paramWell = VectorResources.CreatePanel("GuidParams", p, VectorResources.WellBg, VectorResources.Line, 1f);
            VectorResources.SetTopLeft(paramWell.rectTransform, 0f, 97f, 376f, 65f);

            _inpMaxBank  = BuildGuidParam(paramWell.transform, "MAX°",  6f,   8f, 34f, 50f, v => { _cfg.ReentryMaxBankDeg = Mathf.Clamp(v, 15f, 175f); _cfg.ReentryFixedBankDeg = Mathf.Min(_cfg.ReentryFixedBankDeg, _cfg.ReentryMaxBankDeg); });
            _inpCorr     = BuildGuidParam(paramWell.transform, "CORR°", 100f, 8f, 38f, 50f, v => { _cfg.ReentryCorridorDeg = Mathf.Clamp(v, 1f, 25f); });
            _inpRollRate = BuildGuidParam(paramWell.transform, "RATE",  198f, 8f, 34f, 50f, v => { _cfg.ReentryRollRateDegSec = Mathf.Clamp(v, 2f, 30f); });
            _inpCutMach  = BuildGuidParam(paramWell.transform, "CUT M", 290f, 8f, 34f, 46f, v => { _cfg.ReentryCutoffMach = Mathf.Clamp(v, 0.3f, 6.0f); });
            _inpFixBank  = BuildGuidParam(paramWell.transform, "FIX°",  6f,  36f, 34f, 50f, v => { _cfg.ReentryFixedBankDeg = Mathf.Clamp(v, 0f, _cfg.ReentryMaxBankDeg); });

            _guidErrLbl = VectorResources.CreateText("GuidErr", paramWell.transform, "DR -- · CR --", 7.6f, VectorResources.Fg2, TextAlignmentOptions.Right, FontStyles.Bold, true);
            VectorResources.SetTopLeft(_guidErrLbl.rectTransform, 98f, 38f, 272f, 17f);
        }

        private TMP_InputField BuildGuidParam(Transform parent, string label, float x, float y, float lblW, float inpW, Action<float> onApply)
        {
            var l = VectorResources.CreateText("GL_" + label, parent, label, 7.2f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(l.rectTransform, x, y + 2f, lblW, 18f);

            var inp = VectorResources.CreateInputField("GI_" + label, parent, "0", "0", 8.0f, TMP_InputField.ContentType.Standard, TextAlignmentOptions.Center);
            VectorResources.SetTopLeft(inp.GetComponent<RectTransform>(), x + lblW, y, inpW, 21f);
            inp.onEndEdit.AddListener(txt =>
            {
                string clean = (txt ?? string.Empty).Replace("°", "").Replace(',', '.').Trim();
                if (float.TryParse(clean, NumberStyles.Float, CultureInfo.InvariantCulture, out float val))
                {
                    onApply(val);
                    NotifyBankConfigChanged();
                }
                SyncGuidTab(true);
            });
            return inp;
        }

        private void SetReentryMode(ReentryGuidMode mode)
        {
            _cfg.ReentryMode = mode;
            NotifyBankConfigChanged();
            SyncGuidTab(true);
        }

        private void ApplyBankPreset(float maxBank, float corrDeg, float rollRate, float cutMach, float fixBank, bool invertLift)
        {
            _cfg.ReentryMode = ReentryGuidMode.BankSTurn;
            _cfg.ReentryMaxBankDeg = maxBank;
            _cfg.ReentryCorridorDeg = corrDeg;
            _cfg.ReentryRollRateDegSec = rollRate;
            _cfg.ReentryCutoffMach = cutMach;
            _cfg.ReentryFixedBankDeg = fixBank;
            _cfg.ReentryInvertLift = invertLift;
            NotifyBankConfigChanged();
            SyncGuidTab(true);
        }

        private void NotifyBankConfigChanged()
        {
            _cfg.SaveAll();
            _onBankConfigChanged?.Invoke();
        }

        // ==================== TAB 3: TARGET (PICK MAP + Auto Sites + Manual) ====================
        private void BuildTargetPane(Transform p)
        {
            var curWell = VectorResources.CreatePanel("T2Cur", p, VectorResources.WellBg, VectorResources.Line, 1f);
            VectorResources.SetTopLeft(curWell.rectTransform, 0f, 0f, 376f, 48f);

            var h1 = VectorResources.CreateText("H1", curWell.transform, "ACTIVE TARGET", 7.2f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(h1.rectTransform, 6f, 4f, 110f, 12f);

            _t2BodyLbl = VectorResources.CreateText("T2B", curWell.transform, "NONE", 7.8f, VectorResources.Accent, TextAlignmentOptions.Right, FontStyles.Bold);
            VectorResources.SetTopLeft(_t2BodyLbl.rectTransform, 120f, 3f, 250f, 13f);

            _t2CoordLbl = VectorResources.CreateText("T2C", curWell.transform, "--", 8.6f, VectorResources.Fg, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(_t2CoordLbl.rectTransform, 6f, 21f, 200f, 15f);

            _t2ErrLbl = VectorResources.CreateText("T2E", curWell.transform, "--", 8.2f, VectorResources.Ok, TextAlignmentOptions.Right, FontStyles.Bold);
            VectorResources.SetTopLeft(_t2ErrLbl.rectTransform, 206f, 21f, 164f, 15f);

            // Row 1 (y=53..75): PICK ON MAP | IMPACT | VESSEL | WAYPOINT
            VectorResources.CreateButton("PickMap", p, "PICK MAP", 7.6f, ToggleMapPickMode, out _pickMapBg, out _pickMapLbl);
            VectorResources.SetTopLeft(_pickMapBg.rectTransform, 0f, 53f, 92f, 22f);

            VectorResources.CreateButton("TImp", p, "IMPACT", 7.6f, () => { _pickingOnMap = false; _trj.SetTargetImpact(); SyncFromBridge(FlightGlobals.ActiveVessel, true); }, out var b1, out var l1);
            VectorResources.SetButtonStyle(b1, l1, VectorResources.Surface1, VectorResources.Line, VectorResources.Fg2);
            VectorResources.SetTopLeft(b1.rectTransform, 96f, 53f, 90f, 22f);

            VectorResources.CreateButton("TVes", p, "VESSEL", 7.6f, () => { _pickingOnMap = false; _trj.SetTargetVessel(); SyncFromBridge(FlightGlobals.ActiveVessel, true); }, out var b2, out _);
            VectorResources.SetTopLeft(b2.rectTransform, 190f, 53f, 90f, 22f);

            VectorResources.CreateButton("TWp", p, "WAYPT", 7.6f, () => { _pickingOnMap = false; _trj.SetTargetWaypoint(); SyncFromBridge(FlightGlobals.ActiveVessel, true); }, out var b3, out _);
            VectorResources.SetTopLeft(b3.rectTransform, 284f, 53f, 92f, 22f);

            // Row 2 (y=79..101): Auto-discovered LaunchSite / Runway preset cycler + CLEAR TARGET
            VectorResources.CreateButton("SitePrev", p, "<", 9.0f, () => CycleSitePreset(-1), out var spBg, out _);
            VectorResources.SetTopLeft(spBg.rectTransform, 0f, 79f, 22f, 22f);

            VectorResources.CreateButton("SiteApply", p, "SITE: KSC PAD", 7.5f, ApplySelectedSitePreset, out _siteApplyBg, out _siteApplyLbl);
            VectorResources.SetButtonStyle(_siteApplyBg, _siteApplyLbl, VectorResources.OkFill, VectorResources.Ok, VectorResources.Ok);
            VectorResources.SetTopLeft(_siteApplyBg.rectTransform, 25f, 79f, 188f, 22f);

            VectorResources.CreateButton("SiteNext", p, ">", 9.0f, () => CycleSitePreset(+1), out var snBg, out _);
            VectorResources.SetTopLeft(snBg.rectTransform, 216f, 79f, 22f, 22f);

            VectorResources.CreateButton("TClr", p, "CLEAR TARGET", 7.6f, () => { _pickingOnMap = false; _trj.ClearTarget(); SyncFromBridge(FlightGlobals.ActiveVessel, true); }, out var bClr, out var lClr);
            VectorResources.SetButtonStyle(bClr, lClr, VectorResources.DangerFill, new Color(0.937f, 0.267f, 0.267f, 0.45f), VectorResources.Danger);
            VectorResources.SetTopLeft(bClr.rectTransform, 244f, 79f, 132f, 22f);

            // Manual coordinates well (y=107..162)
            var manWell = VectorResources.CreatePanel("ManWell", p, VectorResources.WellBg, VectorResources.Line, 1f);
            VectorResources.SetTopLeft(manWell.rectTransform, 0f, 107f, 376f, 55f);

            var mh = VectorResources.CreateText("MH", manWell.transform, "MANUAL COORDINATES", 7.2f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(mh.rectTransform, 6f, 5f, 160f, 12f);

            var latL = VectorResources.CreateText("LatL", manWell.transform, "LAT", 7.6f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(latL.rectTransform, 6f, 25f, 26f, 20f);
            _inpLat = VectorResources.CreateInputField("InpLat", manWell.transform, "", "-0.097", 8.5f, TMP_InputField.ContentType.Standard, TextAlignmentOptions.Center);
            VectorResources.SetTopLeft(_inpLat.GetComponent<RectTransform>(), 34f, 24f, 96f, 21f);

            var lonL = VectorResources.CreateText("LonL", manWell.transform, "LON", 7.6f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(lonL.rectTransform, 138f, 25f, 28f, 20f);
            _inpLon = VectorResources.CreateInputField("InpLon", manWell.transform, "", "-74.558", 8.5f, TMP_InputField.ContentType.Standard, TextAlignmentOptions.Center);
            VectorResources.SetTopLeft(_inpLon.GetComponent<RectTransform>(), 168f, 24f, 96f, 21f);

            VectorResources.CreateButton("SetMan", manWell.transform, "SET TARGET", 8.0f, ApplyManualTarget, out var smBg, out var smLbl);
            VectorResources.SetButtonStyle(smBg, smLbl, VectorResources.AccentFill, VectorResources.Accent, VectorResources.Accent);
            VectorResources.SetTopLeft(smBg.rectTransform, 272f, 24f, 98f, 21f);
        }

        private void RefreshSitePresets(Vessel v)
        {
            CelestialBody body = v != null ? v.mainBody : FlightGlobals.currentMainBody;
            int idx = body != null ? body.flightGlobalsIndex : -1;
            if (idx != _siteBodyIdx)
            {
                _siteBodyIdx = idx;
                TrajectoriesBridge.CollectBodyLandingPresets(body, _sitePresets);
                _sitePresetIdx = 0;
            }
            if (_sitePresets.Count > 0)
            {
                _sitePresetIdx = ((_sitePresetIdx % _sitePresets.Count) + _sitePresets.Count) % _sitePresets.Count;
                _siteApplyLbl.text = "SET: " + _sitePresets[_sitePresetIdx].Name;
                VectorResources.SetButtonStyle(_siteApplyBg, _siteApplyLbl, VectorResources.OkFill, VectorResources.Ok, VectorResources.Ok);
            }
            else
            {
                _siteApplyLbl.text = "NO SITES";
                VectorResources.SetButtonStyle(_siteApplyBg, _siteApplyLbl, VectorResources.Surface1, VectorResources.Line, VectorResources.FgDim);
            }
        }

        private void CycleSitePreset(int delta)
        {
            RefreshSitePresets(FlightGlobals.ActiveVessel);
            if (_sitePresets.Count == 0) return;
            _sitePresetIdx = ((_sitePresetIdx + delta) % _sitePresets.Count + _sitePresets.Count) % _sitePresets.Count;
            _siteApplyLbl.text = "SET: " + _sitePresets[_sitePresetIdx].Name;
        }

        private void ApplySelectedSitePreset()
        {
            RefreshSitePresets(FlightGlobals.ActiveVessel);
            if (_sitePresets.Count == 0)
            {
                _trj.SetTargetKSC();
            }
            else
            {
                var site = _sitePresets[_sitePresetIdx];
                _trj.SetTargetLatLon(site.Lat, site.Lon);
            }
            _pickingOnMap = false;
            SyncFromBridge(FlightGlobals.ActiveVessel, true);
        }

        // ==================== TAB 3: CFG ====================
        private void BuildCfgPane(Transform p)
        {
            var diagWell = VectorResources.CreatePanel("DiagWell", p, VectorResources.WellBg, VectorResources.Line, 1f);
            VectorResources.SetTopLeft(diagWell.rectTransform, 0f, 0f, 376f, 52f);

            var h1 = VectorResources.CreateText("H1", diagWell.transform, "SOLVER ENGINE", 7.2f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(h1.rectTransform, 6f, 3f, 120f, 12f);

            BuildMetricCell(diagWell.transform, "ENGINE", 6f,   16f, 88f, out _cfgEngineVal);
            BuildMetricCell(diagWell.transform, "AERO",   98f,  16f, 94f, out _cfgAeroVal);
            BuildMetricCell(diagWell.transform, "SOLVE",  196f, 16f, 88f, out _cfgSolveVal);
            BuildMetricCell(diagWell.transform, "ERR",    288f, 16f, 82f, out _cfgErrVal);

            var setWell = VectorResources.CreatePanel("SetWell", p, VectorResources.WellBg, VectorResources.Line, 1f);
            VectorResources.SetTopLeft(setWell.rectTransform, 0f, 56f, 376f, 107f);

            VectorResources.CreateButton("CfgCache", setWell.transform, "AERO CACHE", 7.6f, () =>
            {
                _trj.UseCache = !_trj.UseCache;
                SyncFromBridge(FlightGlobals.ActiveVessel, false);
            }, out _cfgCacheBg, out _cfgCacheLbl);
            VectorResources.SetTopLeft(_cfgCacheBg.rectTransform, 6f, 7f, 118f, 21f);

            VectorResources.CreateButton("CfgAuto", setWell.transform, "AUTO UPDATE", 7.6f, () =>
            {
                _trj.AutoUpdateAero = !_trj.AutoUpdateAero;
                SyncFromBridge(FlightGlobals.ActiveVessel, false);
            }, out _cfgAutoBg, out _cfgAutoLbl);
            VectorResources.SetTopLeft(_cfgAutoBg.rectTransform, 129f, 7f, 118f, 21f);

            VectorResources.CreateButton("CfgDefR", setWell.transform, "DEF RETRO", 7.6f, () =>
            {
                _trj.DefaultRetrograde = !_trj.DefaultRetrograde;
                SyncFromBridge(FlightGlobals.ActiveVessel, false);
            }, out _cfgDefRetBg, out _cfgDefRetLbl);
            VectorResources.SetTopLeft(_cfgDefRetBg.rectTransform, 252f, 7f, 118f, 21f);

            var dtLbl = VectorResources.CreateText("DtL", setWell.transform, "STEP DT", 7.6f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(dtLbl.rectTransform, 6f, 40f, 64f, 18f);

            for (int i = 0; i < _dtPresets.Length; i++)
            {
                double dt = _dtPresets[i];
                VectorResources.CreateButton("Dt_" + i, setWell.transform, dt.ToString("0.0", CultureInfo.InvariantCulture) + "s", 7.6f, () =>
                {
                    _trj.IntegrationStepSize = dt;
                    SyncFromBridge(FlightGlobals.ActiveVessel, false);
                }, out _dtBgs[i], out _dtLbls[i]);
                VectorResources.SetTopLeft(_dtBgs[i].rectTransform, 76f + i * 60f, 38f, 56f, 20f);
            }

            var mpLbl = VectorResources.CreateText("MpL", setWell.transform, "PATCHES", 7.6f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(mpLbl.rectTransform, 6f, 74f, 64f, 18f);

            for (int i = 0; i < 4; i++)
            {
                int pc = i + 1;
                VectorResources.CreateButton("Pc_" + pc, setWell.transform, pc.ToString(), 7.8f, () =>
                {
                    _trj.MaxPatchCount = pc;
                    SyncFromBridge(FlightGlobals.ActiveVessel, false);
                }, out _patchBgs[i], out _patchLbls[i]);
                VectorResources.SetTopLeft(_patchBgs[i].rectTransform, 76f + i * 36f, 72f, 32f, 20f);
            }

            VectorResources.CreateButton("CfgRecalc", setWell.transform, "UPDATE AERO MODEL", 7.6f, () =>
            {
                _trj.ForceRecalculateAero();
            }, out var rcBg, out var rcLbl);
            VectorResources.SetButtonStyle(rcBg, rcLbl, VectorResources.AmberFill, VectorResources.Amber, VectorResources.Amber);
            VectorResources.SetTopLeft(rcBg.rectTransform, 228f, 72f, 142f, 20f);
        }

        private static void BuildMetricCell(Transform parent, string label, float x, float y, float w, out TextMeshProUGUI val)
        {
            var k = VectorResources.CreateText("K_" + label, parent, label, 7.0f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(k.rectTransform, x, y, w, 11f);
            val = VectorResources.CreateText("V_" + label, parent, "--", 9.4f, VectorResources.Fg, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(val.rectTransform, x, y + 12f, w, 16f);
        }

        private void SwitchTab(int tab)
        {
            _activeTab = tab;
            if (tab != 3) _pickingOnMap = false;
            for (int i = 0; i < 5; i++)
            {
                bool on = i == tab;
                _panes[i].SetActive(on);
                VectorResources.SetButtonStyle(_tabBgs[i], _tabLbls[i],
                    on ? VectorResources.AccentFill : VectorResources.WellBg,
                    on ? VectorResources.Accent : VectorResources.Line,
                    on ? VectorResources.Accent : VectorResources.FgMuted);
            }
            SyncFromBridge(FlightGlobals.ActiveVessel, true);
        }

        private void ApplyManualTarget()
        {
            string sLat = (_inpLat.text ?? string.Empty).Replace(',', '.').Trim();
            string sLon = (_inpLon.text ?? string.Empty).Replace(',', '.').Trim();
            if (double.TryParse(sLat, NumberStyles.Float, CultureInfo.InvariantCulture, out double lat) &&
                double.TryParse(sLon, NumberStyles.Float, CultureInfo.InvariantCulture, out double lon))
            {
                _trj.SetTargetLatLon(Math.Max(-90.0, Math.Min(90.0, lat)), Math.Max(-180.0, Math.Min(180.0, lon)));
                _pickingOnMap = false;
                SyncFromBridge(FlightGlobals.ActiveVessel, true);
            }
        }

        public void RefreshGuidFooterButton()
        {
            if (_footGuidBg == null) return;
            bool can = _getCanTrjGuid != null && _getCanTrjGuid();
            _footGuidBg.gameObject.SetActive(can);
            if (!can) return;
            bool on = _getTrjGuidActive != null && _getTrjGuidActive();
            _footGuidLbl.text = on ? "GUID ON" : "GUID";
            VectorResources.SetButtonStyle(_footGuidBg, _footGuidLbl,
                on ? VectorResources.OkFill : VectorResources.Surface1,
                on ? VectorResources.Ok : VectorResources.Line,
                on ? VectorResources.Ok : VectorResources.Fg2);
        }

        private void SyncFromBridge(Vessel v, bool forceInputs)
        {
            if (_trj == null || !_trj.IsInstalled) return;
            _trj.Poll(v, true);
            _far?.Poll(v, true);

            bool mapOn = _trj.DisplayTrajectories;
            bool fltOn = _trj.DisplayInFlight;

            VectorResources.SetButtonStyle(_hdrMapBg, _hdrMapLbl,
                mapOn ? VectorResources.OkFill : VectorResources.WellBg,
                mapOn ? VectorResources.Ok : VectorResources.Line,
                mapOn ? VectorResources.Ok : VectorResources.FgMuted);
            VectorResources.SetButtonStyle(_hdrFltBg, _hdrFltLbl,
                fltOn ? VectorResources.AccentFill : VectorResources.WellBg,
                fltOn ? VectorResources.Accent : VectorResources.Line,
                fltOn ? VectorResources.Accent : VectorResources.FgMuted);

            RefreshGuidFooterButton();

            Color dotCol;
            if (_pickingOnMap)
            {
                dotCol = VectorResources.Accent;
                _statusLbl.text = "CLICK PLANET · ESC CANCEL";
                _statusLbl.color = VectorResources.Accent;
            }
            else if (_trj.HasImpact && _trj.HasTarget)
            {
                dotCol = VectorResources.Ok;
                _fmt.Clear();
                _fmt.Append(_trj.AeroModelName);
                _fmt.Append(" · ");
                AppendCompactDist(_trj.TargetDistMeters);
                _fmt.Commit(_statusLbl);
                _statusLbl.color = _trj.TargetDistMeters < 1000.0 ? VectorResources.Ok : VectorResources.Amber;
            }
            else if (_trj.HasImpact)
            {
                dotCol = VectorResources.Amber;
                _fmt.Clear();
                _fmt.Append(_trj.AeroModelName);
                _fmt.Append(" · T-");
                _fmt.AppendDurationCompact(_trj.TimeTillImpact);
                _fmt.Commit(_statusLbl);
                _statusLbl.color = VectorResources.Fg;
            }
            else
            {
                dotCol = VectorResources.FgDim;
                _statusLbl.text = mapOn ? (_trj.AeroModelName + " · NO IMPACT") : (_trj.AeroModelName + " · IDLE");
                _statusLbl.color = VectorResources.FgMuted;
            }
            if (_statusDot.FillColor != dotCol)
            {
                _statusDot.FillColor = dotCol;
                _statusDot.SetVerticesDirty();
            }

            _footToggleLbl.text = mapOn ? "HIDE TRAJ" : "SHOW TRAJ";
            VectorResources.SetButtonStyle(_footToggleBg, _footToggleLbl,
                mapOn ? VectorResources.OkFill : VectorResources.AccentFill,
                mapOn ? VectorResources.Ok : VectorResources.Accent,
                mapOn ? VectorResources.Ok : VectorResources.Accent);

            if (_activeTab == 0) SyncImpactTab();
            else if (_activeTab == 1) SyncDescentInputs(forceInputs, v);
            else if (_activeTab == 2) SyncGuidTab(forceInputs);
            else if (_activeTab == 3) SyncTargetTab(forceInputs, v);
            else SyncCfgTab();
        }

        private void SyncGuidTab(bool forceInputs)
        {
            bool sturn = _cfg.ReentryMode == ReentryGuidMode.BankSTurn;

            VectorResources.SetButtonStyle(_modeDirBg, _modeDirLbl,
                !sturn ? VectorResources.AccentFill : VectorResources.Surface1,
                !sturn ? VectorResources.Accent : VectorResources.Line,
                !sturn ? VectorResources.Accent : VectorResources.FgMuted);
            VectorResources.SetButtonStyle(_modeSTurnBg, _modeSTurnLbl,
                sturn ? VectorResources.OkFill : VectorResources.Surface1,
                sturn ? VectorResources.Ok : VectorResources.Line,
                sturn ? VectorResources.Ok : VectorResources.FgMuted);

            _liftPolLbl.text = _cfg.ReentryInvertLift ? "LIFT INV" : "LIFT NML";
            VectorResources.SetButtonStyle(_liftPolBg, _liftPolLbl,
                _cfg.ReentryInvertLift ? VectorResources.AmberFill : VectorResources.Surface1,
                _cfg.ReentryInvertLift ? VectorResources.Amber : VectorResources.Line,
                _cfg.ReentryInvertLift ? VectorResources.Amber : VectorResources.Fg2);

            VectorResources.SetButtonStyle(_flipBg, _flipLbl,
                sturn ? VectorResources.AmberFill : VectorResources.WellBg,
                sturn ? VectorResources.Amber : VectorResources.LineSoft,
                sturn ? VectorResources.Amber : VectorResources.FgDim);

            ReentryBankController bc = _getBankCtrl != null ? _getBankCtrl() : null;
            if (sturn && bc != null)
            {
                Color pCol;
                Color pFill;
                _fmt.Clear();
                switch (bc.Phase)
                {
                    case ReentryBankPhase.WaitQ:
                        _fmt.Append("WAIT Q · T"); _fmt.AppendFixed(bc.TargetBankMagDeg, 0); _fmt.Append('°');
                        pCol = VectorResources.Accent; pFill = VectorResources.AccentFill;
                        break;
                    case ReentryBankPhase.Reversing:
                        _fmt.Append(bc.BankSign >= 0 ? "REV > R " : "REV > L ");
                        _fmt.AppendFixed(bc.TargetBankMagDeg, 0); _fmt.Append('°');
                        pCol = VectorResources.Amber; pFill = VectorResources.AmberFill;
                        break;
                    case ReentryBankPhase.Terminal:
                        _fmt.Append("TERM · LEVEL");
                        pCol = VectorResources.Accent; pFill = VectorResources.AccentFill;
                        break;
                    case ReentryBankPhase.HoldRight:
                    case ReentryBankPhase.HoldLeft:
                        _fmt.Append(bc.BankSign >= 0 ? "R " : "L ");
                        _fmt.AppendFixed(Math.Abs(bc.CommandedBankDeg), 0); _fmt.Append('°');
                        _fmt.Append(bc.UsingFnpegSolver ? " · FNPEG" : " · PROP");
                        pCol = VectorResources.Ok; pFill = VectorResources.OkFill;
                        break;
                    default:
                        _fmt.Append("S-TURN RDY");
                        pCol = VectorResources.Fg2; pFill = VectorResources.WellBg;
                        break;
                }
                _fmt.Commit(_guidPhaseLbl);
                VectorResources.SetButtonStyle(_guidPhaseBg, _guidPhaseLbl, pFill, pCol, pCol);

                float tgtSigned = bc.BankSign * bc.TargetBankMagDeg;
                _bankGauge.SetState(true, bc.Phase, _cfg.ReentryMaxBankDeg, bc.CommandedBankDeg,
                    bc.CurrentVesselBankDeg, tgtSigned, bc.AzimuthErrDeg, bc.ActiveCorridorDeg);

                _fmt.Clear();
                _fmt.Append("CMD "); _fmt.AppendFixed(bc.CommandedBankDeg, 0, false, true);
                _fmt.Append("° · ACT "); _fmt.AppendFixed(bc.CurrentVesselBankDeg, 0, false, true); _fmt.Append('°');
                _fmt.Commit(_gaugeBankLbl);

                _fmt.Clear();
                _fmt.Append("AZM "); _fmt.AppendFixed(bc.AzimuthErrDeg, 1, false, true);
                _fmt.Append("° / ±"); _fmt.AppendFixed(bc.ActiveCorridorDeg, 1); _fmt.Append('°');
                _fmt.Commit(_gaugeCorrLbl);
            }
            else
            {
                _guidPhaseLbl.text = sturn ? "S-TURN IDLE" : "DIRECT MODE";
                VectorResources.SetButtonStyle(_guidPhaseBg, _guidPhaseLbl, VectorResources.WellBg, VectorResources.Line, VectorResources.FgMuted);
                _bankGauge.SetState(false, ReentryBankPhase.Idle, _cfg.ReentryMaxBankDeg, 0f, 0f, 0f, 0f, _cfg.ReentryCorridorDeg);
                _gaugeBankLbl.text = "WINGS LEVEL";
                _gaugeCorrLbl.text = "PITCH / YAW";
            }

            if (forceInputs)
            {
                if (!_inpMaxBank.isFocused)  VectorResources.SetInputTextQuiet(_inpMaxBank,  _cfg.ReentryMaxBankDeg.ToString("0", CultureInfo.InvariantCulture));
                if (!_inpCorr.isFocused)     VectorResources.SetInputTextQuiet(_inpCorr,     _cfg.ReentryCorridorDeg.ToString("0.0", CultureInfo.InvariantCulture));
                if (!_inpRollRate.isFocused) VectorResources.SetInputTextQuiet(_inpRollRate, _cfg.ReentryRollRateDegSec.ToString("0.0", CultureInfo.InvariantCulture));
                if (!_inpCutMach.isFocused)  VectorResources.SetInputTextQuiet(_inpCutMach,  _cfg.ReentryCutoffMach.ToString("0.0", CultureInfo.InvariantCulture));
                if (!_inpFixBank.isFocused)  VectorResources.SetInputTextQuiet(_inpFixBank,  _cfg.ReentryFixedBankDeg.ToString("0", CultureInfo.InvariantCulture));
            }

            if (_trj.HasTarget && _trj.HasImpact)
            {
                _fmt.Clear();
                _fmt.Append("DR ");
                _fmt.Append(_trj.DownrangeErrMeters >= 0.0 ? '+' : '-');
                AppendCompactDist(Math.Abs(_trj.DownrangeErrMeters));
                _fmt.Append(" · CR ");
                _fmt.Append(_trj.CrossrangeErrMeters >= 0.0 ? 'L' : 'R');
                AppendCompactDist(Math.Abs(_trj.CrossrangeErrMeters));
                if (sturn && _trj.HasBankSolver && _trj.HasSolvedBank)
                {
                    _fmt.Append(" · B"); _fmt.AppendFixed(_trj.SolvedBankDeg, 0); _fmt.Append('°');
                }
                _fmt.Commit(_guidErrLbl);
                _guidErrLbl.color = _trj.TargetDistMeters < 1000.0 ? VectorResources.Ok : VectorResources.Fg2;
            }
            else
            {
                _guidErrLbl.text = sturn ? "NO TARGET · FIXED-BANK S-TURN" : "NO TARGET · PROFILE ONLY";
                _guidErrLbl.color = VectorResources.FgMuted;
            }
        }

        private void SyncImpactTab()
        {
            if (_trj.HasImpact)
            {
                _fmt.FormatDurationCompact(_trj.TimeTillImpact);
                _fmt.Commit(_impTimeVal);
                _impTimeVal.color = _trj.TimeTillImpact < 60.0 ? VectorResources.Amber : VectorResources.Fg;

                _fmt.Clear(); _fmt.AppendFixed(_trj.MaxGForce, 2); _fmt.Append(" G"); _fmt.Commit(_impPeakGVal);
                _impPeakGVal.color = _trj.MaxGForce > 6f ? VectorResources.Danger : (_trj.MaxGForce > 3.5f ? VectorResources.Amber : VectorResources.Ok);

                _fmt.Clear(); _fmt.AppendFixed(_trj.ImpactVertSpd, 1); _fmt.Append(" m/s"); _fmt.Commit(_impVertVal);
                _fmt.Clear(); _fmt.AppendFixed(_trj.ImpactHorizSpd, 1); _fmt.Append(" m/s"); _fmt.Commit(_impHorizVal);

                _fmt.Clear();
                _fmt.AppendFixed(_trj.ImpactLat, 3, false, true); _fmt.Append("°, ");
                _fmt.AppendFixed(_trj.ImpactLon, 3, false, true); _fmt.Append('°');
                _fmt.Commit(_impCoordLbl);
            }
            else
            {
                _impTimeVal.text = "--"; _impTimeVal.color = VectorResources.FgMuted;
                _impPeakGVal.text = "--"; _impPeakGVal.color = VectorResources.FgMuted;
                _impVertVal.text = "--";
                _impHorizVal.text = "--";
                _impCoordLbl.text = "NO IMPACT";
            }

            if (_trj.HasTarget)
            {
                _fmt.Clear();
                _fmt.Append(_trj.TargetBodyName);
                _fmt.Append(' ');
                _fmt.AppendFixed(_trj.TargetLat, 2, false, true); _fmt.Append("°, ");
                _fmt.AppendFixed(_trj.TargetLon, 2, false, true); _fmt.Append('°');
                _fmt.Commit(_tgtHdrInfo);
                _tgtHdrInfo.color = VectorResources.Ok;

                if (_trj.HasImpact)
                {
                    _fmt.FormatDistance(_trj.TargetDistMeters, false);
                    _fmt.Commit(_tgtDistVal);
                    _tgtDistVal.color = _trj.TargetDistMeters < 1000.0 ? VectorResources.Ok
                        : (_trj.TargetDistMeters < 10000.0 ? VectorResources.Amber : VectorResources.Fg);

                    _fmt.Clear(); _fmt.Append(_trj.TargetNorthMeters >= 0.0 ? "N " : "S ");
                    AppendCompactDist(Math.Abs(_trj.TargetNorthMeters));
                    _fmt.Commit(_tgtNsVal);

                    _fmt.Clear(); _fmt.Append(_trj.TargetEastMeters >= 0.0 ? "E " : "W ");
                    AppendCompactDist(Math.Abs(_trj.TargetEastMeters));
                    _fmt.Commit(_tgtEwVal);
                }
                else
                {
                    _tgtDistVal.text = "--"; _tgtDistVal.color = VectorResources.FgMuted;
                    _tgtNsVal.text = "--"; _tgtEwVal.text = "--";
                }
            }
            else
            {
                _tgtHdrInfo.text = "NO TARGET"; _tgtHdrInfo.color = VectorResources.FgMuted;
                _tgtDistVal.text = "--"; _tgtDistVal.color = VectorResources.FgMuted;
                _tgtNsVal.text = "--"; _tgtEwVal.text = "--";
            }

            bool fixedOn = _trj.BodyFixedMode;
            bool fullOn = _trj.DisplayComplete;
            bool cacheOn = _trj.UseCache;

            VectorResources.SetButtonStyle(_btnFixedBg, _btnFixedLbl,
                fixedOn ? VectorResources.AccentFill : VectorResources.Surface1,
                fixedOn ? VectorResources.Accent : VectorResources.Line,
                fixedOn ? VectorResources.Accent : VectorResources.FgMuted);
            VectorResources.SetButtonStyle(_btnFullBg, _btnFullLbl,
                fullOn ? VectorResources.AccentFill : VectorResources.Surface1,
                fullOn ? VectorResources.Accent : VectorResources.Line,
                fullOn ? VectorResources.Accent : VectorResources.FgMuted);
            _btnCacheLbl.text = cacheOn ? "CACHE" : "EXACT";
            VectorResources.SetButtonStyle(_btnCacheBg, _btnCacheLbl,
                !cacheOn ? VectorResources.AmberFill : VectorResources.Surface1,
                !cacheOn ? VectorResources.Amber : VectorResources.Line,
                !cacheOn ? VectorResources.Amber : VectorResources.Fg2);

            if (_far != null && _far.IsInstalled && _far.HasValidData)
            {
                _fmt.Clear();
                if (_far.Status >= FarFlightStatus.MinorStall)
                {
                    _fmt.Append("STALL "); _fmt.AppendFixed(_far.StallFrac * 100.0, 0); _fmt.Append("% · ");
                    _aeroLineLbl.color = _far.Status == FarFlightStatus.MajorStall ? VectorResources.Danger : VectorResources.Amber;
                }
                else
                {
                    _fmt.Append(_far.HasValidVoxel ? "FAR · " : "VOXEL.. · ");
                    _aeroLineLbl.color = _far.HasValidVoxel ? VectorResources.Fg2 : VectorResources.Amber;
                }
                _fmt.Append("AoA "); _fmt.AppendFixed(_far.AoA, 1, false, true); _fmt.Append("° · L/D ");
                _fmt.AppendFixed(_far.LiftToDrag, 2);
                if (_far.FlapSetting >= 0) { _fmt.Append(" · F"); _fmt.AppendInt(_far.FlapSetting); }
                _fmt.Commit(_aeroLineLbl);

                bool hasFlaps = _far.FlapSetting >= 0;
                _farFlapDnBg.gameObject.SetActive(hasFlaps);
                _farFlapUpBg.gameObject.SetActive(hasFlaps);
                _farSplBg.gameObject.SetActive(true);
                VectorResources.SetButtonStyle(_farSplBg, _farSplLbl,
                    _far.SpoilersActive ? VectorResources.AmberFill : VectorResources.Surface1,
                    _far.SpoilersActive ? VectorResources.Amber : VectorResources.Line,
                    _far.SpoilersActive ? VectorResources.Amber : VectorResources.FgMuted);
            }
            else
            {
                _fmt.Clear();
                _fmt.Append(_trj.AeroModelName);
                _fmt.Append(" · ");
                _fmt.AppendFixed(_trj.SolveMs, 2);
                _fmt.Append(" ms");
                _fmt.Commit(_aeroLineLbl);
                _aeroLineLbl.color = VectorResources.FgMuted;
            }
        }

        private void SyncDescentInputs(bool forceInputs, Vessel v = null)
        {
            if (v == null) v = FlightGlobals.ActiveVessel;
            bool isRet = _trj.IsRetrogradeEntry;
            bool isPro = _trj.IsProgradeEntry;

            VectorResources.SetButtonStyle(_btnRetroAllBg, _btnRetroAllLbl,
                isRet ? VectorResources.AmberFill : VectorResources.Surface1,
                isRet ? VectorResources.Amber : VectorResources.Line,
                isRet ? VectorResources.Amber : VectorResources.Fg2);
            VectorResources.SetButtonStyle(_btnProAllBg, _btnProAllLbl,
                isPro ? VectorResources.OkFill : VectorResources.Surface1,
                isPro ? VectorResources.Ok : VectorResources.Line,
                isPro ? VectorResources.Ok : VectorResources.Fg2);

            for (int i = 0; i < 4; i++)
            {
                var b = _trj.GetDescentBand(i);
                _descentCurve.SetBand(i, (float)b.DisplayDeg, b.Retrograde);

                if (forceInputs || !_bandInputs[i].isFocused)
                    VectorResources.SetInputTextQuiet(_bandInputs[i], b.DisplayDeg.ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture));

                _bandModeLbls[i].text = b.Horizon ? "HRZ" : "AoA";
                VectorResources.SetButtonStyle(_bandModeBgs[i], _bandModeLbls[i],
                    b.Horizon ? VectorResources.AccentFill : VectorResources.Surface1,
                    b.Horizon ? VectorResources.Accent : VectorResources.Line,
                    b.Horizon ? VectorResources.Accent : VectorResources.Fg2);

                _bandGradeLbls[i].text = b.Retrograde ? "RET" : "PRO";
                VectorResources.SetButtonStyle(_bandGradeBgs[i], _bandGradeLbls[i],
                    b.Retrograde ? VectorResources.AmberFill : VectorResources.OkFill,
                    b.Retrograde ? VectorResources.Amber : VectorResources.Ok,
                    b.Retrograde ? VectorResources.Amber : VectorResources.Ok);
            }

            // Live vessel atmospheric altitude marker on curve
            float liveFrac = -1f;
            if (v != null && v.mainBody != null && v.mainBody.atmosphere && v.mainBody.atmosphereDepth > 1.0 &&
                v.altitude >= 0.0 && v.altitude <= v.mainBody.atmosphereDepth)
            {
                liveFrac = (float)(v.altitude / v.mainBody.atmosphereDepth);
            }
            _descentCurve.SetLiveAltFrac(liveFrac);
        }

        private void SyncTargetTab(bool forceInputs, Vessel v)
        {
            RefreshSitePresets(v);

            _pickMapLbl.text = _pickingOnMap ? "CLICK BODY" : "PICK MAP";
            VectorResources.SetButtonStyle(_pickMapBg, _pickMapLbl,
                _pickingOnMap ? VectorResources.Accent : VectorResources.AccentFill,
                VectorResources.Accent,
                _pickingOnMap ? VectorResources.WellBg : VectorResources.Accent);

            if (_trj.HasTarget)
            {
                _t2BodyLbl.text = string.IsNullOrEmpty(_trj.TargetBodyName) ? "BODY" : _trj.TargetBodyName.ToUpperInvariant();
                _t2BodyLbl.color = VectorResources.Ok;

                _fmt.Clear();
                _fmt.AppendFixed(_trj.TargetLat, 4, false, true); _fmt.Append("°, ");
                _fmt.AppendFixed(_trj.TargetLon, 4, false, true); _fmt.Append('°');
                _fmt.Commit(_t2CoordLbl);

                if (_trj.HasImpact)
                {
                    _fmt.FormatDistance(_trj.TargetDistMeters, false);
                    _fmt.Commit(_t2ErrLbl);
                    _t2ErrLbl.color = _trj.TargetDistMeters < 1000.0 ? VectorResources.Ok : VectorResources.Amber;
                }
                else { _t2ErrLbl.text = "NO IMPACT"; _t2ErrLbl.color = VectorResources.FgMuted; }

                if (forceInputs)
                {
                    if (!_inpLat.isFocused) VectorResources.SetInputTextQuiet(_inpLat, _trj.TargetLat.ToString("0.0000", CultureInfo.InvariantCulture));
                    if (!_inpLon.isFocused) VectorResources.SetInputTextQuiet(_inpLon, _trj.TargetLon.ToString("0.0000", CultureInfo.InvariantCulture));
                }
            }
            else
            {
                _t2BodyLbl.text = "NO TARGET"; _t2BodyLbl.color = VectorResources.FgMuted;
                _t2CoordLbl.text = "--";
                _t2ErrLbl.text = "--"; _t2ErrLbl.color = VectorResources.FgMuted;
            }
        }

        private void SyncCfgTab()
        {
            _cfgEngineVal.text = _trj.BackendDisplayName;
            _cfgEngineVal.color = _trj.Backend == TrajectoryBackendKind.VectorTrajectories ? VectorResources.Ok : VectorResources.Amber;
            _cfgAeroVal.text = _trj.AeroModelName;
            _fmt.Clear(); _fmt.AppendFixed(_trj.SolveMs, 2); _fmt.Append(" ms"); _fmt.Commit(_cfgSolveVal);
            _fmt.Clear(); _fmt.AppendInt(_trj.ErrorCount); _fmt.Commit(_cfgErrVal);
            _cfgErrVal.color = _trj.ErrorCount > 0 ? VectorResources.Danger : VectorResources.Ok;

            bool cacheOn = _trj.UseCache;
            bool autoOn = _trj.AutoUpdateAero;
            bool defRet = _trj.DefaultRetrograde;

            _cfgCacheLbl.text = cacheOn ? "CACHE: ON" : "MODE: EXACT";
            VectorResources.SetButtonStyle(_cfgCacheBg, _cfgCacheLbl,
                cacheOn ? VectorResources.OkFill : VectorResources.AmberFill,
                cacheOn ? VectorResources.Ok : VectorResources.Amber,
                cacheOn ? VectorResources.Ok : VectorResources.Amber);

            VectorResources.SetButtonStyle(_cfgAutoBg, _cfgAutoLbl,
                autoOn ? VectorResources.AccentFill : VectorResources.Surface1,
                autoOn ? VectorResources.Accent : VectorResources.Line,
                autoOn ? VectorResources.Accent : VectorResources.FgMuted);

            VectorResources.SetButtonStyle(_cfgDefRetBg, _cfgDefRetLbl,
                defRet ? VectorResources.AmberFill : VectorResources.Surface1,
                defRet ? VectorResources.Amber : VectorResources.Line,
                defRet ? VectorResources.Amber : VectorResources.FgMuted);

            double curDt = _trj.IntegrationStepSize;
            for (int i = 0; i < _dtPresets.Length; i++)
            {
                bool on = Math.Abs(curDt - _dtPresets[i]) < 0.2;
                VectorResources.SetButtonStyle(_dtBgs[i], _dtLbls[i],
                    on ? VectorResources.AccentFill : VectorResources.Surface1,
                    on ? VectorResources.Accent : VectorResources.Line,
                    on ? VectorResources.Accent : VectorResources.Fg2);
            }

            int curPatches = _trj.MaxPatchCount;
            for (int i = 0; i < 4; i++)
            {
                bool on = (i + 1) == curPatches;
                VectorResources.SetButtonStyle(_patchBgs[i], _patchLbls[i],
                    on ? VectorResources.AccentFill : VectorResources.Surface1,
                    on ? VectorResources.Accent : VectorResources.Line,
                    on ? VectorResources.Accent : VectorResources.Fg2);
            }
        }

        private void AppendCompactDist(double meters)
        {
            if (meters < 1000.0) { _fmt.AppendFixed(meters, 0); _fmt.Append(" m"); }
            else if (meters < 1e6) { _fmt.AppendFixed(meters / 1000.0, 2); _fmt.Append(" km"); }
            else { _fmt.AppendFixed(meters / 1e6, 2); _fmt.Append(" Mm"); }
        }
    }
}
