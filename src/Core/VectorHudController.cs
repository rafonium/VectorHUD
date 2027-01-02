using System;
using System.Diagnostics;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using VectorHUD.Integrations;
using VectorHUD.Rendering;
using VectorHUD.Widgets;
using VectorHUD.Windowing;
using Debug = UnityEngine.Debug;

namespace VectorHUD.Core
{
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    public sealed class VectorHudFlightAddon : VectorHudController
    {
        protected override bool IsTrackingStationScene => false;
    }

    [KSPAddon(KSPAddon.Startup.TrackingStation, false)]
    public sealed class VectorHudTrackingAddon : VectorHudController
    {
        protected override bool IsTrackingStationScene => true;
    }

    /// <summary>
    /// Master lifecycle controller for VectorHUD v2 — Fixed 4-Corner Open-Center Flight Deck:
    /// - Top-Left:     TIME & MISSION (280x54) + Contextual FLIGHT DIRECTOR (280 px, 0 px in Orbit)
    /// - Top-Right:    FLIGHT DATA (148x192)   + SHIP & CREW (148 px, dynamic height, zero-overlap dual-open drawers)
    /// - Bottom-Left:  NAV & CONTROL (372x296) + Adaptive STAGING SMART PILL (left edge above NavBall)
    /// - Bottom-Right: MANEUVER & ΔV (148x112 -> 322x112 leftward on active node)
    /// - Tier-3 Popups: Unified FMC (FlightComputerPopup), Staging Manager, Telemetry Customizer,
    ///                  Settings & Mod Apps (Alt+F8), Shortcut & Macro Studio (Alt+`).
    /// </summary>
    public abstract class VectorHudController : MonoBehaviour
    {
        protected abstract bool IsTrackingStationScene { get; }

        private VectorHudSettings _cfg;
        private StockHudManager _stock;
        private MechJebBridge _mj;
        private MechJebAscentBridge _asc;
        private MechJebManeuverBridge _mnvBridge;
        private TwpBridge _twp;
        private FmrsBridge _fmrs;
        private SystemHeatBridge _sh;
        private VesselSystemsBridge _sys;
        private FarBridge _far;
        private TrajectoriesBridge _trj;
        private MoarConicsBridge _mc;
        private VesselDeltaVProvider _dv;
        private KerBridge _ker;
        private AppLauncherBridge _apps;
        private PlaneModeController _planeMode;

        private GameObject _canvasGo;
        private Canvas _rootCanvas;

        // 4-Corner Deck Panels
        private TimeWarpWidget _tw;
        private FlightDirectorPanel _director;
        private AltimetryWidget _alt;
        private ResourcesWidget _res;
        private NavControlWidget _nav;
        private StagingWidget _stg;
        private ManeuverWidget _mnv;

        // Tier-3 Popups
        private FlightComputerPopup _fmc;
        private CommandPaletteWidget _palette;
        private SettingsAppsWidget _settings;

        // Micro-profiler overlay
        private GameObject _profBadgeGo;
        private TextMeshProUGUI _profBadgeLbl;
        private readonly Stopwatch _sw = new Stopwatch();
        private double _emaMs;
        private long _lastMemBytes;
        private float _nextProfDisplay;

        private HudSceneProfile _profile;
        private bool _initialized;
        private bool _f2Hidden;
        private bool _leavingScene;
        private float _earlySuppressUntil;

        private void Awake()
        {
            try
            {
                _cfg = VectorHudSettings.LoadOrCreate();
                _fmrs = new FmrsBridge();
                if (_cfg.HideFmrsUi) _fmrs.SetStockUiHidden(true);
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[VectorHUD] Early Awake suppression warning: " + ex.Message);
            }
        }

        private void Start()
        {
            try
            {
                if (_cfg == null) _cfg = VectorHudSettings.LoadOrCreate();
                _stock = new StockHudManager();
                _mj = new MechJebBridge();
                _asc = new MechJebAscentBridge(_mj);
                _mnvBridge = new MechJebManeuverBridge(_mj);
                _twp = new TwpBridge();
                if (_fmrs == null) _fmrs = new FmrsBridge();
                _sh = new SystemHeatBridge();
                _sys = new VesselSystemsBridge();
                _far = new FarBridge();
                _trj = new TrajectoriesBridge();
                _mc = new MoarConicsBridge();
                _dv = new VesselDeltaVProvider(_mj);
                _mc.BindDeltaVProvider(_dv);
                _ker = new KerBridge(_sh, _far, _trj, _mc, _dv);
                _apps = new AppLauncherBridge();

                _earlySuppressUntil = Time.unscaledTime + 5.0f;

                _profile = IsTrackingStationScene
                    ? HudSceneProfile.TrackingStation
                    : (MapView.MapIsEnabled ? HudSceneProfile.MapView : HudSceneProfile.Flight);

                BuildRootCanvas();
                BuildFlightDeck();
                RegisterCommands();
                BindActiveVessel(FlightGlobals.ActiveVessel);
                ApplyScale(_cfg.MasterScale);
                ApplyBoxOpacity(_cfg.BoxOpacity);
                ApplySceneVisibility(_profile);
                _stock.Apply(_cfg, _mj, _fmrs, _trj, _far, _twp, _mc);

                GameEvents.onHideUI.Add(OnHideUI);
                GameEvents.onShowUI.Add(OnShowUI);
                GameEvents.OnMapEntered.Add(OnMapEntered);
                GameEvents.OnMapExited.Add(OnMapExited);
                GameEvents.onVesselChange.Add(OnVesselChanged);
                GameEvents.onVesselWasModified.Add(OnVesselModified);
                GameEvents.onStageActivate.Add(OnStageActivated);
                GameEvents.onFlightReady.Add(OnFlightReady);
                GameEvents.onGameSceneLoadRequested.Add(OnSceneLoadRequested);
                _initialized = true;

                Debug.Log($"[VectorHUD v2 4-Corner] Initialized ({_profile}) | MJ2={_mj.IsMechJebInstalled} TWP={_twp.IsInstalled} APG={_asc.IsApGuardInstalled} KER={_ker.IsKerInstalled} SH={_sh.IsSystemHeatInstalled} FMRS={_fmrs.IsInstalled} FAR={_far.IsInstalled} TRJ={_trj.BackendDisplayName} MC={(_mc.IsInstalled ? (_mc.AllKernelsBurstActive ? "AVX2" : "FALLBACK") : "OFF")}");
            }
            catch (Exception ex)
            {
                _initialized = false;
                Debug.LogError("[VectorHUD] Failed to initialize: " + ex);
                try { _stock?.RestoreAll(_mj, _fmrs, _trj, _far, _mc); } catch { }
                if (_canvasGo != null)
                {
                    Destroy(_canvasGo);
                    _canvasGo = null;
                }
            }
        }

