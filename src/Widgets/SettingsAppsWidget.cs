using System;
using System.Collections.Generic;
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
    /// Streamlined 2-Tab VectorHUD v2 Control Center (Alt+F8) + Mod App Launcher Popup (DESIGN_GUIDE.md v2):
    /// - Fixed-height header-draggable Settings (428x326):
    ///   * DECK: 4-Corner Flight/Map/Tracking panel visibility toggles + 13 Hide Stock & Mod UI switches.
    ///   * STYLE: First-class UI Scale (live 75-130% slider + 5 quick presets), Box Opacity slider,
    ///     Corner Margin pills (0/6/12/18 px), NavBall Theme, Altitude Format, Guidance Backend, Staging Mode, Profiler.
    /// - Footer: APPS + KEYS triggers + live micro-profiler readout + SAVE.
    /// </summary>
    public sealed class SettingsAppsWidget
    {
        private readonly VectorHudSettings _cfg;
        private readonly StockHudManager _stock;
        private readonly MechJebBridge _mj;
        private readonly FmrsBridge _fmrs;
        private readonly TrajectoriesBridge _trj;
        private readonly FarBridge _far;
        private readonly TwpBridge _twp;
        private readonly MoarConicsBridge _mc;
        private readonly AppLauncherBridge _apps;
        private readonly Func<HudSceneProfile> _getProfile;
        private readonly Action _onResetDeckDefaults;
        private readonly Action _onStyleOrVisibilityChanged;
        private readonly Action<float, PopupFrame> _onScaleChanged;
        private readonly Action<float> _onBoxOpacityChanged;
        private readonly Action _onOpenShortcuts;

        private PopupFrame _settingsPopup;
        private PopupFrame _appsPopup;
        private PopupFrame _orbitAdvPopup;

        // Settings Tabs (0=DECK, 1=STYLE)
        private readonly VectorRectGraphic[] _tabBgs = new VectorRectGraphic[2];
        private readonly TextMeshProUGUI[] _tabLbls = new TextMeshProUGUI[2];
        private readonly GameObject[] _tabPanes = new GameObject[2];

        // TAB 0: DECK (4-Corner Visibility + Hide Stock & Mod UI)
        private readonly string[] _panelIds = { "timewarp", "director", "altimetry", "resources", "nav", "staging", "maneuver" };
        private readonly string[] _panelNames = { "TIME & MISSION", "FLIGHT DIRECTOR", "FLIGHT DATA", "SHIP & CREW", "NAV & CONTROL", "STAGING", "MANEUVER & ΔV" };
        private readonly VectorRectGraphic[] _fltVisBgs = new VectorRectGraphic[7];
        private readonly TextMeshProUGUI[] _fltVisLbls = new TextMeshProUGUI[7];
        private readonly VectorRectGraphic[] _mapVisBgs = new VectorRectGraphic[7];
        private readonly TextMeshProUGUI[] _mapVisLbls = new TextMeshProUGUI[7];
        private TextMeshProUGUI _deckProfLbl;
        private readonly VectorRectGraphic[] _stockBgs = new VectorRectGraphic[13];
        private readonly TextMeshProUGUI[] _stockLbls = new TextMeshProUGUI[13];

        // TAB 1: STYLE (First-Class UI Scale + Box Opacity + Corner Margin + Theme/Format/Guidance/Staging/Profiler)
        private Slider _scaleSlider;
        private VectorRectGraphic _scaleFill;
        private TextMeshProUGUI _scaleValLbl;
        private readonly float[] _scalePresets = { 0.85f, 0.95f, 1.00f, 1.10f, 1.20f };
        private readonly VectorRectGraphic[] _scaleBgs = new VectorRectGraphic[5];
        private readonly TextMeshProUGUI[] _scaleLbls = new TextMeshProUGUI[5];

        private Slider _opacitySlider;
        private VectorRectGraphic _opacityFill;
        private TextMeshProUGUI _opacityValLbl;

        private readonly float[] _marginPresets = { 0f, 6f, 12f, 18f };
        private readonly VectorRectGraphic[] _marginBgs = new VectorRectGraphic[4];
        private readonly TextMeshProUGUI[] _marginLbls = new TextMeshProUGUI[4];

        private readonly float[] _gapPresets = { 0f, 3f, 6f, 12f };
        private readonly VectorRectGraphic[] _gapBgs = new VectorRectGraphic[4];
        private readonly TextMeshProUGUI[] _gapLbls = new TextMeshProUGUI[4];

        private readonly VectorRectGraphic[] _themeBgs = new VectorRectGraphic[3];
        private readonly TextMeshProUGUI[] _themeLbls = new TextMeshProUGUI[3];
        private readonly VectorRectGraphic[] _stgModeBgs = new VectorRectGraphic[3];
        private readonly TextMeshProUGUI[] _stgModeLbls = new TextMeshProUGUI[3];
        private VectorRectGraphic _fmtAutoBg, _fmtKspBg, _guidMjBg, _guidSasBg, _profOffBg, _profOnBg;
        private TextMeshProUGUI _fmtAutoLbl, _fmtKspLbl, _guidMjLbl, _guidSasLbl, _profOffLbl, _profOnLbl;
        private VectorRectGraphic _mcBurstBg, _mcSoiBg, _mcMjSyncBg;
        private TextMeshProUGUI _mcBurstLbl, _mcSoiLbl, _mcMjSyncLbl;

        // Tier 2 Quick Orbit Lines row in STYLE
        private VectorRectGraphic _orbEnBg, _orbThemeBg, _orbStyleBg, _orbAdvBg;
        private TextMeshProUGUI _orbEnLbl, _orbThemeLbl, _orbStyleLbl, _orbAdvLbl;

        // Tier 3 ORBIT ADVANCED popup controls
        private VectorRectGraphic _oaMasterBg;
        private TextMeshProUGUI _oaMasterLbl;
        private readonly VectorRectGraphic[] _oaPerfBgs = new VectorRectGraphic[2];
        private readonly TextMeshProUGUI[] _oaPerfLbls = new TextMeshProUGUI[2];
        private readonly VectorRectGraphic[] _oaThemeBgs = new VectorRectGraphic[3];
        private readonly TextMeshProUGUI[] _oaThemeLbls = new TextMeshProUGUI[3];
        private readonly VectorRectGraphic[] _oaStyleBgs = new VectorRectGraphic[3];
        private readonly TextMeshProUGUI[] _oaStyleLbls = new TextMeshProUGUI[3];
        private readonly VectorRectGraphic[] _oaDashBgs = new VectorRectGraphic[3];
        private readonly TextMeshProUGUI[] _oaDashLbls = new TextMeshProUGUI[3];
        private readonly VectorRectGraphic[] _oaFbBgs = new VectorRectGraphic[3];
        private readonly TextMeshProUGUI[] _oaFbLbls = new TextMeshProUGUI[3];
        private Slider _oaWidthSlider, _oaDimSlider;
        private VectorRectGraphic _oaWidthFill, _oaDimFill;
        private TextMeshProUGUI _oaWidthValLbl, _oaDimValLbl;
        private VectorRectGraphic _oaDirFadeBg, _oaAtmoClipBg, _oaBfxDimBg, _oaContractBg;
        private TextMeshProUGUI _oaDirFadeLbl, _oaAtmoClipLbl, _oaBfxDimLbl, _oaContractLbl;
        private VectorRectGraphic _oaEdgeClickBg, _oaSmartSnapBg, _oaCalmGizmoBg;
        private TextMeshProUGUI _oaEdgeClickLbl, _oaSmartSnapLbl, _oaCalmGizmoLbl;
        private TextMeshProUGUI _oaStatsLbl;

        // Footer APPS trigger + profiler readout
        private VectorRectGraphic _appsBtnBg;
        private TextMeshProUGUI _appsBtnLbl, _profReadoutLbl;

        // App Launcher Popup controls
        private TMP_InputField _appSearch;
        private RectTransform _appGridContent;
        private TextMeshProUGUI _appCountLbl;
        private readonly VectorRectGraphic[] _appFilterBgs = new VectorRectGraphic[3];
        private readonly TextMeshProUGUI[] _appFilterLbls = new TextMeshProUGUI[3];
        private int _appFilter; // 0=ALL, 1=MODS, 2=STOCK

        private int _activeTab;

        public SettingsAppsWidget(
            Transform canvasRoot,
            VectorHudSettings cfg,
            StockHudManager stock,
            MechJebBridge mj,
            FmrsBridge fmrs,
            TrajectoriesBridge trj,
            FarBridge far,
            TwpBridge twp,
            AppLauncherBridge apps,
            Func<HudSceneProfile> getProfile,
            Action onResetDeckDefaults,
            Action onStyleOrVisibilityChanged,
            Action<float, PopupFrame> onScaleChanged,
            Action<float> onBoxOpacityChanged,
            MoarConicsBridge mc = null,
            Action onOpenShortcuts = null)
        {
            _cfg = cfg;
            _stock = stock;
            _mj = mj;
            _fmrs = fmrs;
            _trj = trj;
            _far = far;
            _twp = twp;
            _mc = mc;
            _apps = apps;
            _getProfile = getProfile;
            _onResetDeckDefaults = onResetDeckDefaults;
            _onStyleOrVisibilityChanged = onStyleOrVisibilityChanged;
            _onScaleChanged = onScaleChanged;
            _onBoxOpacityChanged = onBoxOpacityChanged;
            _onOpenShortcuts = onOpenShortcuts;

            BuildSettingsPopup(canvasRoot);
            BuildAppLauncherPopup(canvasRoot);
            if (_mc != null && _mc.HasOrbitOverhaulApi)
                BuildOrbitAdvancedPopup(canvasRoot);
            SwitchTab(0);
        }

        public void ToggleSettings()
        {
            if (_settingsPopup.IsOpen) _settingsPopup.Hide();
            else
            {
                RefreshSettingsUI();
                _settingsPopup.Show();
            }
        }

        public void ToggleApps()
        {
            if (_appsPopup.IsOpen) _appsPopup.Hide();
            else
            {
                _apps.Refresh();
                RebuildAppGrid();
                _appsPopup.Show();
            }
        }

        public void ToggleOrbitAdvanced()
        {
            if (_orbitAdvPopup == null) return;
            if (_orbitAdvPopup.IsOpen) _orbitAdvPopup.Hide();
            else
            {
                RefreshOrbitAdvancedUI();
                _orbitAdvPopup.Show();
            }
        }

        private float _nextOrbitStatsTick;

        public void TickOrbitAdvStats()
        {
            if (_orbitAdvPopup == null || !_orbitAdvPopup.IsOpen || _oaStatsLbl == null || _mc == null || !_mc.HasOrbitOverhaulApi)
                return;
            if (Time.unscaledTime < _nextOrbitStatsTick)
                return;
            _nextOrbitStatsTick = Time.unscaledTime + 0.25f;

            if (_mc.TryGetOrbitRenderStats(out _, out int dc, out int ren, out int cul, out int vtx, out double ms))
                _oaStatsLbl.text = $"{dc} DC · {ren} ORB ({cul} CUL) · {vtx / 1000f:0.0}K VTX · {ms:0.00}ms";
            else
                _oaStatsLbl.text = _mc.EnableVectorOrbitLines ? "IDLE (MAP VIEW / TRACKING)" : "STOCK VECTROSITY ACTIVE";
        }

        public void UpdateProfilerText(string text)
        {
            if (_profReadoutLbl != null && _settingsPopup.IsOpen)
                _profReadoutLbl.text = _cfg.ShowProfiler ? text : string.Empty;
        }

        private void BuildSettingsPopup(Transform canvasRoot)
        {
            float h = (_mc != null && _mc.HasOrbitOverhaulApi) ? 390f
                : ((_mc != null && _mc.IsInstalled) ? 362f : 336f);
            _settingsPopup = PopupFrame.Create("Settings", canvasRoot, 428f, h, 26f, 28f);
            _settingsPopup.OnClosed += () => _cfg.SaveAll();

            var title = VectorResources.CreateText("Title", _settingsPopup.HeaderRect, "VECTORHUD", 9f, VectorResources.Fg, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(title.rectTransform, 10f, 6f, 96f, 14f);

            string[] tabs = { "DECK", "STYLE" };
            for (int i = 0; i < 2; i++)
            {
                int idx = i;
                VectorResources.CreateButton("Tab_" + tabs[i], _settingsPopup.HeaderRect, tabs[i], 7.8f, () => SwitchTab(idx), out _tabBgs[i], out _tabLbls[i]);
                VectorResources.SetTopLeft(_tabBgs[i].rectTransform, 134f + i * 86f, 4f, 80f, 18f);
            }

            _tabPanes[0] = VectorResources.CreateUIObject("PaneDeck", _settingsPopup.BodyRect);
            VectorResources.Stretch(_tabPanes[0].GetComponent<RectTransform>());
            BuildDeckTab(_tabPanes[0].transform);

            _tabPanes[1] = VectorResources.CreateUIObject("PaneStyle", _settingsPopup.BodyRect);
            VectorResources.Stretch(_tabPanes[1].GetComponent<RectTransform>());
            BuildStyleTab(_tabPanes[1].transform);

            // FOOTER: APPS + KEYS (left) | Profiler (center) | SAVE (right)
            VectorResources.CreateButton("AppsTrigger", _settingsPopup.FooterRect, "APPS", 8.2f, ToggleApps, out _appsBtnBg, out _appsBtnLbl);
            VectorResources.SetButtonStyle(_appsBtnBg, _appsBtnLbl, VectorResources.AccentFill, Color.clear, VectorResources.Accent);
            VectorResources.SetTopLeft(_appsBtnBg.rectTransform, 8f, 5f, 66f, 18f);

            if (_onOpenShortcuts != null)
            {
                VectorResources.CreateButton("KeysTrigger", _settingsPopup.FooterRect, "KEYS", 8.2f, () => _onOpenShortcuts(), out var kBg, out var kLbl);
                VectorResources.SetButtonStyle(kBg, kLbl, VectorResources.Surface1, Color.clear, VectorResources.Fg);
                VectorResources.SetTopLeft(kBg.rectTransform, 78f, 5f, 64f, 18f);
            }

            _profReadoutLbl = VectorResources.CreateText("ProfLbl", _settingsPopup.FooterRect, "", 8f, VectorResources.FgMuted, TextAlignmentOptions.Center);
            VectorResources.SetTopLeft(_profReadoutLbl.rectTransform, 148f, 5f, 208f, 18f);

            VectorResources.CreateButton("SaveCfg", _settingsPopup.FooterRect, "SAVE", 8f, () => _cfg.SaveAll(), out var sBg, out var sLbl);
            VectorResources.SetButtonStyle(sBg, sLbl, VectorResources.OkFill, Color.clear, VectorResources.Ok);
            VectorResources.SetTopLeft(sBg.rectTransform, 364f, 5f, 56f, 18f);
        }

        private void BuildDeckTab(Transform p)
        {
            _deckProfLbl = VectorResources.CreateText("DProf", p, "4-CORNER DECK · FLIGHT & MAP", 7.8f, VectorResources.Accent, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(_deckProfLbl.rectTransform, 2f, 2f, 280f, 18f);

            VectorResources.CreateButton("ResetDeck", p, "DEFAULTS", 7.4f, () =>
            {
                _onResetDeckDefaults?.Invoke();
                RefreshSettingsUI();
            }, out var rBg, out var rLbl);
            VectorResources.SetButtonStyle(rBg, rLbl, VectorResources.Surface1, Color.clear, VectorResources.Fg2);
            VectorResources.SetTopLeft(rBg.rectTransform, 342f, 2f, 68f, 18f);

            // 7 Corner Panels in clean 2-col compact grid (y = 24..118)
            for (int i = 0; i < _panelIds.Length; i++)
            {
                string id = _panelIds[i];
                int col = i % 2;
                int row = i / 2;
                float x = col * 208f;
                float y = 24f + row * 24f;

                VectorResources.CreateButton("PVis_" + id, p, _panelNames[i], 7.5f, () =>
                {
                    HudSceneProfile cur = _getProfile();
                    HudSceneProfile target = cur == HudSceneProfile.TrackingStation ? HudSceneProfile.TrackingStation : HudSceneProfile.Flight;
                    _cfg.SetPanelVisible(target, id, !_cfg.IsPanelVisible(target, id));
                    _onStyleOrVisibilityChanged?.Invoke();
                    RefreshSettingsUI();
                }, out _fltVisBgs[i], out _fltVisLbls[i]);
                _fltVisLbls[i].alignment = TextAlignmentOptions.MidlineLeft;
                VectorResources.Stretch(_fltVisLbls[i].rectTransform, 6f, 0f, 4f, 0f);
                VectorResources.SetTopLeft(_fltVisBgs[i].rectTransform, x, y, 160f, 20f);

                VectorResources.CreateButton("PMap_" + id, p, "MAP", 7.0f, () =>
                {
                    _cfg.SetPanelVisible(HudSceneProfile.MapView, id, !_cfg.IsPanelVisible(HudSceneProfile.MapView, id));
                    _onStyleOrVisibilityChanged?.Invoke();
                    RefreshSettingsUI();
                }, out _mapVisBgs[i], out _mapVisLbls[i]);
                VectorResources.SetTopLeft(_mapVisBgs[i].rectTransform, x + 163f, y, 39f, 20f);
            }

            // Hide Stock & Mod UI section (y = 124..268)
            var sLbl = VectorResources.CreateText("SL", p, "HIDE STOCK & MOD UI", 7.8f, VectorResources.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(sLbl.rectTransform, 2f, 124f, 220f, 16f);

            string[] stockNames = { "NAVBALL", "ALTIMETER", "STAGING", "TIMEWARP", "PORTRAITS", "APP BAR", "MECHJEB", "KER HUD", "BETTERTW", "FMRS", "TRAJ UI", "TWP UI", "MOARCON" };
            for (int i = 0; i < 13; i++)
            {
                int idx = i;
                int row = i / 3;
                int col = i % 3;
                VectorResources.CreateButton("Stk_" + i, p, stockNames[i], 7.6f, () => ToggleStockFlag(idx), out _stockBgs[i], out _stockLbls[i]);
                VectorResources.SetTopLeft(_stockBgs[i].rectTransform, col * 139f, 144f + row * 25f, 134f, 21f);
            }
        }

        private void BuildStyleTab(Transform p)
        {
            // 1. FIRST-CLASS UI SCALE (y = 4..56): Live Slider (75%-130%) + 5 Quick Presets!
            var scLbl = VectorResources.CreateText("ScL", p, "UI SCALE", 8.0f, VectorResources.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(scLbl.rectTransform, 2f, 6f, 88f, 18f);

            var scSlGo = VectorResources.CreateUIObject("UiScaleSlider", p);
            VectorResources.SetTopLeft(scSlGo.GetComponent<RectTransform>(), 96f, 7f, 262f, 16f);
            var scTrack = VectorResources.CreatePanel("Track", scSlGo.transform, VectorResources.Surface2, Color.clear, 0f, true);
            VectorResources.Stretch(scTrack.rectTransform, 0f, 5f, 0f, 5f);

            _scaleFill = VectorResources.CreatePanel("Fill", scTrack.transform, Color.clear, Color.clear, 0f, false);
            _scaleFill.UseProgressFill = true;
            _scaleFill.ProgressColor = VectorResources.Accent;
            VectorResources.Stretch(_scaleFill.rectTransform, 1f, 1f, 1f, 1f);

            var scHandleArea = VectorResources.CreateUIObject("HandleArea", scSlGo.transform);
            VectorResources.Stretch(scHandleArea.GetComponent<RectTransform>(), 4f, 0f, 4f, 0f);
            var scHandleImg = VectorResources.CreatePanel("Handle", scHandleArea.transform, VectorResources.Accent, Color.clear, 0f, true);
            scHandleImg.rectTransform.sizeDelta = new Vector2(8f, 14f);

            _scaleSlider = scSlGo.AddComponent<Slider>();
            _scaleSlider.minValue = 75f;
            _scaleSlider.maxValue = 130f;
            _scaleSlider.wholeNumbers = true;
            _scaleSlider.handleRect = scHandleImg.rectTransform;
            _scaleSlider.onValueChanged.AddListener(v =>
            {
                float sc = Mathf.Clamp(v * 0.01f, 0.75f, 1.30f);
                _cfg.MasterScale = sc;
                SyncScaleVisuals(sc);
                // Defer scaling Settings itself until slider release -> 0px cursor drift while dragging!
                _onScaleChanged?.Invoke(sc, _settingsPopup);
            });
            var relProxy = scSlGo.AddComponent<SliderReleaseProxy>();
            relProxy.OnReleased = () =>
            {
                _onScaleChanged?.Invoke(_cfg.MasterScale, null);
                _cfg.SaveAll();
            };

            _scaleValLbl = VectorResources.CreateText("ScVal", p, "100%", 8.8f, VectorResources.Accent, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
            VectorResources.SetTopLeft(_scaleValLbl.rectTransform, 362f, 6f, 46f, 18f);

            for (int i = 0; i < _scalePresets.Length; i++)
            {
                float sc = _scalePresets[i];
                VectorResources.CreateButton("ScP_" + i, p, $"{Mathf.RoundToInt(sc * 100)}%", 7.6f, () =>
                {
                    _cfg.MasterScale = sc;
                    SyncScaleVisuals(sc);
                    _onScaleChanged?.Invoke(sc, null);
                    _cfg.SaveAll();
                }, out _scaleBgs[i], out _scaleLbls[i]);
                VectorResources.SetTopLeft(_scaleBgs[i].rectTransform, 96f + i * 63f, 29f, 59f, 20f);
            }

            // 2. BOX OPACITY SLIDER (y = 58..78)
            var opLbl = VectorResources.CreateText("OpL", p, "BOX OPACITY", 7.8f, VectorResources.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(opLbl.rectTransform, 2f, 58f, 92f, 18f);

            var slGo = VectorResources.CreateUIObject("BoxOpacitySlider", p);
            VectorResources.SetTopLeft(slGo.GetComponent<RectTransform>(), 96f, 59f, 262f, 16f);
            var slTrack = VectorResources.CreatePanel("Track", slGo.transform, VectorResources.Surface2, Color.clear, 0f, true);
            VectorResources.Stretch(slTrack.rectTransform, 0f, 5f, 0f, 5f);

            _opacityFill = VectorResources.CreatePanel("Fill", slTrack.transform, Color.clear, Color.clear, 0f, false);
            _opacityFill.UseProgressFill = true;
            _opacityFill.ProgressColor = VectorResources.Accent;
            VectorResources.Stretch(_opacityFill.rectTransform, 1f, 1f, 1f, 1f);

            var handleArea = VectorResources.CreateUIObject("HandleArea", slGo.transform);
            VectorResources.Stretch(handleArea.GetComponent<RectTransform>(), 4f, 0f, 4f, 0f);
            var handleImg = VectorResources.CreatePanel("Handle", handleArea.transform, VectorResources.Accent, Color.clear, 0f, true);
            handleImg.rectTransform.sizeDelta = new Vector2(8f, 14f);

            _opacitySlider = slGo.AddComponent<Slider>();
            _opacitySlider.minValue = 0f;
            _opacitySlider.maxValue = 100f;
            _opacitySlider.wholeNumbers = true;
            _opacitySlider.handleRect = handleImg.rectTransform;
            _opacitySlider.onValueChanged.AddListener(v =>
            {
                float op = Mathf.Clamp01(v * 0.01f);
                _cfg.BoxOpacity = op;
                SyncOpacitySliderVisual(op);
                _onBoxOpacityChanged?.Invoke(op);
            });

            _opacityValLbl = VectorResources.CreateText("OpVal", p, "100%", 8.6f, VectorResources.Accent, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
            VectorResources.SetTopLeft(_opacityValLbl.rectTransform, 362f, 58f, 46f, 18f);

            // 3. CORNER MARGIN (y = 82..103)
            var mLbl = VectorResources.CreateText("ML", p, "EDGE MARGIN", 7.8f, VectorResources.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(mLbl.rectTransform, 2f, 83f, 92f, 18f);

            string[] mNames = { "0px", "6px", "12px", "18px" };
            for (int i = 0; i < _marginPresets.Length; i++)
            {
                float margin = _marginPresets[i];
                VectorResources.CreateButton("Mg_" + i, p, mNames[i], 7.6f, () =>
                {
                    _cfg.CornerMargin = margin;
                    _onStyleOrVisibilityChanged?.Invoke();
                    RefreshSettingsUI();
                }, out _marginBgs[i], out _marginLbls[i]);
                VectorResources.SetTopLeft(_marginBgs[i].rectTransform, 96f + i * 79f, 82f, 75f, 21f);
            }

            // 4. MODULE GAP (y = 108..129 — 0px docks adjacent corner modules flush!)
            var gpLbl = VectorResources.CreateText("GpL", p, "MODULE GAP", 7.8f, VectorResources.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(gpLbl.rectTransform, 2f, 109f, 92f, 18f);

            string[] gNames = { "0px", "3px", "6px", "12px" };
            for (int i = 0; i < _gapPresets.Length; i++)
            {
                float gap = _gapPresets[i];
                VectorResources.CreateButton("Gp_" + i, p, gNames[i], 7.6f, () =>
                {
                    _cfg.ModuleGap = gap;
                    _onStyleOrVisibilityChanged?.Invoke();
                    RefreshSettingsUI();
                }, out _gapBgs[i], out _gapLbls[i]);
                VectorResources.SetTopLeft(_gapBgs[i].rectTransform, 96f + i * 79f, 108f, 75f, 21f);
            }

            // 5. NAVBALL THEME (y = 134..155)
            var tLbl = VectorResources.CreateText("TL", p, "NAVBALL", 7.8f, VectorResources.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(tLbl.rectTransform, 2f, 135f, 88f, 18f);

            string[] tNames = { "SPACEX", "MATTE", "MONO" };
            for (int i = 0; i < 3; i++)
            {
                NavBallTheme theme = (NavBallTheme)i;
                VectorResources.CreateButton("Th_" + i, p, tNames[i], 7.8f, () =>
                {
                    _cfg.NavTheme = theme;
                    _onStyleOrVisibilityChanged?.Invoke();
                    RefreshSettingsUI();
                }, out _themeBgs[i], out _themeLbls[i]);
                VectorResources.SetTopLeft(_themeBgs[i].rectTransform, 96f + i * 105f, 134f, 101f, 21f);
            }

            // 6. ALTITUDE FORMAT (y = 160..181)
            var aLbl = VectorResources.CreateText("AL", p, "ALTITUDE", 7.8f, VectorResources.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(aLbl.rectTransform, 2f, 161f, 88f, 18f);

            VectorResources.CreateButton("FmtAuto", p, "AUTO (m/km/Mm)", 7.8f, () =>
            {
                _cfg.AltitudeFormat = AltitudeFormatMode.AutoMetric;
                _onStyleOrVisibilityChanged?.Invoke();
                RefreshSettingsUI();
            }, out _fmtAutoBg, out _fmtAutoLbl);
            VectorResources.SetTopLeft(_fmtAutoBg.rectTransform, 96f, 160f, 154f, 21f);

            VectorResources.CreateButton("FmtKsp", p, "STOCK (m/K/M)", 7.8f, () =>
            {
                _cfg.AltitudeFormat = AltitudeFormatMode.StockKsp;
                _onStyleOrVisibilityChanged?.Invoke();
                RefreshSettingsUI();
            }, out _fmtKspBg, out _fmtKspLbl);
            VectorResources.SetTopLeft(_fmtKspBg.rectTransform, 254f, 160f, 154f, 21f);

            // 7. GUIDANCE BACKEND (y = 186..207)
            var gLbl = VectorResources.CreateText("GL", p, "GUIDANCE", 7.8f, VectorResources.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(gLbl.rectTransform, 2f, 187f, 88f, 18f);

            VectorResources.CreateButton("GuidMj", p, "SMARTASS (MJ)", 7.6f, () =>
            {
                _cfg.UseStockSasForGuidance = false;
                _onStyleOrVisibilityChanged?.Invoke();
                RefreshSettingsUI();
            }, out _guidMjBg, out _guidMjLbl);
            VectorResources.SetTopLeft(_guidMjBg.rectTransform, 96f, 186f, 154f, 21f);

            VectorResources.CreateButton("GuidSas", p, "KSP SAS (ATT=MJ)", 7.6f, () =>
            {
                _cfg.UseStockSasForGuidance = true;
                _onStyleOrVisibilityChanged?.Invoke();
                RefreshSettingsUI();
            }, out _guidSasBg, out _guidSasLbl);
            VectorResources.SetTopLeft(_guidSasBg.rectTransform, 254f, 186f, 154f, 21f);

            // 8. STAGING MODE (y = 212..233)
            var stgLbl = VectorResources.CreateText("StgML", p, "STAGING", 7.8f, VectorResources.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(stgLbl.rectTransform, 2f, 213f, 88f, 18f);

            string[] stgNames = { "SMART PILL", "MANUAL", "AUTO-HIDE" };
            for (int i = 0; i < 3; i++)
            {
                StagingBehaviorMode mode = (StagingBehaviorMode)i;
                VectorResources.CreateButton("StgM_" + i, p, stgNames[i], 7.6f, () =>
                {
                    _cfg.StagingMode = mode;
                    _onStyleOrVisibilityChanged?.Invoke();
                    RefreshSettingsUI();
                }, out _stgModeBgs[i], out _stgModeLbls[i]);
                VectorResources.SetTopLeft(_stgModeBgs[i].rectTransform, 96f + i * 105f, 212f, 101f, 21f);
            }

            // 9. MICRO-PROFILER (y = 238..259)
            var prLbl = VectorResources.CreateText("PrL", p, "PROFILER", 7.8f, VectorResources.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(prLbl.rectTransform, 2f, 239f, 88f, 18f);

            VectorResources.CreateButton("PrOff", p, "OFF", 7.8f, () => { _cfg.ShowProfiler = false; RefreshSettingsUI(); }, out _profOffBg, out _profOffLbl);
            VectorResources.SetTopLeft(_profOffBg.rectTransform, 96f, 238f, 74f, 21f);

            VectorResources.CreateButton("PrOn", p, "ON", 7.8f, () => { _cfg.ShowProfiler = true; RefreshSettingsUI(); }, out _profOnBg, out _profOnLbl);
            VectorResources.SetTopLeft(_profOnBg.rectTransform, 174f, 238f, 74f, 21f);

            // 10. ORBIT SOLVER ENGINE (y = 264..285 — shown only when MoarConics is installed)
            if (_mc != null && _mc.IsInstalled)
            {
                var osLbl = VectorResources.CreateText("OsL", p, "ORBIT SOLVER", 7.8f, VectorResources.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
                VectorResources.SetTopLeft(osLbl.rectTransform, 2f, 265f, 92f, 18f);

                VectorResources.CreateButton("McEn", p, "SOLVER: ON", 7.4f, () =>
                {
                    _mc.MasterEnabled = !_mc.MasterEnabled;
                    _mc.SaveSettings();
                    RefreshSettingsUI();
                }, out _mcBurstBg, out _mcBurstLbl);
                VectorResources.SetTopLeft(_mcBurstBg.rectTransform, 96f, 264f, 98f, 21f);

                VectorResources.CreateButton("McSoi", p, "SOI: AUTO", 7.4f, () =>
                {
                    _mc.SoiSolverMode = (_mc.SoiSolverMode + 1) % 3;
                    _mc.SaveSettings();
                    RefreshSettingsUI();
                }, out _mcSoiBg, out _mcSoiLbl);
                VectorResources.SetTopLeft(_mcSoiBg.rectTransform, 198f, 264f, 102f, 21f);

                VectorResources.CreateButton("McMj", p, "MJ IGN SYNC", 7.4f, () =>
                {
                    _mc.SyncMechJebIgnitionTiming = !_mc.SyncMechJebIgnitionTiming;
                    _mc.SaveSettings();
                    RefreshSettingsUI();
                }, out _mcMjSyncBg, out _mcMjSyncLbl);
                VectorResources.SetTopLeft(_mcMjSyncBg.rectTransform, 304f, 264f, 104f, 21f);

                // 11. ORBIT LINES QUICK CONTROLS (y = 290..311 — Tier 2 user-friendly + ADV drawer trigger)
                if (_mc.HasOrbitOverhaulApi)
                {
                    var olLbl = VectorResources.CreateText("OlL", p, "ORBIT LINES", 7.8f, VectorResources.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
                    VectorResources.SetTopLeft(olLbl.rectTransform, 2f, 291f, 92f, 18f);

                    VectorResources.CreateButton("OrbEn", p, "VECTOR", 7.4f, () =>
                    {
                        _mc.EnableVectorOrbitLines = !_mc.EnableVectorOrbitLines;
                        _mc.SaveSettings();
                        RefreshSettingsUI();
                        RefreshOrbitAdvancedUI();
                    }, out _orbEnBg, out _orbEnLbl);
                    VectorResources.SetTopLeft(_orbEnBg.rectTransform, 96f, 290f, 76f, 21f);

                    VectorResources.CreateButton("OrbTh", p, "TACTICAL", 7.4f, () =>
                    {
                        _mc.OrbitTheme = (_mc.OrbitTheme + 1) % 3;
                        _mc.SaveSettings();
                        RefreshSettingsUI();
                        RefreshOrbitAdvancedUI();
                    }, out _orbThemeBg, out _orbThemeLbl);
                    VectorResources.SetTopLeft(_orbThemeBg.rectTransform, 176f, 290f, 84f, 21f);

                    VectorResources.CreateButton("OrbSt", p, "DASHED", 7.4f, () =>
                    {
                        _mc.ManeuverLineStyle = (_mc.ManeuverLineStyle + 1) % 3;
                        _mc.SaveSettings();
                        RefreshSettingsUI();
                        RefreshOrbitAdvancedUI();
                    }, out _orbStyleBg, out _orbStyleLbl);
                    VectorResources.SetTopLeft(_orbStyleBg.rectTransform, 264f, 290f, 78f, 21f);

                    VectorResources.CreateButton("OrbAdv", p, "ADV", 7.4f, ToggleOrbitAdvanced, out _orbAdvBg, out _orbAdvLbl);
                    VectorResources.SetTopLeft(_orbAdvBg.rectTransform, 346f, 290f, 62f, 21f);
                }
            }
        }

        private void BuildOrbitAdvancedPopup(Transform canvasRoot)
        {
            _orbitAdvPopup = PopupFrame.Create("OrbitLinesAdv", canvasRoot, 396f, 326f, 26f, 28f);
            _orbitAdvPopup.OnClosed += () => _mc?.SaveSettings();

            var title = VectorResources.CreateText("Title", _orbitAdvPopup.HeaderRect, "ORBIT LINES · ADVANCED", 8.8f, VectorResources.Fg, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(title.rectTransform, 10f, 6f, 240f, 14f);

            Transform p = _orbitAdvPopup.BodyRect;

            // Row 0 (y = 2): MASTER + PERFORMANCE MODE
            var r0 = VectorResources.CreateText("OaR0", p, "RENDERER", 7.6f, VectorResources.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(r0.rectTransform, 2f, 3f, 82f, 18f);

            VectorResources.CreateButton("OaMst", p, "VECTOR: ON", 7.5f, () =>
            {
                _mc.EnableVectorOrbitLines = !_mc.EnableVectorOrbitLines;
                RefreshOrbitAdvancedUI();
                RefreshSettingsUI();
            }, out _oaMasterBg, out _oaMasterLbl);
            VectorResources.SetTopLeft(_oaMasterBg.rectTransform, 88f, 2f, 104f, 21f);

            var pLbl = VectorResources.CreateText("OaPL", p, "PERF", 7.4f, VectorResources.FgMuted, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
            VectorResources.SetTopLeft(pLbl.rectTransform, 196f, 3f, 36f, 18f);

            string[] perfNames = { "BALANCED", "ECO" };
            for (int i = 0; i < 2; i++)
            {
                int idx = i;
                VectorResources.CreateButton("OaPf_" + i, p, perfNames[i], 7.4f, () =>
                {
                    _mc.OrbitPerfMode = idx;
                    RefreshOrbitAdvancedUI();
                }, out _oaPerfBgs[i], out _oaPerfLbls[i]);
                VectorResources.SetTopLeft(_oaPerfBgs[i].rectTransform, 238f + i * 71f, 2f, 67f, 21f);
            }

            // Row 1 (y = 28): COLOR THEME
            var r1 = VectorResources.CreateText("OaR1", p, "PALETTE", 7.6f, VectorResources.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(r1.rectTransform, 2f, 29f, 82f, 18f);
            string[] thNames = { "TACTICAL", "STOCK+", "HI-CONTRAST" };
            for (int i = 0; i < 3; i++)
            {
                int idx = i;
                VectorResources.CreateButton("OaTh_" + i, p, thNames[i], 7.4f, () =>
                {
                    _mc.OrbitTheme = idx;
                    RefreshOrbitAdvancedUI();
                    RefreshSettingsUI();
                }, out _oaThemeBgs[i], out _oaThemeLbls[i]);
                VectorResources.SetTopLeft(_oaThemeBgs[i].rectTransform, 88f + i * 97f, 28f, 93f, 21f);
            }

            // Row 2 (y = 54): MANEUVER LINE STYLE
            var r2 = VectorResources.CreateText("OaR2", p, "MANEUVER", 7.6f, VectorResources.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(r2.rectTransform, 2f, 55f, 82f, 18f);
            string[] stNames = { "DASHED", "DOTTED", "SOLID" };
            for (int i = 0; i < 3; i++)
            {
                int idx = i;
                VectorResources.CreateButton("OaSt_" + i, p, stNames[i], 7.4f, () =>
                {
                    _mc.ManeuverLineStyle = idx;
                    RefreshOrbitAdvancedUI();
                    RefreshSettingsUI();
                }, out _oaStyleBgs[i], out _oaStyleLbls[i]);
                VectorResources.SetTopLeft(_oaStyleBgs[i].rectTransform, 88f + i * 97f, 54f, 93f, 21f);
            }

            // Row 3 (y = 80): DASH / DOT SPACING
            var r3 = VectorResources.CreateText("OaR3", p, "SPACING", 7.6f, VectorResources.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(r3.rectTransform, 2f, 81f, 82f, 18f);
            string[] dsNames = { "COMPACT", "NORMAL", "WIDE" };
            for (int i = 0; i < 3; i++)
            {
                int idx = i;
                VectorResources.CreateButton("OaDs_" + i, p, dsNames[i], 7.4f, () =>
                {
                    _mc.OrbitDashScale = idx;
                    RefreshOrbitAdvancedUI();
                }, out _oaDashBgs[i], out _oaDashLbls[i]);
                VectorResources.SetTopLeft(_oaDashBgs[i].rectTransform, 88f + i * 97f, 80f, 93f, 21f);
            }

            // Row 4 (y = 106): FINITE-BURN DISPLAY MODE
            var r4 = VectorResources.CreateText("OaR4", p, "FINITE BURN", 7.6f, VectorResources.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(r4.rectTransform, 2f, 107f, 82f, 18f);
            string[] fbNames = { "UNIFIED", "COMPARE", "IMPULSIVE" };
            for (int i = 0; i < 3; i++)
            {
                int idx = i;
                VectorResources.CreateButton("OaFb_" + i, p, fbNames[i], 7.4f, () =>
                {
                    _mc.FiniteBurnDisplayMode = idx;
                    RefreshOrbitAdvancedUI();
                }, out _oaFbBgs[i], out _oaFbLbls[i]);
                VectorResources.SetTopLeft(_oaFbBgs[i].rectTransform, 88f + i * 97f, 106f, 93f, 21f);
            }

            // Row 5 (y = 134): LINE WIDTH SLIDER (70%..160%)
            var r5 = VectorResources.CreateText("OaR5", p, "LINE WIDTH", 7.6f, VectorResources.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(r5.rectTransform, 2f, 135f, 82f, 18f);
            BuildCompactSlider(p, "OaWSl", 88f, 136f, 240f, 70f, 160f, out _oaWidthSlider, out _oaWidthFill, v =>
            {
                float w = Mathf.Clamp(v * 0.01f, 0.70f, 1.60f);
                _mc.OrbitWidthScale = w;
                SyncOrbitSliders();
            });
            _oaWidthValLbl = VectorResources.CreateText("OaWV", p, "100%", 8.2f, VectorResources.Accent, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
            VectorResources.SetTopLeft(_oaWidthValLbl.rectTransform, 332f, 135f, 44f, 18f);

            // Row 6 (y = 160): BACKGROUND DIM SLIDER (0%..85%)
            var r6 = VectorResources.CreateText("OaR6", p, "BG DIM", 7.6f, VectorResources.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(r6.rectTransform, 2f, 161f, 82f, 18f);
            BuildCompactSlider(p, "OaDSl", 88f, 162f, 240f, 0f, 85f, out _oaDimSlider, out _oaDimFill, v =>
            {
                float d = Mathf.Clamp(v * 0.01f, 0.0f, 0.85f);
                _mc.BackgroundOrbitDim = d;
                SyncOrbitSliders();
            });
            _oaDimValLbl = VectorResources.CreateText("OaDV", p, "48%", 8.2f, VectorResources.Accent, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
            VectorResources.SetTopLeft(_oaDimValLbl.rectTransform, 332f, 161f, 44f, 18f);

            // Row 7 (y = 188): VISUAL & TRAJECTORIES HANDOFF TOGGLES
            var r7 = VectorResources.CreateText("OaR7", p, "SEAMLESS", 7.6f, VectorResources.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(r7.rectTransform, 2f, 189f, 82f, 18f);

            VectorResources.CreateButton("OaDF", p, "DIR FADE", 7.2f, () => { _mc.OrbitDirectionalFade = !_mc.OrbitDirectionalFade; RefreshOrbitAdvancedUI(); }, out _oaDirFadeBg, out _oaDirFadeLbl);
            VectorResources.SetTopLeft(_oaDirFadeBg.rectTransform, 88f, 188f, 69f, 21f);

            VectorResources.CreateButton("OaAC", p, "ATMO CLIP", 7.2f, () => { _mc.OrbitAtmoHandoff = !_mc.OrbitAtmoHandoff; RefreshOrbitAdvancedUI(); }, out _oaAtmoClipBg, out _oaAtmoClipLbl);
            VectorResources.SetTopLeft(_oaAtmoClipBg.rectTransform, 161f, 188f, 72f, 21f);

            VectorResources.CreateButton("OaBD", p, "BFX DIM", 7.2f, () => { _mc.OrbitBodyFixedDim = !_mc.OrbitBodyFixedDim; RefreshOrbitAdvancedUI(); }, out _oaBfxDimBg, out _oaBfxDimLbl);
            VectorResources.SetTopLeft(_oaBfxDimBg.rectTransform, 237f, 188f, 65f, 21f);

            VectorResources.CreateButton("OaCT", p, "CONTRACT", 7.2f, () => { _mc.OrbitContractAnimated = !_mc.OrbitContractAnimated; RefreshOrbitAdvancedUI(); }, out _oaContractBg, out _oaContractLbl);
            VectorResources.SetTopLeft(_oaContractBg.rectTransform, 306f, 188f, 70f, 21f);

            // Row 8 (y = 216): MANUAL MANEUVER CLICK QOL & AUTO-CALM GIZMO
            var r8 = VectorResources.CreateText("OaR8", p, "INTERACT", 7.6f, VectorResources.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(r8.rectTransform, 2f, 217f, 82f, 18f);

            VectorResources.CreateButton("OaEC", p, "EDGE-ON", 7.3f, () => { _mc.OrbitEdgeOnClickFix = !_mc.OrbitEdgeOnClickFix; RefreshOrbitAdvancedUI(); }, out _oaEdgeClickBg, out _oaEdgeClickLbl);
            VectorResources.SetTopLeft(_oaEdgeClickBg.rectTransform, 88f, 216f, 88f, 21f);

            VectorResources.CreateButton("OaSS", p, "SNAP AP/PE", 7.3f, () => { _mc.OrbitSmartSnap = !_mc.OrbitSmartSnap; RefreshOrbitAdvancedUI(); }, out _oaSmartSnapBg, out _oaSmartSnapLbl);
            VectorResources.SetTopLeft(_oaSmartSnapBg.rectTransform, 180f, 216f, 98f, 21f);

            VectorResources.CreateButton("OaCG", p, "CALM GIZMO", 7.3f, () => { _mc.OrbitCalmGizmo = !_mc.OrbitCalmGizmo; RefreshOrbitAdvancedUI(); }, out _oaCalmGizmoBg, out _oaCalmGizmoLbl);
            VectorResources.SetTopLeft(_oaCalmGizmoBg.rectTransform, 282f, 216f, 94f, 21f);

            var snapHint = VectorResources.CreateText("OaSH", p, "Hold Alt near Ap/Pe/AN/DN for wider magnetic snap · 1 Draw Call · 0 GC", 7.0f, VectorResources.FgDim, TextAlignmentOptions.MidlineLeft);
            VectorResources.SetTopLeft(snapHint.rectTransform, 2f, 242f, 374f, 14f);

            // Footer: Live Perf Telemetry + RESET + SAVE
            _oaStatsLbl = VectorResources.CreateText("OaSt", _orbitAdvPopup.FooterRect, "1 DC · READY", 7.4f, VectorResources.FgMuted, TextAlignmentOptions.MidlineLeft);
            VectorResources.SetTopLeft(_oaStatsLbl.rectTransform, 8f, 5f, 250f, 18f);

            VectorResources.CreateButton("OaRst", _orbitAdvPopup.FooterRect, "RESET", 7.6f, () =>
            {
                _mc.EnableVectorOrbitLines = true;
                _mc.OrbitTheme = 0;
                _mc.ManeuverLineStyle = 0;
                _mc.FiniteBurnDisplayMode = 0;
                _mc.OrbitPerfMode = 0;
                _mc.OrbitDashScale = 1;
                _mc.OrbitWidthScale = 1.0f;
                _mc.BackgroundOrbitDim = 0.48f;
                _mc.OrbitDirectionalFade = true;
                _mc.OrbitAtmoHandoff = true;
                _mc.OrbitBodyFixedDim = true;
                _mc.OrbitContractAnimated = true;
                _mc.OrbitEdgeOnClickFix = true;
                _mc.OrbitSmartSnap = true;
                _mc.OrbitCalmGizmo = true;
                _mc.SaveSettings();
                RefreshOrbitAdvancedUI();
                RefreshSettingsUI();
            }, out var rstBg, out var rstLbl);
            VectorResources.SetButtonStyle(rstBg, rstLbl, VectorResources.Surface1, Color.clear, VectorResources.Fg2);
            VectorResources.SetTopLeft(rstBg.rectTransform, 266f, 5f, 58f, 18f);

            VectorResources.CreateButton("OaSav", _orbitAdvPopup.FooterRect, "SAVE", 7.6f, () => _mc.SaveSettings(), out var savBg, out var savLbl);
            VectorResources.SetButtonStyle(savBg, savLbl, VectorResources.OkFill, Color.clear, VectorResources.Ok);
            VectorResources.SetTopLeft(savBg.rectTransform, 330f, 5f, 58f, 18f);
        }

        private static void BuildCompactSlider(
            Transform parent, string name, float x, float y, float w, float minVal, float maxVal,
            out Slider slider, out VectorRectGraphic fill, Action<float> onChanged)
        {
            var slGo = VectorResources.CreateUIObject(name, parent);
            VectorResources.SetTopLeft(slGo.GetComponent<RectTransform>(), x, y, w, 16f);
            var track = VectorResources.CreatePanel("Track", slGo.transform, VectorResources.Surface2, Color.clear, 0f, true);
            VectorResources.Stretch(track.rectTransform, 0f, 5f, 0f, 5f);

            fill = VectorResources.CreatePanel("Fill", track.transform, Color.clear, Color.clear, 0f, false);
            fill.UseProgressFill = true;
            fill.ProgressColor = VectorResources.Accent;
            VectorResources.Stretch(fill.rectTransform, 1f, 1f, 1f, 1f);

            var handleArea = VectorResources.CreateUIObject("HandleArea", slGo.transform);
            VectorResources.Stretch(handleArea.GetComponent<RectTransform>(), 4f, 0f, 4f, 0f);
            var handleImg = VectorResources.CreatePanel("Handle", handleArea.transform, VectorResources.Accent, Color.clear, 0f, true);
            handleImg.rectTransform.sizeDelta = new Vector2(8f, 14f);

            slider = slGo.AddComponent<Slider>();
            slider.minValue = minVal;
            slider.maxValue = maxVal;
            slider.wholeNumbers = true;
            slider.handleRect = handleImg.rectTransform;
            slider.onValueChanged.AddListener(v => onChanged?.Invoke(v));
        }

        private void SyncOrbitSliders()
        {
            if (_mc == null || !_mc.HasOrbitOverhaulApi) return;
            float w = _mc.OrbitWidthScale;
            int wPct = Mathf.RoundToInt(Mathf.Clamp(w, 0.70f, 1.60f) * 100f);
            if (_oaWidthSlider != null && Mathf.RoundToInt(_oaWidthSlider.value) != wPct)
                _oaWidthSlider.SetValueWithoutNotify(wPct);
            if (_oaWidthValLbl != null) _oaWidthValLbl.text = wPct + "%";
            if (_oaWidthFill != null)
            {
                float frac = Mathf.InverseLerp(0.70f, 1.60f, w);
                if (Mathf.Abs(_oaWidthFill.ProgressEnd - frac) > 0.002f)
                {
                    _oaWidthFill.ProgressEnd = frac;
                    _oaWidthFill.SetVerticesDirty();
                }
            }

            float d = _mc.BackgroundOrbitDim;
            int dPct = Mathf.RoundToInt(Mathf.Clamp(d, 0.0f, 0.85f) * 100f);
            if (_oaDimSlider != null && Mathf.RoundToInt(_oaDimSlider.value) != dPct)
                _oaDimSlider.SetValueWithoutNotify(dPct);
            if (_oaDimValLbl != null) _oaDimValLbl.text = dPct + "%";
            if (_oaDimFill != null)
            {
                float frac = Mathf.InverseLerp(0.0f, 0.85f, d);
                if (Mathf.Abs(_oaDimFill.ProgressEnd - frac) > 0.002f)
                {
                    _oaDimFill.ProgressEnd = frac;
                    _oaDimFill.SetVerticesDirty();
                }
            }
        }

        private void RefreshOrbitAdvancedUI()
        {
            if (_orbitAdvPopup == null || _mc == null || !_mc.HasOrbitOverhaulApi) return;

            bool vecOn = _mc.EnableVectorOrbitLines;
            _oaMasterLbl.text = vecOn ? "VECTOR: ON" : "STOCK LINES";
            VectorResources.SetSegmentedStyle(_oaMasterBg, _oaMasterLbl, vecOn, VectorResources.OkFill, VectorResources.Ok);

            int perf = _mc.OrbitPerfMode;
            for (int i = 0; i < 2; i++)
                VectorResources.SetSegmentedStyle(_oaPerfBgs[i], _oaPerfLbls[i], perf == i, VectorResources.AccentFill, VectorResources.Accent);

            int th = _mc.OrbitTheme;
            for (int i = 0; i < 3; i++)
                VectorResources.SetSegmentedStyle(_oaThemeBgs[i], _oaThemeLbls[i], th == i, VectorResources.AccentFill, VectorResources.Accent);

            int st = _mc.ManeuverLineStyle;
            for (int i = 0; i < 3; i++)
                VectorResources.SetSegmentedStyle(_oaStyleBgs[i], _oaStyleLbls[i], st == i, VectorResources.AccentFill, VectorResources.Accent);

            int ds = _mc.OrbitDashScale;
            for (int i = 0; i < 3; i++)
                VectorResources.SetSegmentedStyle(_oaDashBgs[i], _oaDashLbls[i], ds == i, VectorResources.AccentFill, VectorResources.Accent);

            int fb = _mc.FiniteBurnDisplayMode;
            for (int i = 0; i < 3; i++)
                VectorResources.SetSegmentedStyle(_oaFbBgs[i], _oaFbLbls[i], fb == i, VectorResources.AccentFill, VectorResources.Accent);

            SyncOrbitSliders();

            VectorResources.SetSegmentedStyle(_oaDirFadeBg, _oaDirFadeLbl, _mc.OrbitDirectionalFade, VectorResources.OkFill, VectorResources.Ok);
            VectorResources.SetSegmentedStyle(_oaAtmoClipBg, _oaAtmoClipLbl, _mc.OrbitAtmoHandoff, VectorResources.OkFill, VectorResources.Ok);
            VectorResources.SetSegmentedStyle(_oaBfxDimBg, _oaBfxDimLbl, _mc.OrbitBodyFixedDim, VectorResources.OkFill, VectorResources.Ok);
            VectorResources.SetSegmentedStyle(_oaContractBg, _oaContractLbl, _mc.OrbitContractAnimated, VectorResources.OkFill, VectorResources.Ok);

            VectorResources.SetSegmentedStyle(_oaEdgeClickBg, _oaEdgeClickLbl, _mc.OrbitEdgeOnClickFix, VectorResources.AccentFill, VectorResources.Accent);
            VectorResources.SetSegmentedStyle(_oaSmartSnapBg, _oaSmartSnapLbl, _mc.OrbitSmartSnap, VectorResources.AccentFill, VectorResources.Accent);
            VectorResources.SetSegmentedStyle(_oaCalmGizmoBg, _oaCalmGizmoLbl, _mc.OrbitCalmGizmo, VectorResources.OkFill, VectorResources.Ok);
        }

        private void SyncScaleVisuals(float sc)
        {
            int pct = Mathf.RoundToInt(Mathf.Clamp(sc, 0.75f, 1.30f) * 100f);
            if (_scaleSlider != null && Mathf.RoundToInt(_scaleSlider.value) != pct)
                _scaleSlider.SetValueWithoutNotify(pct);
            if (_scaleValLbl != null)
                _scaleValLbl.text = pct + "%";
            if (_scaleFill != null)
            {
                float frac = Mathf.InverseLerp(0.75f, 1.30f, sc);
                if (Mathf.Abs(_scaleFill.ProgressEnd - frac) > 0.002f)
                {
                    _scaleFill.ProgressEnd = frac;
                    _scaleFill.SetVerticesDirty();
                }
            }
            for (int i = 0; i < _scalePresets.Length; i++)
            {
                bool on = Mathf.Abs(sc - _scalePresets[i]) < 0.015f;
                VectorResources.SetSegmentedStyle(_scaleBgs[i], _scaleLbls[i], on, VectorResources.AccentFill, VectorResources.Accent);
            }
        }

        private void SyncOpacitySliderVisual(float op)
        {
            int pct = Mathf.RoundToInt(Mathf.Clamp01(op) * 100f);
            if (_opacitySlider != null && Mathf.RoundToInt(_opacitySlider.value) != pct)
                _opacitySlider.SetValueWithoutNotify(pct);
            if (_opacityValLbl != null)
                _opacityValLbl.text = pct + "%";
            if (_opacityFill != null && Mathf.Abs(_opacityFill.ProgressEnd - op) > 0.002f)
            {
                _opacityFill.ProgressEnd = op;
                _opacityFill.SetVerticesDirty();
            }
        }

        private void BuildAppLauncherPopup(Transform canvasRoot)
        {
            _appsPopup = PopupFrame.Create("AppLauncher", canvasRoot, 278f, 286f, 26f, 22f);

            var title = VectorResources.CreateText("Title", _appsPopup.HeaderRect, "APPS", 9f, VectorResources.Fg, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(title.rectTransform, 10f, 6f, 50f, 14f);

            string[] filters = { "ALL", "MODS", "STOCK" };
            for (int i = 0; i < 3; i++)
            {
                int f = i;
                VectorResources.CreateButton("AF_" + i, _appsPopup.HeaderRect, filters[i], 7f, () =>
                {
                    _appFilter = f;
                    RefreshAppFilters();
                    RebuildAppGrid();
                }, out _appFilterBgs[i], out _appFilterLbls[i]);
                VectorResources.SetTopLeft(_appFilterBgs[i].rectTransform, 64f + i * 48f, 4f, 45f, 18f);
            }

            VectorResources.CreateIconButton("RefApps", _appsPopup.HeaderRect, VectorGlyphType.Refresh, () =>
            {
                _apps.Refresh();
                RebuildAppGrid();
            }, out var rBg);
            VectorResources.SetIconButtonStyle(rBg, null, Color.clear, Color.clear, VectorResources.Fg2);
            VectorResources.SetTopLeft(rBg.rectTransform, 224f, 4f, 22f, 18f);

            _appSearch = VectorResources.CreateInputField("AppSearch", _appsPopup.BodyRect, "", "Filter apps...", 9f,
                TMP_InputField.ContentType.Standard, TextAlignmentOptions.MidlineLeft);
            VectorResources.SetTopLeft(_appSearch.GetComponent<RectTransform>(), 0f, 0f, 262f, 22f);
            _appSearch.onValueChanged.AddListener(_ => RebuildAppGrid());

            var scrollHost = VectorResources.CreateUIObject("AppScrollHost", _appsPopup.BodyRect);
            VectorResources.SetTopLeft(scrollHost.GetComponent<RectTransform>(), 0f, 28f, 262f, 198f);
            PopupFrame.CreateOverlayScrollView(scrollHost.transform, out _appGridContent);

            _appCountLbl = VectorResources.CreateText("AppCnt", _appsPopup.FooterRect, "0 APPS", 8f, VectorResources.FgMuted, TextAlignmentOptions.MidlineLeft);
            VectorResources.SetTopLeft(_appCountLbl.rectTransform, 10f, 3f, 240f, 16f);

            RefreshAppFilters();
        }

        private void SwitchTab(int tab)
        {
            _activeTab = Mathf.Clamp(tab, 0, 1);
            for (int i = 0; i < 2; i++)
            {
                bool on = i == _activeTab;
                _tabPanes[i].SetActive(on);
                VectorResources.SetSegmentedStyle(_tabBgs[i], _tabLbls[i], on, VectorResources.AccentFill, VectorResources.Accent);
            }
            RefreshSettingsUI();
        }

        private void ToggleStockFlag(int idx)
        {
            switch (idx)
            {
                case 0: _cfg.HideStockNavBall = !_cfg.HideStockNavBall; break;
                case 1: _cfg.HideStockAltimeter = !_cfg.HideStockAltimeter; break;
                case 2: _cfg.HideStockStaging = !_cfg.HideStockStaging; break;
                case 3: _cfg.HideStockTimeWarp = !_cfg.HideStockTimeWarp; break;
                case 4: _cfg.HideStockCrewPortraits = !_cfg.HideStockCrewPortraits; break;
                case 5: _cfg.HideStockAppLauncher = !_cfg.HideStockAppLauncher; break;
                case 6: _cfg.HideMechJebMenu = !_cfg.HideMechJebMenu; break;
                case 7: _cfg.HideKerHud = !_cfg.HideKerHud; break;
                case 8: _cfg.HideBetterTimeWarp = !_cfg.HideBetterTimeWarp; break;
                case 9: _cfg.HideFmrsUi = !_cfg.HideFmrsUi; break;
                case 10: _cfg.HideTrajectoriesUi = !_cfg.HideTrajectoriesUi; break;
                case 11: _cfg.HideTwpUi = !_cfg.HideTwpUi; break;
                case 12: _cfg.HideMoarConicsUi = !_cfg.HideMoarConicsUi; break;
            }
            _stock.Apply(_cfg, _mj, _fmrs, _trj, _far, _twp, _mc);
            RefreshSettingsUI();
        }

        public void RefreshSettingsUI()
        {
            HudSceneProfile prof = _getProfile();
            bool isTrack = prof == HudSceneProfile.TrackingStation;
            _deckProfLbl.text = isTrack ? "4-CORNER DECK · TRACKING STATION" : "4-CORNER DECK · FLIGHT & MAP";

            for (int i = 0; i < _panelIds.Length; i++)
            {
                string id = _panelIds[i];
                HudSceneProfile mainProf = isTrack ? HudSceneProfile.TrackingStation : HudSceneProfile.Flight;
                bool vis = _cfg.IsPanelVisible(mainProf, id);
                VectorResources.SetButtonStyle(_fltVisBgs[i], _fltVisLbls[i],
                    vis ? VectorResources.OkFill : VectorResources.Surface1, Color.clear,
                    vis ? VectorResources.Ok : VectorResources.FgMuted);

                _mapVisBgs[i].gameObject.SetActive(!isTrack);
                if (!isTrack)
                {
                    bool mapVis = _cfg.IsPanelVisible(HudSceneProfile.MapView, id);
                    VectorResources.SetButtonStyle(_mapVisBgs[i], _mapVisLbls[i],
                        mapVis ? VectorResources.AccentFill : VectorResources.WellBg, Color.clear,
                        mapVis ? VectorResources.Accent : VectorResources.FgDim);
                }
            }

            bool[] stockFlags =
            {
                _cfg.HideStockNavBall, _cfg.HideStockAltimeter, _cfg.HideStockStaging,
                _cfg.HideStockTimeWarp, _cfg.HideStockCrewPortraits, _cfg.HideStockAppLauncher,
                _cfg.HideMechJebMenu, _cfg.HideKerHud, _cfg.HideBetterTimeWarp, _cfg.HideFmrsUi,
                _cfg.HideTrajectoriesUi, _cfg.HideTwpUi, _cfg.HideMoarConicsUi
            };
            for (int i = 0; i < 13; i++)
            {
                bool on = stockFlags[i];
                VectorResources.SetButtonStyle(_stockBgs[i], _stockLbls[i],
                    on ? VectorResources.AmberFill : VectorResources.Surface1, Color.clear,
                    on ? VectorResources.Amber : VectorResources.FgMuted);
            }

            SyncScaleVisuals(_cfg.MasterScale);
            SyncOpacitySliderVisual(_cfg.BoxOpacity);

            for (int i = 0; i < _marginPresets.Length; i++)
            {
                bool mOn = Mathf.Abs(_cfg.CornerMargin - _marginPresets[i]) < 1.5f;
                VectorResources.SetSegmentedStyle(_marginBgs[i], _marginLbls[i], mOn, VectorResources.AccentFill, VectorResources.Accent);
            }

            for (int i = 0; i < _gapPresets.Length; i++)
            {
                bool gOn = Mathf.Abs(_cfg.ModuleGap - _gapPresets[i]) < 0.75f;
                VectorResources.SetSegmentedStyle(_gapBgs[i], _gapLbls[i], gOn, VectorResources.AccentFill, VectorResources.Accent);
            }

            for (int i = 0; i < 3; i++)
            {
                bool tOn = (int)_cfg.NavTheme == i;
                VectorResources.SetSegmentedStyle(_themeBgs[i], _themeLbls[i], tOn, VectorResources.AccentFill, VectorResources.Accent);

                bool sOn = (int)_cfg.StagingMode == i;
                VectorResources.SetSegmentedStyle(_stgModeBgs[i], _stgModeLbls[i], sOn, VectorResources.AccentFill, VectorResources.Accent);
            }

            bool isAuto = _cfg.AltitudeFormat == AltitudeFormatMode.AutoMetric;
            VectorResources.SetSegmentedStyle(_fmtAutoBg, _fmtAutoLbl, isAuto, VectorResources.AccentFill, VectorResources.Accent);
            VectorResources.SetSegmentedStyle(_fmtKspBg, _fmtKspLbl, !isAuto, VectorResources.AccentFill, VectorResources.Accent);

            bool useSas = _cfg.UseStockSasForGuidance;
            VectorResources.SetSegmentedStyle(_guidMjBg, _guidMjLbl, !useSas, VectorResources.AccentFill, VectorResources.Accent);
            VectorResources.SetSegmentedStyle(_guidSasBg, _guidSasLbl, useSas, VectorResources.OkFill, VectorResources.Ok);

            VectorResources.SetSegmentedStyle(_profOffBg, _profOffLbl, !_cfg.ShowProfiler);
            VectorResources.SetSegmentedStyle(_profOnBg, _profOnLbl, _cfg.ShowProfiler, VectorResources.OkFill, VectorResources.Ok);

            if (_mc != null && _mc.IsInstalled && _mcBurstBg != null)
            {
                bool on = _mc.MasterEnabled;
                _mcBurstLbl.text = on ? "SOLVER: ON" : "SOLVER: OFF";
                VectorResources.SetSegmentedStyle(_mcBurstBg, _mcBurstLbl, on, VectorResources.OkFill, VectorResources.Ok);

                int soi = _mc.SoiSolverMode;
                _mcSoiLbl.text = soi == 1 ? "SOI: BSP" : (soi == 2 ? "SOI: CONIC" : "SOI: AUTO");
                VectorResources.SetSegmentedStyle(_mcSoiBg, _mcSoiLbl, true, VectorResources.AccentFill, VectorResources.Accent);

                bool mjSync = _mc.SyncMechJebIgnitionTiming;
                _mcMjSyncLbl.text = _mc.IsMechJebIgnitionSynced ? "MJ SYNC: ON" : (mjSync ? "MJ SYNC: WAIT" : "MJ SYNC: OFF");
                VectorResources.SetSegmentedStyle(_mcMjSyncBg, _mcMjSyncLbl, _mc.IsMechJebIgnitionSynced, VectorResources.OkFill, VectorResources.Ok);

                if (_mc.HasOrbitOverhaulApi && _orbEnBg != null)
                {
                    bool vecOn = _mc.EnableVectorOrbitLines;
                    _orbEnLbl.text = vecOn ? "VECTOR" : "STOCK";
                    VectorResources.SetSegmentedStyle(_orbEnBg, _orbEnLbl, vecOn, VectorResources.OkFill, VectorResources.Ok);

                    int th = _mc.OrbitTheme;
                    _orbThemeLbl.text = th == 1 ? "STOCK+" : (th == 2 ? "HI-CON" : "TACTICAL");
                    VectorResources.SetSegmentedStyle(_orbThemeBg, _orbThemeLbl, vecOn, VectorResources.AccentFill, VectorResources.Accent);

                    int st = _mc.ManeuverLineStyle;
                    _orbStyleLbl.text = st == 1 ? "DOTTED" : (st == 2 ? "SOLID" : "DASHED");
                    VectorResources.SetSegmentedStyle(_orbStyleBg, _orbStyleLbl, vecOn, VectorResources.AccentFill, VectorResources.Accent);

                    bool advOpen = _orbitAdvPopup != null && _orbitAdvPopup.IsOpen;
                    VectorResources.SetSegmentedStyle(_orbAdvBg, _orbAdvLbl, advOpen, VectorResources.AccentFill, VectorResources.Accent);
                }
            }

            int unread = _apps.GetUnreadMessageCount();
            _appsBtnLbl.text = unread > 0 ? $"APPS ({unread})" : "APPS";
        }

        private void RefreshAppFilters()
        {
            for (int i = 0; i < 3; i++)
                VectorResources.SetSegmentedStyle(_appFilterBgs[i], _appFilterLbls[i], i == _appFilter, VectorResources.AccentFill, VectorResources.Accent);
        }

        private void RebuildAppGrid()
        {
            for (int i = _appGridContent.childCount - 1; i >= 0; i--)
                UnityEngine.Object.Destroy(_appGridContent.GetChild(i).gameObject);

            string q = (_appSearch.text ?? string.Empty).Trim();
            var filtered = new List<AppLauncherEntry>();
            var all = _apps.Entries;

            for (int i = 0; i < all.Count; i++)
            {
                var e = all[i];
                if (_appFilter == 1 && !e.IsMod) continue;
                if (_appFilter == 2 && e.IsMod) continue;
                if (q.Length > 0 && e.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0
                                 && e.Code.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue;
                filtered.Add(e);
            }

            int activeCount = 0;
            for (int i = 0; i < filtered.Count; i += 3)
            {
                var rowGo = VectorResources.CreateUIObject("AppRow_" + i, _appGridContent);
                var le = rowGo.AddComponent<LayoutElement>();
                le.preferredHeight = 50f;

                for (int c = 0; c < 3 && (i + c) < filtered.Count; c++)
                {
                    AppLauncherEntry entry = filtered[i + c];
                    bool act = entry.IsActive;
                    if (act) activeCount++;

                    VectorResources.CreateButton("Tile_" + entry.Id, rowGo.transform, "", 8f, () =>
                    {
                        entry.Toggle();
                        RebuildAppGrid();
                    }, out var bg, out _);

                    VectorResources.SetButtonStyle(bg, null,
                        act ? VectorResources.AccentFill : VectorResources.Surface1, Color.clear, Color.clear);
                    VectorResources.SetTopLeft(bg.rectTransform, c * 85f, 0f, 82f, 48f);

                    if (entry.IconTexture != null)
                    {
                        var iconGo = VectorResources.CreateUIObject("Icon", bg.transform);
                        var raw = iconGo.AddComponent<RawImage>();
                        raw.texture = entry.IconTexture;
                        raw.uvRect = entry.IconUvRect;
                        raw.color = act ? Color.white : new Color(0.92f, 0.94f, 0.98f, 0.92f);
                        raw.raycastTarget = false;
                        VectorResources.SetTopLeft(raw.rectTransform, 29f, 5f, 24f, 24f);
                    }
                    else if (entry.FallbackSprite != null)
                    {
                        var iconGo = VectorResources.CreateUIObject("IconSp", bg.transform);
                        var img = iconGo.AddComponent<Image>();
                        img.sprite = entry.FallbackSprite;
                        img.preserveAspect = true;
                        img.color = act ? Color.white : new Color(0.92f, 0.94f, 0.98f, 0.92f);
                        img.raycastTarget = false;
                        VectorResources.SetTopLeft(img.rectTransform, 29f, 5f, 24f, 24f);
                    }
                    else
                    {
                        var codeLbl = VectorResources.CreateText("Code", bg.transform, entry.Code, 9.5f,
                            act ? VectorResources.Accent : VectorResources.Fg, TextAlignmentOptions.Center, FontStyles.Bold);
                        VectorResources.SetTopLeft(codeLbl.rectTransform, 3f, 7f, 76f, 20f);
                    }

                    var nameLbl = VectorResources.CreateText("Name", bg.transform, entry.Name, 7.2f,
                        act ? VectorResources.Accent : VectorResources.Fg2, TextAlignmentOptions.Center, FontStyles.Normal, true);
                    VectorResources.SetTopLeft(nameLbl.rectTransform, 3f, 31f, 76f, 15f);
                }
            }

            _appCountLbl.text = $"{activeCount} ACTIVE · {filtered.Count} SHOWN";
        }

        private sealed class SliderReleaseProxy : MonoBehaviour, IPointerUpHandler
        {
            public Action OnReleased;
            public void OnPointerUp(PointerEventData eventData) => OnReleased?.Invoke();
        }
    }
}
