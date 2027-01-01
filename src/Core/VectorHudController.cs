using System;
using System.Collections.Generic;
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
    /// <summary>
    /// Flight scene bootstrapper for VectorHUD (Flight + Map View profiles).
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    public sealed class VectorHudFlightAddon : VectorHudController
    {
        protected override bool IsTrackingStationScene => false;
    }

    /// <summary>
    /// Tracking Station bootstrapper for VectorHUD (Tracking Station profile: TimeWarp + Altimetry/Orbit).
    /// </summary>
    [KSPAddon(KSPAddon.Startup.TrackingStation, false)]
    public sealed class VectorHudTrackingAddon : VectorHudController
    {
        protected override bool IsTrackingStationScene => true;
    }

    /// <summary>
    /// Master lifecycle controller managing dedicated ScreenSpaceOverlay Canvas, soft-optional mod bridges,
    /// all 8 standalone HUD widgets, per-scene layout profiles (Flight/MapView/TrackingStation),
    /// F2 hide-UI sync, and built-in micro-profiler.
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
        private readonly Dictionary<string, WidgetFrame> _frames = new Dictionary<string, WidgetFrame>(StringComparer.OrdinalIgnoreCase);

        // Widgets
        private NavControlWidget _nav;
        private AltimetryWidget _alt;
        private StagingWidget _stg;
        private ManeuverWidget _mnv;
        private ResourcesWidget _res;
        private CrewWidget _crew;
        private TimeWarpWidget _tw;
        private CommandPaletteWidget _palette;
        private SettingsAppsWidget _settings;
        private LaunchGuidancePopup _launchPopup;
        private ReentryPopup _reentryPopup;
        private FlightPlannerPopup _plannerPopup;

        // Micro-profiler overlay
        private GameObject _profBadgeGo;
        private TextMeshProUGUI _profBadgeLbl;
        private readonly Stopwatch _sw = new Stopwatch();
        private double _emaMs;
        private long _lastMemBytes;
        private float _nextProfDisplay;

        private HudSceneProfile _profile;
        private bool _editMode;
        private bool _f2Hidden;
        private bool _leavingScene;
        private float _earlySuppressUntil;

        private void Awake()
        {
            try
            {
                // Run BEFORE any FMRS.Start()/OnGUI() frame so FMRS (autoactiveAtLaunch from VAB/SPH)
                // never flashes during launchpad load! (TrajectoriesBridge is still resolved in Start()
                // after VectorTrajectoriesController.Awake() so IsYieldingToLegacy is already initialized.)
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
                _ker = new KerBridge(_sh, _far, _trj, _mc, _dv);
                _apps = new AppLauncherBridge();

                _earlySuppressUntil = Time.unscaledTime + 5.0f;

                _profile = IsTrackingStationScene
                    ? HudSceneProfile.TrackingStation
                    : (MapView.MapIsEnabled ? HudSceneProfile.MapView : HudSceneProfile.Flight);

                BuildRootCanvas();
                BuildWidgets();
                RegisterCommands();
                BindActiveVessel(FlightGlobals.ActiveVessel);
                ApplyProfileLayout(_profile);
                ApplyBoxOpacity(_cfg.BoxOpacity);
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

                Debug.Log($"[VectorHUD] Initialized ({_profile}) | MJ2={_mj.IsMechJebInstalled} TWP={_twp.IsInstalled} APG={_asc.IsApGuardInstalled} KER={_ker.IsKerInstalled} SH={_sh.IsSystemHeatInstalled} FMRS={_fmrs.IsInstalled} FAR={_far.IsInstalled} TRJ={_trj.BackendDisplayName} MC={(_mc.IsInstalled ? (_mc.AllKernelsBurstActive ? "AVX2" : "FALLBACK") : "OFF")}");
            }
            catch (Exception ex)
            {
                Debug.LogError("[VectorHUD] Failed to initialize: " + ex);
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

        private void BuildWidgets()
        {
            Transform root = _canvasGo.transform;

            _alt = new AltimetryWidget(root, _cfg, _ker, _far, _trj);
            _tw = new TimeWarpWidget(root, _trj);
            _plannerPopup = new FlightPlannerPopup(root, _mnvBridge, _twp, IsTrackingStationScene, _mc);
            _tw.BindPlannerAction(() => _plannerPopup.Toggle(2));
            RegisterFrame(_alt.Frame);
            RegisterFrame(_tw.Frame);

            if (!IsTrackingStationScene)
            {
                _planeMode = new PlaneModeController();
                _launchPopup = new LaunchGuidancePopup(root, _asc, _fmrs);
                _reentryPopup = new ReentryPopup(root, _trj, _far, _cfg, _dv, _mc, _mnvBridge);
                _nav = new NavControlWidget(root, _mj, _asc, _launchPopup, _trj, _reentryPopup, _cfg, _planeMode);
                _reentryPopup.BindTrjGuidance(
                    () => _nav.IsTrjGuidActive,
                    () => _nav.CanUseTrjGuid,
                    () => _nav.ToggleTrjGuidance(),
                    () => _nav.BankController,
                    () => _nav.SyncBankConfigToSolver(),
                    () => _nav.RequestManualRollFlip(),
                    tab => _plannerPopup?.Open(tab),
                    () => _nav.IsTrjGuidArmed,
                    () => _nav.ArmAutoTrjGuidance(),
                    () => _nav.TaemController,
                    () => _planeMode,
                    () => _nav.StarshipController,
                    () => _nav.RcsSupervisor);
                _nav.SyncBankConfigToSolver();
                _nav.OnTrjGuidChanged += () => _reentryPopup.RefreshGuidFooterButton();
                _alt.BindReentryActions(
                    () => _reentryPopup.IsOpen, () => _reentryPopup.Toggle(),
                    () => _nav.IsTrjGuidActive, () => _nav.CanUseTrjGuid, () => _nav.ToggleTrjGuidance());
                _stg = new StagingWidget(root, _fmrs, _dv);
                _mnv = new ManeuverWidget(root, _mj, _mnvBridge, _plannerPopup, _trj, _mc, _dv);
                _plannerPopup.BindIntegrations(
                    (inc, lan) => _launchPopup?.ApplyTransferWindowTarget(inc, lan),
                    idx => _mnv?.SelectTuneNode(idx),
                    () => _reentryPopup?.OpenOnTab(0));
                _res = new ResourcesWidget(root, _cfg, _sh, _sys);
                _crew = new CrewWidget(root);
                _palette = new CommandPaletteWidget(root, _cfg, _mj, v =>
                {
                    OnWidgetVariantChanged("pinned", v);
                    _settings?.RefreshSettingsUI();
                });

                RegisterFrame(_nav.Frame);
                RegisterFrame(_stg.Frame);
                RegisterFrame(_mnv.Frame);
                RegisterFrame(_res.Frame);
                RegisterFrame(_crew.Frame);
                RegisterFrame(_palette.PinnedStripFrame);
            }

            _settings = new SettingsAppsWidget(
                root, _cfg, _stock, _mj, _fmrs, _trj, _far, _twp, _apps,
                () => _profile,
                () => _editMode,
                SetEditMode,
                ResetActiveLayout,
                ApplyStyleAndVisibility,
                ApplyBoxOpacity,
                OnWidgetVariantChanged,
                ApplySceneVariantPreset,
                _mc,
                _palette != null ? (Action)(() => _palette.TogglePalette()) : null);

            // Micro-profiler corner badge (hidden unless ShowProfiler == true)
            var profBg = VectorResources.CreatePanel("ProfilerBadge", root, VectorResources.PanelBg, VectorResources.Line, 1f);
            VectorResources.SetTopLeft(profBg.rectTransform, Screen.width - 146f, Screen.height - 22f, 140f, 18f);
            _profBadgeLbl = VectorResources.CreateText("PT", profBg.transform, "0.00ms · 0 B", 8f, VectorResources.Ok, TextAlignmentOptions.Center, FontStyles.Bold);
            VectorResources.Stretch(_profBadgeLbl.rectTransform);
            _profBadgeGo = profBg.gameObject;
            _profBadgeGo.SetActive(_cfg.ShowProfiler);
        }

        private void RegisterFrame(WidgetFrame frame)
        {
            _frames[frame.WidgetId] = frame;
            frame.OnGeometryChanged += f =>
            {
                var geom = _cfg.GetGeometryEntry(_profile, f.WidgetId);
                f.WriteLayout(geom, _cfg.MasterScale, writeVisibility: false);
                if (_profile != HudSceneProfile.TrackingStation)
                    _cfg.SyncMapGeometryFromFlight();
            };
            frame.OnRightClickInEditMode += f =>
            {
                var geom = _cfg.GetGeometryEntry(_profile, f.WidgetId);
                WidgetLayoutVariant next = VectorHudSettings.GetNextSupportedVariant(f.WidgetId, geom.Variant);
                if (next != geom.Variant)
                {
                    OnWidgetVariantChanged(f.WidgetId, next);
                    _settings?.RefreshSettingsUI();
                }
            };
        }

        private void RegisterCommands()
        {
            if (_palette == null) return;

            _palette.RegisterBuiltIn("hud.edit", "Settings & Layout (Alt+F8)", "hud", () => _settings.ToggleSettings());
            _palette.RegisterBuiltIn("hud.palette", "Shortcut & Macro Studio", "hud", () => _palette.TogglePalette());
            _palette.RegisterBuiltIn("hud.strip", "Customize Pinned Strip", "hud", () => _palette.OpenStripEditor());
            _palette.RegisterBuiltIn("hud.editmode", "HUD: Toggle Edit Mode", "hud", () => { SetEditMode(!_editMode); _settings?.RefreshSettingsUI(); }, () => _editMode);
            _palette.RegisterBuiltIn("hud.map", "View: Toggle Map View", "hud", () => { if (MapView.MapIsEnabled) MapView.ExitMapView(); else MapView.EnterMapView(); }, () => MapView.MapIsEnabled);
            _palette.RegisterBuiltIn("hud.apps", "Mod App Launcher", "hud", () => _settings.ToggleApps());
            _palette.RegisterBuiltIn("hud.planner", "Flight Planner", "hud", () => _plannerPopup?.Toggle());
            _palette.RegisterBuiltIn("hud.transfer", "Transfer Window Planner (TWP)", "hud", () => _plannerPopup?.Toggle(2), () => _twp != null && (_twp.PhaseOverlayOn || _twp.EjectOverlayOn || _twp.OrbitOverlayOn));
            _palette.RegisterBuiltIn("hud.launch", "Launch Guidance", "hud", () => _launchPopup?.Toggle(), () => _asc != null && _asc.IsEngaged);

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
                if (TimeWarp.fetch != null && v?.orbit != null && v.orbit.timeToPe > 10.0)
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
                _palette.RegisterBuiltIn("mc.burst", "Burst: Maneuver Suite", "hud", () => _plannerPopup?.ToggleBurst(), () => _plannerPopup != null && _plannerPopup.IsOpen);
                _palette.RegisterBuiltIn("mc.optimize", "Burst: Auto-Tune / Free-Return", "hud", () => _plannerPopup?.ToggleBurst(0));
                _palette.RegisterBuiltIn("mc.scan", "Burst: Multi-Orbit Scanner", "hud", () => _plannerPopup?.ToggleBurst(1));
                _palette.RegisterBuiltIn("mc.lambert", "Burst: Live 60FPS Lambert", "hud", () => _plannerPopup?.ToggleBurst(2));
                _palette.RegisterBuiltIn("mc.finite", "Burst: Finite Burn & Pe-Kicks", "hud", () => _plannerPopup?.ToggleBurst(3), () => _mc.ShowFiniteBurnGhost);
                _palette.RegisterBuiltIn("mc.perf", "Burst: Engine & A/B Telemetry", "hud", () => _plannerPopup?.ToggleBurst(4), () => _mc.MasterEnabled);
                _palette.RegisterBuiltIn("mc.ghost", "Burst: Toggle Finite-Burn Ghost", "act", () => _mc.ShowFiniteBurnGhost = !_mc.ShowFiniteBurnGhost, () => _mc.ShowFiniteBurnGhost);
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
            }
            if (_trj != null && _trj.IsInstalled)
            {
                _palette.RegisterBuiltIn("hud.reentry", "Reentry & Trajectories", "hud", () => _reentryPopup?.Toggle(), () => _trj.DisplayTrajectories);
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
            if (_canvasGo == null || _leavingScene) return;

            // Single-owner shortcut handling (avoid double-toggle in Flight where CommandPalette owns hud.edit!)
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

            // Continuously guard against KSP UIPanelTransition / KER SectionWindow / FMRS / Legacy Trajectories / TWP / MoarConics re-enabling hidden UI
            _stock?.Enforce(_cfg, _mj, _fmrs, _trj, _far, _twp, _mc);
            if (_trj != null && (_cfg.HideTrajectoriesUi || _cfg.HideStockNavBall))
                _trj.EnforceLegacyUiHidden(_cfg.HideTrajectoriesUi, _cfg.HideStockNavBall);
            if (_fmrs != null && _cfg.HideFmrsUi && Time.unscaledTime < _earlySuppressUntil)
                _fmrs.SetStockUiHidden(true);

            // Keep Plane Mode keybind swap synced with Staging/Docking/EVA/Pause even when HUD is hidden (F2)
            if (!IsTrackingStationScene)
                _planeMode?.SyncBindings(FlightGlobals.ActiveVessel);

            if (_f2Hidden) return;

            _sw.Restart();

            Vessel v = FlightGlobals.ActiveVessel;
            _alt?.UpdateFrame(v, IsTrackingStationScene);
            _tw?.UpdateFrame(v, IsTrackingStationScene);
            _plannerPopup?.UpdateFrame(v);

            if (!IsTrackingStationScene && v != null)
            {
                _nav?.UpdateFrame(v);
                _stg?.UpdateFrame(v);
                _mnv?.UpdateFrame(v);
                _res?.UpdateFrame(v);
                _crew?.UpdateFrame(v);
                _launchPopup?.UpdateFrame(v);
                _reentryPopup?.UpdateFrame(v);
            }

            _sw.Stop();

            if (_cfg != null && _cfg.ShowProfiler)
            {
                double ms = _sw.Elapsed.TotalMilliseconds;
                _emaMs = _emaMs <= 0.0001 ? ms : (_emaMs * 0.92 + ms * 0.08);
                if (Time.unscaledTime >= _nextProfDisplay)
                {
                    _nextProfDisplay = Time.unscaledTime + 0.5f;
                    long mem = GC.GetTotalMemory(false);
                    long diff = _lastMemBytes > 0 ? Math.Max(0L, mem - _lastMemBytes) : 0L;
                    _lastMemBytes = mem;
                    string txt = $"{_emaMs:0.00}ms · {diff / 1024.0:0.0}KB";
                    _profBadgeGo.SetActive(true);
                    _profBadgeLbl.text = txt;
                    _settings?.UpdateProfilerText(txt);
                }
            }
            else if (_profBadgeGo != null && _profBadgeGo.activeSelf)
            {
                _profBadgeGo.SetActive(false);
            }
        }

        private void SetEditMode(bool edit)
        {
            _editMode = edit;
            foreach (var frame in _frames.Values)
                frame.SetEditMode(edit);
            if (!edit) _cfg.SaveAll();
        }

        private void ApplyWidgetVariant(string widgetId, WidgetLayoutVariant variant)
        {
            if (string.IsNullOrEmpty(widgetId)) return;
            variant = VectorHudSettings.SanitizeVariant(widgetId, variant);
            switch (widgetId.ToLowerInvariant())
            {
                case "altimetry": _alt?.SetVariant(variant); break;
                case "maneuver":  _mnv?.SetVariant(variant); break;
                case "timewarp":  _tw?.SetVariant(variant); break;
                case "resources": _res?.SetVariant(variant); break;
                case "staging":   _stg?.SetVariant(variant); break;
                case "crew":      _crew?.SetVariant(variant); break;
                case "pinned":    _palette?.SetPinnedVariant(variant); break;
                case "nav":       _nav?.SetVariant(variant); break;
            }
        }

        private void OnWidgetVariantChanged(string widgetId, WidgetLayoutVariant variant)
        {
            var geom = _cfg.GetGeometryEntry(_profile, widgetId);
            geom.Variant = VectorHudSettings.SanitizeVariant(widgetId, variant);
            ApplyWidgetVariant(widgetId, geom.Variant);
            if (_frames.TryGetValue(widgetId, out WidgetFrame frame))
                frame.WriteLayout(geom, _cfg.MasterScale, writeVisibility: false);
            if (_profile != HudSceneProfile.TrackingStation)
                _cfg.SyncMapGeometryFromFlight();
            _cfg.SaveAll();
        }

        private void ApplySceneVariantPreset(WidgetLayoutVariant preset)
        {
            foreach (var kv in _frames)
            {
                var geom = _cfg.GetGeometryEntry(_profile, kv.Key);
                geom.Variant = VectorHudSettings.ResolveBatchPresetVariant(kv.Key, preset);
                ApplyWidgetVariant(kv.Key, geom.Variant);
                kv.Value.WriteLayout(geom, _cfg.MasterScale, writeVisibility: false);
            }
            if (_profile != HudSceneProfile.TrackingStation)
                _cfg.SyncMapGeometryFromFlight();
            _cfg.SaveAll();
        }

        private void ApplyProfileLayout(HudSceneProfile profile)
        {
            _profile = profile;
            foreach (var kv in _frames)
            {
                var geom = _cfg.GetGeometryEntry(profile, kv.Key);
                bool vis = _cfg.IsWidgetVisible(profile, kv.Key);
                geom.Variant = VectorHudSettings.SanitizeVariant(kv.Key, geom.Variant);
                ApplyWidgetVariant(kv.Key, geom.Variant);
                kv.Value.ApplyLayout(geom, _cfg.MasterScale, visibleOverride: vis);
            }
        }

        private void SaveCurrentProfileLayout()
        {
            if (_cfg == null) return;
            foreach (var kv in _frames)
            {
                if (kv.Value != null && kv.Value.gameObject != null)
                {
                    var geom = _cfg.GetGeometryEntry(_profile, kv.Key);
                    kv.Value.WriteLayout(geom, _cfg.MasterScale, writeVisibility: false);
                }
            }
            if (_profile != HudSceneProfile.TrackingStation)
                _cfg.SyncMapGeometryFromFlight();
        }

        private void ResetActiveLayout()
        {
            if (_profile == HudSceneProfile.TrackingStation)
            {
                _cfg.ApplyDefaultLayout(HudSceneProfile.TrackingStation);
            }
            else
            {
                // Shared Flight <-> MapView geometry reset; preserves/resets MapView visibility cleanly
                _cfg.ApplyDefaultLayout(HudSceneProfile.Flight);
                _cfg.ApplyDefaultLayout(HudSceneProfile.MapView);
            }
            ApplyProfileLayout(_profile);
            _cfg.SaveAll();
        }

        private void ApplyStyleAndVisibility()
        {
            _nav?.SetTheme(_cfg.NavTheme);
            _nav?.OnGuidanceBackendChanged(FlightGlobals.ActiveVessel);
            ApplyBoxOpacity(_cfg.BoxOpacity);
            ApplyProfileLayout(_profile);
            _cfg.SaveAll();
        }

        private void ApplyBoxOpacity(float opacity)
        {
            WidgetFrame.SetAllBoxOpacity(opacity);
            _nav?.SetBoxOpacity(opacity);
            _alt?.SetBoxOpacity(opacity);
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
            // FMRS.ShowUI() resets FMRS_Core.HideFMRSUI = false on every GameEvents.onShowUI (including launchpad ready & F2);
            // immediately re-apply suppression on the exact same callback so zero frames leak!
            _stock?.Apply(_cfg, _mj, _fmrs, _trj, _far, _twp, _mc);
        }

        private void OnMapEntered()
        {
            if (IsTrackingStationScene) return;
            SaveCurrentProfileLayout();
            ApplyProfileLayout(HudSceneProfile.MapView);
            _stock?.Apply(_cfg, _mj, _fmrs, _trj, _far, _twp, _mc);
        }

        private void OnMapExited()
        {
            if (IsTrackingStationScene) return;
            SaveCurrentProfileLayout();
            ApplyProfileLayout(HudSceneProfile.Flight);
            _stock?.Apply(_cfg, _mj, _fmrs, _trj, _far, _twp, _mc);
        }

        private void OnFlightReady() => _stock?.Apply(_cfg, _mj, _fmrs, _trj, _far, _twp, _mc);

        private void OnVesselChanged(Vessel v)
        {
            BindActiveVessel(v);
            _stock?.Apply(_cfg, _mj, _fmrs, _trj, _far, _twp, _mc);
        }
        private void OnVesselModified(Vessel v)
        {
            if (v == FlightGlobals.ActiveVessel)
            {
                _sh?.BindVessel(v);
                _sys?.BindVessel(v);
                _dv?.MarkDirty();
                _res?.MarkDirty();
            }
        }

        private void OnStageActivated(int stage)
        {
            _dv?.MarkDirty();
        }

        private void OnSceneLoadRequested(GameScenes nextScene)
        {
            // Immediately restore DontDestroyOnLoad UI (especially ApplicationLauncher!) BEFORE
            // Unity begins destroying scene objects or transitioning to Space Center / VAB / SPH.
            _leavingScene = true;
            try { _planeMode?.RestoreOriginalBindings(); } catch { }
            try { _twp?.CleanupOverlays(); } catch { }
            try { SaveCurrentProfileLayout(); } catch { }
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

            // Isolate each cleanup step so a destroyed Unity object can NEVER skip RestoreAll()!
            try { _nav?.DisengageTrjGuidance(false); } catch { }
            try { _planeMode?.Dispose(); } catch { }
            try { _twp?.Dispose(); } catch { }
            try { _mnvBridge?.Dispose(); } catch { }
            try { SaveCurrentProfileLayout(); } catch { }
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