        private void BuildRootCanvas()
        {
            _canvasGo = new GameObject("VectorHUD_RootCanvas");
            _canvasGo.layer = 5;
            _rootCanvas = _canvasGo.AddComponent<Canvas>();
            _rootCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _rootCanvas.sortingOrder = 50;

            var scaler = _canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
            scaler.scaleFactor = 1f;

            _canvasGo.AddComponent<GraphicRaycaster>();
        }

        private void BuildFlightDeck()
        {
            Transform root = _canvasGo.transform;

            // Tier-3 Unified Flight Management Computer (FMC)
            _fmc = new FlightComputerPopup(
                root, _cfg, IsTrackingStationScene,
                _asc, _fmrs, _mnvBridge, _twp, _trj, _far, _dv, _mc);

            // Top-Left Upper: TIME & MISSION
            _tw = new TimeWarpWidget(root, _trj);

            // Top-Right Upper: FLIGHT DATA
            _alt = new AltimetryWidget(root, _cfg, _ker, _far, _trj);
            _alt.Frame.OnCoreSizeChanged += _ => LayoutCornerStacks();
            _tw.Frame.OnCoreSizeChanged += _ => LayoutCornerStacks();

            if (!IsTrackingStationScene)
            {
                _planeMode = new PlaneModeController();

                // Bottom-Left Primary: NAV & CONTROL
                _nav = new NavControlWidget(
                    root, _mj, _asc, _trj, _cfg, _planeMode,
                    isReentryUiOpen: () => (_fmc != null && _fmc.IsReentryTabOpen) || (_director != null && _director.IsEntryMonitorOpen));
                _nav.Frame.OnCoreSizeChanged += _ => LayoutCornerStacks();

                // Wire FMC Reentry tab to NavControl controllers
                if (_fmc.Reentry != null)
                {
                    _fmc.Reentry.BindTrjGuidance(
                        () => _nav.IsTrjGuidActive,
                        () => _nav.CanUseTrjGuid,
                        () => _nav.ToggleTrjGuidance(),
                        () => _nav.BankController,
                        () => _nav.SyncBankConfigToSolver(),
                        () => _nav.RequestManualRollFlip(),
                        tab => _fmc.OpenPlannerTabIndex(tab),
                        () => _nav.IsTrjGuidArmed,
                        () => _nav.ArmAutoTrjGuidance(),
                        () => _nav.TaemController,
                        () => _planeMode,
                        () => _nav.StarshipController,
                        () => _nav.RcsSupervisor);
                    _nav.OnTrjGuidChanged += () => _fmc.Reentry.RefreshGuidFooterButton();
                }
                _nav.SyncBankConfigToSolver();

                // Top-Left Lower (Contextual, 0px in Orbit): FLIGHT DIRECTOR
                _director = new FlightDirectorPanel(
                    root, _cfg, _asc, _fmrs, _trj, _far, _ker, _nav, _planeMode,
                    onOpenLaunchFmc: () => _fmc.Open(FmcTab.Launch),
                    onOpenReentryFmc: () => _fmc.Open(FmcTab.Reentry));

                // Bottom-Left Upper (Adaptive Smart Pill): STAGING
                _stg = new StagingWidget(root, _cfg, _fmrs, _dv, _asc);

                // Bottom-Right: MANEUVER & ΔV (with direct contextual jumps into FMC Reentry / Target / Burn)
                _mnv = new ManeuverWidget(
                    root, _mj, _mnvBridge, () => _fmc.Open(FmcTab.Orbit), _trj, _mc, _dv,
                    onOpenReentry: () => _fmc.Open(FmcTab.Reentry),
                    onOpenTargetRoute: () => _fmc.OpenTargetMode(TargetRoutePane.ModeRoute),
                    onOpenExecBurn: () => _fmc.OpenExecBurn());

                // Wire FMC Planner cross-tab jumps (TWP -> LAUNCH LAN, Node Tune, Entry)
                _fmc.Planner.BindIntegrations(
                    (inc, lan) => _fmc.Launch?.ApplyTransferWindowTarget(inc, lan),
                    idx => _mnv?.SelectTuneNode(idx),
                    () => _fmc.OpenReentrySubTab(0));

                // Top-Right Lower: SHIP & CREW (unified Resources + Comms + SystemHeat + Crew; expands downward at 148 px width)
                _res = new ResourcesWidget(root, _cfg, _sh, _sys);

                // Tier-3 Shortcut & Macro Studio (Alt+`)
                _palette = new CommandPaletteWidget(root, _cfg, _mj);
            }

            // Tier-3 Control Center (Alt+F8) + Mod App Launcher
            _settings = new SettingsAppsWidget(
                root, _cfg, _stock, _mj, _fmrs, _trj, _far, _twp, _apps,
                () => _profile,
                ResetDeckDefaults,
                ApplyStyleAndVisibility,
                ApplyScale,
                ApplyBoxOpacity,
                _mc,
                _palette != null ? (Action)(() => _palette.TogglePalette()) : null);
            _fmc.BindSettingsCallback(() => _settings.ToggleSettings());

            _tw.BindActions(
                onOpenFmc: () => _fmc.ToggleSmart(FlightGlobals.ActiveVessel),
                onOpenSettings: () => _settings.ToggleSettings(),
                isFmcHighlighted: () => _fmc.IsOpen || (_asc != null && _asc.IsEngaged) || (_nav != null && _nav.IsTrjGuidActive));

            // Micro-profiler badge (bottom-center unobtrusive strip, hidden unless ShowProfiler == true)
            var profBg = VectorResources.CreatePanel("ProfilerBadge", root, VectorResources.PanelBg, Color.clear, 0f);
            var prt = profBg.rectTransform;
            prt.anchorMin = new Vector2(0.5f, 0f);
            prt.anchorMax = new Vector2(0.5f, 0f);
            prt.pivot = new Vector2(0.5f, 0f);
            prt.anchoredPosition = new Vector2(0f, 8f);
            prt.sizeDelta = new Vector2(_mc != null && _mc.IsInstalled ? 206f : 142f, 18f);
            _profBadgeLbl = VectorResources.CreateText("PT", profBg.transform, "0.00ms · 0 B", 8f, VectorResources.Ok, TextAlignmentOptions.Center, FontStyles.Bold);
            VectorResources.Stretch(_profBadgeLbl.rectTransform);
            _profBadgeGo = profBg.gameObject;
            _profBadgeGo.SetActive(_cfg.ShowProfiler);
        }

        /// <summary>
        /// Aligns all 4 screen corners pixel-perfectly using native corner anchors &amp; pivots.
        /// Changing UI Scale, Corner Margin, Module Gap (including 0 px flush docking), or visibility
        /// automatically maintains exact corner-stack alignment.
        /// </summary>
        private void LayoutCornerStacks()
        {
            float m = _cfg != null ? _cfg.CornerMargin : VectorResources.CornerMargin;
            float sc = _cfg != null ? _cfg.MasterScale : 1f;
            float gap = (_cfg != null ? _cfg.ModuleGap : VectorResources.StackGap) * sc;
            bool snapY = gap > 0.001f;

            // 1. TOP-LEFT STACK: TIME & MISSION -> FLIGHT DIRECTOR
            if (_tw != null)
                _tw.Frame.SetCornerOffset(m, m);
            if (_director != null)
            {
                bool twVis = _tw != null && _tw.Frame.gameObject.activeSelf;
                float dirY = twVis ? (m + _tw.Frame.CoreHeight * sc + gap) : m;
                _director.Frame.SetCornerOffset(m, dirY, snapY || !twVis);
            }

            // 2. TOP-RIGHT STACK: FLIGHT DATA -> SHIP & CREW
            if (_alt != null)
                _alt.Frame.SetCornerOffset(m, m);
            if (_res != null)
            {
                bool altVis = _alt != null && _alt.Frame.gameObject.activeSelf;
                float resY = altVis ? (m + _alt.Frame.CoreHeight * sc + gap) : m;
                _res.Frame.SetCornerOffset(m, resY, snapY || !altVis);
            }

            // 3. BOTTOM-LEFT STACK: NAV & CONTROL -> STAGING (grows upward cleanly above NavBall!)
            if (_nav != null)
                _nav.Frame.SetCornerOffset(m, m);
            if (_stg != null)
            {
                bool navVis = _nav != null && _nav.Frame.gameObject.activeSelf;
                float stgY = navVis ? (m + _nav.Frame.CoreHeight * sc + gap) : m;
                _stg.Frame.SetCornerOffset(m, stgY, snapY || !navVis);
            }

            // 4. BOTTOM-RIGHT: MANEUVER & ΔV (expands leftward automatically via BottomRight pivot!)
            if (_mnv != null)
                _mnv.Frame.SetCornerOffset(m, m);
        }

        private void RegisterCommands()
        {
            if (_palette == null) return;

            _palette.RegisterBuiltIn("hud.edit", "Settings & Deck Control (Alt+F8)", "hud", () => _settings.ToggleSettings());
            _palette.RegisterBuiltIn("hud.palette", "Shortcut & Macro Studio (Alt+`)", "hud", () => _palette.TogglePalette());
            _palette.RegisterBuiltIn("hud.fmc", "Flight Computer (FMC Smart Tab)", "hud", () => _fmc?.ToggleSmart(FlightGlobals.ActiveVessel), () => _fmc != null && _fmc.IsOpen);
            _palette.RegisterBuiltIn("hud.map", "View: Toggle Map View", "hud", () => { if (MapView.MapIsEnabled) MapView.ExitMapView(); else MapView.EnterMapView(); }, () => MapView.MapIsEnabled);
            _palette.RegisterBuiltIn("hud.apps", "Mod App Launcher", "hud", () => _settings.ToggleApps());
            _palette.RegisterBuiltIn("hud.planner", "FMC: Orbit Maneuver Planner", "hud", () => _fmc?.Toggle(FmcTab.Orbit), () => _fmc != null && _fmc.IsOpen && _fmc.ActiveTab == FmcTab.Orbit);
            _palette.RegisterBuiltIn("hud.transfer", "FMC: Transfer Window Planner (TWP)", "hud", () => _fmc?.Toggle(FmcTab.Transfer), () => _twp != null && (_twp.PhaseOverlayOn || _twp.EjectOverlayOn || _twp.OrbitOverlayOn));
            _palette.RegisterBuiltIn("hud.launch", "FMC: Launch Guidance", "hud", () => _fmc?.Toggle(FmcTab.Launch), () => _asc != null && _asc.IsEngaged);

            // Vessel Hardware & Systems 1-Click Commands
            _palette.RegisterBuiltIn("sys.solar", "Systems: Toggle Solar Panels", "sys", () => _sys?.ToggleSolars(), () => _sys != null && _sys.SolarsExtended);
            _palette.RegisterBuiltIn("sys.rad", "Systems: Toggle Radiators", "sys", () => _sh?.ToggleRadiators(), () => _sh != null && _sh.RadiatorsActive);
            _palette.RegisterBuiltIn("sys.cryo", "Systems: Toggle Cryo Cooling", "sys", () => _sys?.ToggleCryoCooling(), () => _sys != null && _sys.CryoCoolingOn);
            _palette.RegisterBuiltIn("sys.cell", "Systems: Toggle Fuel Cells", "sys", () => _sys?.ToggleFuelCells(), () => _sys != null && _sys.FuelCellsActive);
            _palette.RegisterBuiltIn("sys.rx", "Systems: Toggle Reactors / SCRAM", "sys", () => _sh?.ToggleReactors(), () => _sh != null && _sh.ReactorsActive);
            _palette.RegisterBuiltIn("sys.ant", "Systems: Toggle Antennas", "sys", () => _sys?.ToggleAntennas(), () => _sys != null && _sys.AntennasExtended);

            // Stock Action Groups & Flight Toggles
            RegisterActionGroupCmd("sys.sas", "Vessel: Toggle SAS", KSPActionGroup.SAS);
            RegisterActionGroupCmd("sys.rcs", "Vessel: Toggle RCS", KSPActionGroup.RCS);
            RegisterActionGroupCmd("sys.gear", "Vessel: Toggle Landing Gear", KSPActionGroup.Gear);
            RegisterActionGroupCmd("sys.lights", "Vessel: Toggle Lights", KSPActionGroup.Light);
            RegisterActionGroupCmd("sys.brakes", "Vessel: Toggle Brakes", KSPActionGroup.Brakes);
            _palette.RegisterBuiltIn("sys.planemode", "Controls: Toggle Plane Mode (A/D Roll, Q/E Yaw)", "sys",
                () => _planeMode?.Toggle(true),
                () => _planeMode != null && _planeMode.IsEnabled);
            RegisterActionGroupCmd("sys.abort", "Vessel: ABORT", KSPActionGroup.Abort);
            _palette.RegisterBuiltIn("sys.stage", "Vessel: Fire Next Stage", "sys", () =>
            {
                if (!InputLockManager.IsLocked(ControlTypes.STAGING)) KSP.UI.Screens.StageManager.ActivateNextStage();
            });
            _palette.RegisterBuiltIn("sys.stagelock", "Vessel: Toggle Staging Lock (Alt+L)", "sys",
                () => _stg?.ToggleStagingLock(),
                () => StagingWidget.IsStagingLocked());
            _palette.RegisterBuiltIn("hud.staging.toggle", "Staging: Expand / Collapse", "hud", () => _stg?.ToggleExpanded());
            _palette.RegisterBuiltIn("hud.staging.mgr", "Staging: Open Manager", "hud", () => _stg?.OpenManager());
            KSPActionGroup[] customs =
            {
                KSPActionGroup.Custom01, KSPActionGroup.Custom02, KSPActionGroup.Custom03, KSPActionGroup.Custom04, KSPActionGroup.Custom05,
                KSPActionGroup.Custom06, KSPActionGroup.Custom07, KSPActionGroup.Custom08, KSPActionGroup.Custom09, KSPActionGroup.Custom10
            };
            for (int ag = 0; ag < customs.Length; ag++)
                RegisterActionGroupCmd("sys.ag" + (ag + 1), "Action Group " + (ag + 1), customs[ag]);

            // Time Warp Quick Controls
            _palette.RegisterBuiltIn("sys.warp1x", "Warp: Kill Time Warp (1x)", "sys", () => { if (TimeWarp.fetch != null) TimeWarp.SetRate(0, false); });
            _palette.RegisterBuiltIn("sys.warpap", "Warp: To Apoapsis (AP)", "sys", () =>
            {
                Vessel v = FlightGlobals.ActiveVessel;
                if (TimeWarp.fetch != null && v?.orbit != null && v.orbit.eccentricity < 1.0 && v.orbit.timeToAp > 10.0)
                    TimeWarp.fetch.WarpTo(Planetarium.GetUniversalTime() + v.orbit.timeToAp - 15.0);
            });
            _palette.RegisterBuiltIn("sys.warppe", "Warp: To Periapsis (PE)", "sys", () =>
            {
                Vessel v = FlightGlobals.ActiveVessel;
                if (TimeWarp.fetch != null && v?.orbit != null && v.orbit.eccentricity < 1.0 && v.orbit.timeToPe > 10.0)
                    TimeWarp.fetch.WarpTo(Planetarium.GetUniversalTime() + v.orbit.timeToPe - 15.0);
            });
            _palette.RegisterBuiltIn("sys.warpnode", "Warp: To Next Maneuver Node", "sys", () =>
            {
                Vessel v = FlightGlobals.ActiveVessel;
                var nodes = v?.patchedConicSolver?.maneuverNodes;
                if (TimeWarp.fetch != null && nodes != null && nodes.Count > 0 && nodes[0] != null)
                {
                    double ut = nodes[0].UT - 60.0;
                    if (ut > Planetarium.GetUniversalTime() + 5.0) TimeWarp.fetch.WarpTo(ut);
                }
            });
            _palette.RegisterBuiltIn("sys.pause", "Game: Toggle Pause", "sys", () => { if (HighLogic.LoadedSceneIsFlight) FlightDriver.SetPause(!FlightDriver.Pause); }, () => FlightDriver.Pause);
            _palette.RegisterBuiltIn("act.launch.engage", "Launch: Engage / Disengage", "act", () => _asc?.ToggleEngage(FlightGlobals.ActiveVessel), () => _asc != null && _asc.IsEngaged);
            _palette.RegisterBuiltIn("act.execnode", "Execute Next Node", "act", () => _mnv?.ToggleExecNode(), () => _mj.IsNodeExecuting());
            _palette.RegisterBuiltIn("act.execall", "Execute All Nodes", "act", () => _mnv?.ExecuteAllNodes(), () => _mj.IsNodeExecuting());

            if (_mc != null && _mc.IsInstalled)
            {
                _palette.RegisterBuiltIn("mc.burst", "FMC: Burn Analysis & Optimizer", "hud", () => _fmc?.ToggleBurst(3), () => _fmc != null && _fmc.IsOpen && _fmc.ActiveTab == FmcTab.Queue);
                _palette.RegisterBuiltIn("mc.optimize", "Target: Mission Route & Auto-Tune", "hud", () => _fmc?.ToggleBurst(0));
                _palette.RegisterBuiltIn("mc.scan", "Target: Multi-Orbit Phasing Scan", "hud", () => _fmc?.ToggleBurst(1));
                _palette.RegisterBuiltIn("mc.lambert", "Target: Live 60FPS Lambert Preview", "hud", () => _fmc?.ToggleBurst(2));
                _palette.RegisterBuiltIn("mc.finite", "Exec: Finite Burn & Pe-Kicks", "hud", () => _fmc?.ToggleBurst(3), () => _mc.GhostMode != 2);
                _palette.RegisterBuiltIn("mc.perf", "Settings: Orbit Solver & Profiler", "hud", () => _fmc?.ToggleBurst(4), () => _mc.MasterEnabled);
                _palette.RegisterBuiltIn("mc.ghost", "Map: Cycle Burn Ghost (Auto/On/Off)", "act", () => { _mc.GhostMode = (_mc.GhostMode + 1) % 3; _mc.SaveSettings(); }, () => _mc.GhostMode != 2);
                _palette.RegisterBuiltIn("mc.undo", "Maneuver: Undo Last Edit", "act", () => _mc.PerformUndo(), () => _mc.CanUndo);
                _palette.RegisterBuiltIn("mc.redo", "Maneuver: Redo Edit", "act", () => _mc.PerformRedo(), () => _mc.CanRedo);
                _palette.RegisterBuiltIn("mc.patches.up", "Conics: Increase Patch Limit", "act", () =>
                {
                    Vessel v = FlightGlobals.ActiveVessel;
                    if (v != null) _mc.SetPatchLimit(v, Math.Min(20, _mc.GetPatchLimit(v) + 1));
                });
                _palette.RegisterBuiltIn("mc.patches.dn", "Conics: Decrease Patch Limit", "act", () =>
                {
                    Vessel v = FlightGlobals.ActiveVessel;
                    if (v != null) _mc.SetPatchLimit(v, Math.Max(1, _mc.GetPatchLimit(v) - 1));
                });
                if (_mc.HasOrbitOverhaulApi)
                {
                    _palette.RegisterBuiltIn("mc.orbit.toggle", "Map: Toggle Vector Orbit Lines / Stock", "act", () =>
                    {
                        _mc.EnableVectorOrbitLines = !_mc.EnableVectorOrbitLines;
                        _mc.SaveSettings();
                    }, () => _mc.EnableVectorOrbitLines);
                    _palette.RegisterBuiltIn("mc.orbit.style", "Map: Cycle Maneuver Line Style (Dash/Dot/Solid)", "act", () =>
                    {
                        _mc.ManeuverLineStyle = (_mc.ManeuverLineStyle + 1) % 3;
                        _mc.SaveSettings();
                    });
                    _palette.RegisterBuiltIn("mc.orbit.adv", "Settings: Orbit Lines Advanced", "hud", () => _settings?.ToggleOrbitAdvanced());
                }
            }
            if (_trj != null && _trj.IsInstalled)
            {
                _palette.RegisterBuiltIn("hud.reentry", "FMC: Reentry & Trajectories", "hud", () => _fmc?.Toggle(FmcTab.Reentry), () => _trj.DisplayTrajectories);
                _palette.RegisterBuiltIn("trj.guid", "Trajectories: Auto-Track Entry (GUID)", "act", () => _nav?.ToggleTrjGuidance(), () => _nav != null && _nav.IsTrjGuidActive);
                _palette.RegisterBuiltIn("trj.sturn", "Trajectories: Toggle S-Turn Roll Reversal", "act", () =>
                {
                    _cfg.ReentryMode = _cfg.ReentryMode == ReentryGuidMode.BankSTurn ? ReentryGuidMode.Direct : ReentryGuidMode.BankSTurn;
                    _cfg.SaveAll();
                    _nav?.SyncBankConfigToSolver();
                }, () => _cfg.ReentryMode == ReentryGuidMode.BankSTurn);
                _palette.RegisterBuiltIn("trj.flip", "Trajectories: Manual Roll Reversal (FLIP)", "act", () => _nav?.RequestManualRollFlip());
                _palette.RegisterBuiltIn("trj.map", "Trajectories: Toggle Map Overlay", "act", () => _trj.DisplayTrajectories = !_trj.DisplayTrajectories, () => _trj.DisplayTrajectories);
                _palette.RegisterBuiltIn("trj.flight", "Trajectories: Toggle Flight Overlay", "act", () => _trj.DisplayInFlight = !_trj.DisplayInFlight, () => _trj.DisplayInFlight);
                _palette.RegisterBuiltIn("trj.fixed", "Trajectories: Toggle Body-Fixed", "act", () => _trj.BodyFixedMode = !_trj.BodyFixedMode, () => _trj.BodyFixedMode);
                _palette.RegisterBuiltIn("trj.retro", "Trajectories: Retrograde Profile", "act", () => _trj.SetRetrogradeEntry(), () => _trj.IsRetrogradeEntry);
                _palette.RegisterBuiltIn("trj.pro", "Trajectories: Prograde Profile", "act", () => _trj.SetProgradeEntry(), () => _trj.IsProgradeEntry);
                _palette.RegisterBuiltIn("trj.ksc", "Trajectories: Target KSC", "act", () => _trj.SetTargetKSC());
                _palette.RegisterBuiltIn("trj.impact", "Trajectories: Target Impact", "act", () => _trj.SetTargetImpact());
            }
            if (_far != null && _far.IsInstalled)
            {
                _palette.RegisterBuiltIn("far.gui", "FAR: Flight Analysis Window", "hud", () => _far.ToggleFlightGui(), () => _far.IsFlightGuiVisible);
                _palette.RegisterBuiltIn("far.flaps.up", "FAR: Increase Flaps", "act", () => _far.IncreaseFlaps(FlightGlobals.ActiveVessel));
                _palette.RegisterBuiltIn("far.flaps.dn", "FAR: Decrease Flaps", "act", () => _far.DecreaseFlaps(FlightGlobals.ActiveVessel));
                _palette.RegisterBuiltIn("far.spoilers", "FAR: Toggle Spoilers", "act", () => _far.ToggleSpoilers(FlightGlobals.ActiveVessel), () => _far.SpoilersActive);
            }
            if (_fmrs != null && _fmrs.IsInstalled)
            {
                _palette.RegisterBuiltIn("fmrs.panel", "FMRS: Recovery Panel", "hud", () => _stg?.OpenFmrsTab());
                _palette.RegisterBuiltIn("fmrs.arm", "FMRS: Toggle Arm", "act", () => _fmrs.IsArmed = !_fmrs.IsArmed, () => _fmrs.IsArmed);
                _palette.RegisterBuiltIn("fmrs.main", "FMRS: Jump to Main Mission", "act", () => _fmrs.JumpToMain());
            }
            _palette.RegisterBuiltIn("act.killrot", "Kill Rotation / Hold", "act", () =>
            {
                Vessel v = FlightGlobals.ActiveVessel;
                if (v != null) _mj.ApplyGuidance(v, GuidanceCommand.Hold, FlightGlobals.speedDisplayMode, preferStockSas: _cfg.UseStockSasForGuidance);
            });
            _palette.RegisterBuiltIn("act.recover", "Recover Vessel", "act",
                () => AltimetryWidget.TryRecoverActiveVessel(),
                () => AltimetryWidget.CanRecoverVessel(FlightGlobals.ActiveVessel));
            _palette.RegisterBuiltIn("act.ksc", "Return to Space Center (KSC)", "act",
                () => AltimetryWidget.TryReturnToSpaceCenter());
            _palette.RegisterBuiltIn("act.track", "Go to Tracking Station", "act",
                () => AltimetryWidget.TryGoToTrackingStation());

            _palette.RebuildCatalog();
        }

        private void Update()
        {
            if (!_initialized || _canvasGo == null || _leavingScene) return;

            if (_palette != null)
            {
                _palette.UpdateShortcuts();
            }
            else
            {
                bool alt = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
                if (alt && Input.GetKeyDown(KeyCode.F8))
                    _settings?.ToggleSettings();
            }

            _stock?.Enforce(_cfg, _mj, _fmrs, _trj, _far, _twp, _mc);
            if (_trj != null && (_cfg.HideTrajectoriesUi || _cfg.HideStockNavBall))
                _trj.EnforceLegacyUiHidden(_cfg.HideTrajectoriesUi, _cfg.HideStockNavBall);
            if (_fmrs != null && _cfg.HideFmrsUi && Time.unscaledTime < _earlySuppressUntil)
                _fmrs.SetStockUiHidden(true);

            if (!IsTrackingStationScene)
                _planeMode?.SyncBindings(FlightGlobals.ActiveVessel);

            if (_f2Hidden) return;

            _sw.Restart();

            Vessel v = FlightGlobals.ActiveVessel;
            _alt?.UpdateFrame(v, IsTrackingStationScene);
            _tw?.UpdateFrame(v, IsTrackingStationScene);
            _fmc?.UpdateFrame(v);
            _settings?.TickOrbitAdvStats();

            if (!IsTrackingStationScene && v != null)
            {
                _director?.UpdateFrame(v);
                _nav?.UpdateFrame(v);
                _stg?.UpdateFrame(v);
                _mnv?.UpdateFrame(v);
                _mnv?.UpdateMapMicroTagsEveryFrame();
                _res?.UpdateFrame(v);
            }

            _sw.Stop();

            if (_cfg != null && _cfg.ShowProfiler)
            {
                _mc?.SetCollectDetailedTimings(true);
                double ms = _sw.Elapsed.TotalMilliseconds;
                _emaMs = _emaMs <= 0.0001 ? ms : (_emaMs * 0.92 + ms * 0.08);
                if (Time.unscaledTime >= _nextProfDisplay)
                {
                    _nextProfDisplay = Time.unscaledTime + 0.5f;
                    long mem = GC.GetTotalMemory(false);
                    long diff = _lastMemBytes > 0 ? Math.Max(0L, mem - _lastMemBytes) : 0L;
                    _lastMemBytes = mem;
                    string txt = $"{_emaMs:0.00}ms · {diff / 1024.0:0.0}KB";
                    if (_mc != null && _mc.IsInstalled)
                    {
                        var ps = _mc.GetPerfSnapshot();
                        txt += $" · MC {ps.CpBurstUs:0.0}µs";
                    }
                    _profBadgeGo.SetActive(true);
                    _profBadgeLbl.text = txt;
                    _settings?.UpdateProfilerText(txt);
                }
            }
            else if (_profBadgeGo != null && _profBadgeGo.activeSelf)
            {
                _mc?.SetCollectDetailedTimings(false);
                _profBadgeGo.SetActive(false);
            }
        }

        private void ApplySceneVisibility(HudSceneProfile profile)
        {
            _profile = profile;
            _tw?.Frame.SetVisible(_cfg.IsPanelVisible(profile, "timewarp"));
            _alt?.Frame.SetVisible(_cfg.IsPanelVisible(profile, "altimetry"));

            if (!IsTrackingStationScene)
            {
                _director?.SyncProfileVisibility(_cfg.IsPanelVisible(profile, "director"));
                _res?.Frame.SetVisible(_cfg.IsPanelVisible(profile, "resources"));
                _nav?.Frame.SetVisible(_cfg.IsPanelVisible(profile, "nav"));
                _stg?.SyncProfileVisibility(_cfg.IsPanelVisible(profile, "staging"));
                _mnv?.Frame.SetVisible(_cfg.IsPanelVisible(profile, "maneuver"));
            }

            LayoutCornerStacks();
        }

        private void ResetDeckDefaults()
        {
            if (_profile == HudSceneProfile.TrackingStation)
            {
                _cfg.ApplyDefaultVisibility(HudSceneProfile.TrackingStation);
            }
            else
            {
                _cfg.ApplyDefaultVisibility(HudSceneProfile.Flight);
                _cfg.ApplyDefaultVisibility(HudSceneProfile.MapView);
            }
            _cfg.MasterScale = 1.0f;
            _cfg.CornerMargin = VectorResources.CornerMargin;
            _cfg.ModuleGap = VectorResources.StackGap;
            ApplyScale(_cfg.MasterScale);
            ApplySceneVisibility(_profile);
            _cfg.SaveAll();
        }

        private void ApplyScale(float scale) => ApplyScale(scale, null);

        private void ApplyScale(float scale, PopupFrame exceptPopup)
        {
            WidgetFrame.SetAllScale(scale);
            PopupFrame.SetAllScale(scale, exceptPopup);
            LayoutCornerStacks();
        }

        private void ApplyStyleAndVisibility()
        {
            _nav?.SetTheme(_cfg.NavTheme);
            _nav?.OnGuidanceBackendChanged(FlightGlobals.ActiveVessel);
            ApplyScale(_cfg.MasterScale);
            ApplyBoxOpacity(_cfg.BoxOpacity);
            ApplySceneVisibility(_profile);
            _stg?.RefreshModeFromSettings();
            _cfg.SaveAll();
        }

        private void ApplyBoxOpacity(float opacity)
        {
            WidgetFrame.SetAllBoxOpacity(opacity);
            _nav?.SetBoxOpacity(opacity);
        }

        private void RegisterActionGroupCmd(string id, string label, KSPActionGroup group)
        {
            _palette.RegisterBuiltIn(id, label, "sys", () =>
            {
                Vessel v = FlightGlobals.ActiveVessel;
                if (v != null && v.ActionGroups != null) v.ActionGroups.ToggleGroup(group);
            }, () =>
            {
                Vessel v = FlightGlobals.ActiveVessel;
                return v != null && v.ActionGroups != null && v.ActionGroups[group];
            });
        }

        private void BindActiveVessel(Vessel v)
        {
            if (IsTrackingStationScene || v == null) return;
            _mj.BindVessel(v);
            _sh.BindVessel(v);
            _sys?.BindVessel(v);
            _dv?.BindVessel(v);
            _res?.MarkDirty();
            _palette?.RebuildCatalog();
        }

        private void OnHideUI()
        {
            _f2Hidden = true;
            if (_canvasGo != null) _canvasGo.SetActive(false);
        }

        private void OnShowUI()
        {
            _f2Hidden = false;
            if (_canvasGo != null) _canvasGo.SetActive(true);
            _stock?.Apply(_cfg, _mj, _fmrs, _trj, _far, _twp, _mc);
        }

        private void OnMapEntered()
        {
            if (IsTrackingStationScene) return;
            ApplySceneVisibility(HudSceneProfile.MapView);
            _stock?.Apply(_cfg, _mj, _fmrs, _trj, _far, _twp, _mc);
        }

        private void OnMapExited()
        {
            if (IsTrackingStationScene) return;
            ApplySceneVisibility(HudSceneProfile.Flight);
            _stock?.Apply(_cfg, _mj, _fmrs, _trj, _far, _twp, _mc);
        }

        private void OnFlightReady() => _stock?.Apply(_cfg, _mj, _fmrs, _trj, _far, _twp, _mc);

        private void OnVesselChanged(Vessel v)
        {
            BindActiveVessel(v);
            _mc?.InvalidateVesselCaches();
            _stg?.OnVesselChanged();
            _stock?.Apply(_cfg, _mj, _fmrs, _trj, _far, _twp, _mc);
        }

        private void OnVesselModified(Vessel v)
        {
            if (v == FlightGlobals.ActiveVessel)
            {
                _sh?.BindVessel(v);
                _sys?.BindVessel(v);
                _dv?.MarkDirty();
                _mc?.InvalidateVesselCaches();
                _res?.MarkDirty();
            }
        }

        private void OnStageActivated(int stage)
        {
            _dv?.MarkDirty();
            _mc?.InvalidateVesselCaches();
            _stg?.OnStageActivated();
        }

        private void OnSceneLoadRequested(GameScenes nextScene)
        {
            _leavingScene = true;
            try { _mc?.UnbindDeltaVProvider(); } catch { }
            try { _stg?.Cleanup(); } catch { }
            try { _planeMode?.RestoreOriginalBindings(); } catch { }
            try { _twp?.CleanupOverlays(); } catch { }
            try { _cfg?.SaveAll(); } catch { }
            try { _stock?.RestoreAll(_mj, _fmrs, _trj, _far, _mc); } catch { }
        }

        private void OnApplicationQuit()
        {
            try { _planeMode?.RestoreOriginalBindings(); } catch { }
        }

        private void OnDestroy()
        {
            _leavingScene = true;
            GameEvents.onHideUI.Remove(OnHideUI);
            GameEvents.onShowUI.Remove(OnShowUI);
            GameEvents.OnMapEntered.Remove(OnMapEntered);
            GameEvents.OnMapExited.Remove(OnMapExited);
            GameEvents.onVesselChange.Remove(OnVesselChanged);
            GameEvents.onVesselWasModified.Remove(OnVesselModified);
            GameEvents.onStageActivate.Remove(OnStageActivated);
            GameEvents.onFlightReady.Remove(OnFlightReady);
            GameEvents.onGameSceneLoadRequested.Remove(OnSceneLoadRequested);

            try { _mc?.UnbindDeltaVProvider(); } catch { }
            try { _stg?.Cleanup(); } catch { }
            try { _nav?.DisengageTrjGuidance(false); } catch { }
            try { _planeMode?.Dispose(); } catch { }
            try { _twp?.Dispose(); } catch { }
            try { _mnvBridge?.Dispose(); } catch { }
            try { _cfg?.SaveAll(); } catch { }
            try { _stock?.RestoreAll(_mj, _fmrs, _trj, _far, _mc); }
            catch (Exception ex) { Debug.LogWarning("[VectorHUD] Stock restore warning: " + ex.Message); }

            if (_canvasGo != null)
            {
                Destroy(_canvasGo);
                _canvasGo = null;
            }
        }
    }
}
