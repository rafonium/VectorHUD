using System;
using System.Collections.Generic;
using System.Reflection;
using KSP.UI.Screens;
using KSP.UI.Screens.Flight;
using UnityEngine;
using VectorHUD.Integrations;

namespace VectorHUD.Core
{
    /// <summary>
    /// Safely and reversibly hides/restores ALL Stock KSP HUD elements (both uGUI CanvasGroups AND
    /// 3D MeshRenderers/Cameras) as well as optional third-party overlay UIs (MechJeb2 sidebar tab
    /// and KER HUD/windows — keeping background MechJeb/KER engines 100% functional) without
    /// destroying any GameObjects or overwriting mod config files.
    /// </summary>
    public sealed class StockHudManager
    {
        private sealed class ManagedRoot
        {
            public GameObject Root;
            public CanvasGroup Group;
            public float OrigAlpha;
            public bool IsHidden;
            public readonly Dictionary<Renderer, bool> OrigRenderers = new Dictionary<Renderer, bool>();
            public readonly Dictionary<Camera, bool> OrigCameras = new Dictionary<Camera, bool>();
        }

        private readonly Dictionary<GameObject, ManagedRoot> _managed = new Dictionary<GameObject, ManagedRoot>();
        private readonly Dictionary<Behaviour, bool> _managedKerBehaviours = new Dictionary<Behaviour, bool>();
        private readonly Dictionary<SpriteRenderer, bool> _managedAppBarSprites = new Dictionary<SpriteRenderer, bool>();
        private bool _appBarSpritesHidden;

        // Soft-optional KER reflection handles (resolved once)
        private bool _kerResolved;
        private Type _tKerDisplayStack;
        private PropertyInfo _pKerDisplayStackInst;
        private Type _tKerSectionWindow;
        private bool _kerCurrentlyHidden;

        // Soft-optional BetterTimeWarp reflection handles (resolved once)
        private bool _btwResolved;
        private FieldInfo _fBtwShowUi;
        private Type _tBtwParams;
        private FieldInfo _fBtwHideDrop;
        private bool _btwSavedOrig;
        private bool _btwOrigShowUi = true;
        private bool _btwOrigHideDrop;
        private bool _btwCurrentlyHidden;

        private float _nextEnforceTime;

        public void Apply(VectorHudSettings cfg, MechJebBridge mj = null, FmrsBridge fmrs = null, TrajectoriesBridge trj = null, FarBridge far = null, TwpBridge twp = null, MoarConicsBridge mc = null)
        {
            if (cfg == null) return;

            try
            {
                var fui = FlightUIModeController.Instance;
                if (fui != null)
                {
                    // 1. Stock NavBall + SAS/RCS/Throttle/G + Bottom-Left Mode/Pitch-Yaw-Roll Quadrant
                    SetHidden(fui.navBall?.gameObject, cfg.HideStockNavBall);
                    bool hideModeCluster = cfg.HideStockNavBall || cfg.HideStockStaging;
                    SetHidden(fui.uiModeFrame?.gameObject, hideModeCluster);
                    SetHidden(fui.UIScaleModeFrame, hideModeCluster);
                    SetHidden(fui.dockingRotQuadrant?.gameObject, cfg.HideStockNavBall);
                    SetHidden(fui.dockingLinQuadrant?.gameObject, cfg.HideStockNavBall);
                    SetHidden(fui.manNodeHandleEditor?.gameObject, cfg.HideStockNavBall);
                    SetHidden(fui.manNodeEditor?.gameObject, cfg.HideStockNavBall);

                    // 2. Stock Altimeter + 3D Tumbler + Atmosphere Gauge + Slide-out Action Buttons
                    SetHidden(fui.altimeterFrame?.gameObject, cfg.HideStockAltimeter);

                    // 3. Stock TimeWarp + Clock + CommNet Quadrant
                    SetHidden(fui.timeFrame?.gameObject, cfg.HideStockTimeWarp);

                    // 4. Stock Staging Stack
                    SetHidden(fui.stagingQuadrant?.gameObject, cfg.HideStockStaging);
                    SetHidden(fui.UIScaleStageManager, cfg.HideStockStaging);

                    // 5. Stock Kerbal Portraits (disables 3D portrait cameras for real FPS gain!)
                    SetHidden(fui.crew?.gameObject, cfg.HideStockCrewPortraits);
                    SetHidden(fui.UIFrameCrewPortaits, cfg.HideStockCrewPortraits);
                }
                else
                {
                    // Tracking Station / non-Flight fallback for TimeWarp UI
                    GameObject tsTime = GameObject.Find("TimeQuadrant");
                    if (tsTime != null) SetHidden(tsTime, cfg.HideStockTimeWarp);
                }

                // Direct singleton fallbacks
                if (StageManager.Instance != null)
                    SetHidden(StageManager.Instance.gameObject, cfg.HideStockStaging);

                if (KerbalPortraitGallery.Instance != null)
                    SetHidden(KerbalPortraitGallery.Instance.gameObject, cfg.HideStockCrewPortraits);

                // 6. Stock Right-Side ApplicationLauncher Toolbar ONLY in Flight!
                // ApplicationLauncher is DontDestroyOnLoad across all KSP scenes, so NEVER hide it
                // in Space Center, VAB/SPH, or Tracking Station, and use CanvasGroup-only (no Renderer
                // mutations) so reparented mod icons never get stuck invisible.
                if (ApplicationLauncher.Instance != null)
                {
                    GameObject bar = ApplicationLauncher.Instance.launcherSpace != null
                        ? ApplicationLauncher.Instance.launcherSpace.gameObject
                        : ApplicationLauncher.Instance.CurrentLayout?.GetGameObject();
                    bool hideAppBar = HighLogic.LoadedScene == GameScenes.FLIGHT && cfg.HideStockAppLauncher;
                    SetHidden(bar, hideAppBar, touchRenderersAndCameras: false);
                    SetAppBarSpritesHidden(bar, hideAppBar);
                }

                // 7. Optional MechJeb2 Stock Sidebar Menu (keeps autopilot/SmartASS/Command Palette working!)
                mj?.SetStockMenuHidden(cfg.HideMechJebMenu);

                // 8. Optional KER DisplayStack & Floating HUDs (keeps KER background processors alive!)
                SetKerHidden(cfg.HideKerHud);

                // 9. Optional BetterTimeWarp Dropdown & Overlay (keeps custom warp rates working!)
                SetBetterTimeWarpHidden(cfg.HideBetterTimeWarp);

                // 10. Optional FMRS Native IMGUI Window (keeps FMRS background save-branching & recovery 100% active!)
                fmrs?.SetStockUiHidden(cfg.HideFmrsUi);

                // 11. Optional Legacy Trajectories DialogGUI & Stock NavBall Sprites (keeps calculation & VectorHUD NavBall alive!)
                trj?.EnforceLegacyUiHidden(cfg.HideTrajectoriesUi, cfg.HideStockNavBall);

                // 12. Suppress FAR's stock SpeedDisplay text overwrite when VectorHUD replaces the Stock NavBall
                far?.SetAirspeedDisplaySuppressed(cfg.HideStockNavBall);

                // 13. Optional TransferWindowPlanner legacy IMGUI window (keeps TWP LambertSolver & 3D Map Overlays active!)
                twp?.SetStockUiHidden(cfg.HideTwpUi);

                // 14. Optional MoarConics legacy IMGUI & duplicate toolbar icon (keeps AVX2 solvers & Map Ghost Ribbon active!)
                mc?.SetLegacyUiHidden(cfg.HideMoarConicsUi);
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[VectorHUD] StockHudManager.Apply warning: " + ex.Message);
            }
        }

        /// <summary>
        /// Lightweight 2 Hz guard ensuring KSP UIPanelTransitions or newly spawned 3D markers /
        /// KER SectionWindows do not re-expose hidden elements.
        /// </summary>
        public void Enforce(VectorHudSettings cfg, MechJebBridge mj = null, FmrsBridge fmrs = null, TrajectoriesBridge trj = null, FarBridge far = null, TwpBridge twp = null, MoarConicsBridge mc = null)
        {
            if (Time.unscaledTime < _nextEnforceTime) return;
            _nextEnforceTime = Time.unscaledTime + 0.5f;
            Apply(cfg, mj, fmrs, trj, far, twp, mc);
        }

        public void RestoreAll(MechJebBridge mj = null, FmrsBridge fmrs = null, TrajectoriesBridge trj = null, FarBridge far = null, MoarConicsBridge mc = null)
        {
            foreach (var entry in _managed.Values)
            {
                if (entry.Root == null) continue;
                try { RestoreEntry(entry); } catch { }
            }
            _managed.Clear();

            // Belt-and-suspenders: explicitly guarantee DontDestroyOnLoad ApplicationLauncher is visible
            // when leaving Flight so Space Center / VAB / SPH / Tracking Station always have the toolbar!
            try
            {
                if (ApplicationLauncher.Instance != null)
                {
                    GameObject bar = ApplicationLauncher.Instance.launcherSpace != null
                        ? ApplicationLauncher.Instance.launcherSpace.gameObject
                        : ApplicationLauncher.Instance.CurrentLayout?.GetGameObject();
                    if (bar != null)
                    {
                        var cg = bar.GetComponent<CanvasGroup>();
                        if (cg != null)
                        {
                            cg.alpha = 1f;
                            cg.blocksRaycasts = true;
                            cg.interactable = true;
                        }
                    }
                }
            }
            catch { }

            try { RestoreAppBarSprites(); } catch { }
            try { RestoreKer(); } catch { }
            try { RestoreBetterTimeWarp(); } catch { }
            try { mj?.RestoreStockMenu(); } catch { }
            try { fmrs?.RestoreStockUi(); } catch { }
            try { trj?.RestoreLegacyUi(); } catch { }
            try { far?.RestoreAirspeedDisplay(); } catch { }
            try { mc?.RestoreLegacyUi(); } catch { }
        }

        private void SetAppBarSpritesHidden(GameObject bar, bool hidden)
        {
            // Stock animated AppLauncher buttons (e.g. MessageSystem notification pulse spriteSheet_sms,
            // ContractsApp, MissionsApp) use SpriteRenderer which ignores CanvasGroup.alpha = 0.
            // Disable SpriteRenderers cleanly in Flight and restore them explicitly on scene exit/toggle.
            if (hidden)
            {
                _appBarSpritesHidden = true;
                if (bar != null)
                {
                    var sprites = bar.GetComponentsInChildren<SpriteRenderer>(true);
                    for (int i = 0; i < sprites.Length; i++)
                        SuppressAppBarSprite(sprites[i]);
                }
                if (MessageSystem.Instance != null && MessageSystem.Instance.appLauncherButton != null)
                {
                    var msgSprites = MessageSystem.Instance.appLauncherButton.GetComponentsInChildren<SpriteRenderer>(true);
                    for (int i = 0; i < msgSprites.Length; i++)
                        SuppressAppBarSprite(msgSprites[i]);
                }
            }
            else if (_appBarSpritesHidden)
            {
                RestoreAppBarSprites();
            }
        }

        private void SuppressAppBarSprite(SpriteRenderer sr)
        {
            if (sr == null) return;
            if (!_managedAppBarSprites.ContainsKey(sr))
                _managedAppBarSprites[sr] = sr.enabled;
            if (sr.enabled) sr.enabled = false;
        }

        private void RestoreAppBarSprites()
        {
            foreach (var kv in _managedAppBarSprites)
            {
                if (kv.Key != null) kv.Key.enabled = kv.Value;
            }
            _managedAppBarSprites.Clear();
            _appBarSpritesHidden = false;
        }

        private void ResolveBtwTypesOnce()
        {
            if (_btwResolved) return;
            _btwResolved = true;
            try
            {
                foreach (var la in AssemblyLoader.loadedAssemblies)
                {
                    if (la.assembly == null) continue;
                    string an = la.assembly.GetName().Name;
                    if (!an.StartsWith("BetterTimeWarp", StringComparison.OrdinalIgnoreCase)) continue;
                    Type tBtw = la.assembly.GetType("BetterTimeWarp.BetterTimeWarp");
                    _fBtwShowUi = tBtw?.GetField("ShowUI", BindingFlags.Public | BindingFlags.Static);
                    _tBtwParams = la.assembly.GetType("BetterTimeWarp.BTWCustomParams");
                    _fBtwHideDrop = _tBtwParams?.GetField("hideDropdownButtonInFlight", BindingFlags.Public | BindingFlags.Instance);
                    break;
                }
            }
            catch { }
        }

        private void SetBetterTimeWarpHidden(bool hidden)
        {
            ResolveBtwTypesOnce();
            if (_fBtwShowUi == null && _fBtwHideDrop == null) return;

            try
            {
                object paramNode = (_tBtwParams != null && HighLogic.CurrentGame?.Parameters != null)
                    ? HighLogic.CurrentGame.Parameters.CustomParams(_tBtwParams) : null;

                if (!_btwSavedOrig)
                {
                    if (_fBtwShowUi != null) _btwOrigShowUi = (bool)_fBtwShowUi.GetValue(null);
                    if (_fBtwHideDrop != null && paramNode != null) _btwOrigHideDrop = (bool)_fBtwHideDrop.GetValue(paramNode);
                    _btwSavedOrig = true;
                }

                if (hidden)
                {
                    _btwCurrentlyHidden = true;
                    if (_fBtwShowUi != null && (bool)_fBtwShowUi.GetValue(null))
                        _fBtwShowUi.SetValue(null, false);
                    if (_fBtwHideDrop != null && paramNode != null && !(bool)_fBtwHideDrop.GetValue(paramNode))
                        _fBtwHideDrop.SetValue(paramNode, true);
                }
                else if (_btwCurrentlyHidden)
                {
                    RestoreBetterTimeWarp();
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[VectorHUD] SetBetterTimeWarpHidden warning: " + ex.Message);
            }
        }

        private void RestoreBetterTimeWarp()
        {
            if (!_btwCurrentlyHidden) return;
            try
            {
                if (_fBtwShowUi != null) _fBtwShowUi.SetValue(null, _btwOrigShowUi);
                object paramNode = (_tBtwParams != null && HighLogic.CurrentGame?.Parameters != null)
                    ? HighLogic.CurrentGame.Parameters.CustomParams(_tBtwParams) : null;
                if (_fBtwHideDrop != null && paramNode != null) _fBtwHideDrop.SetValue(paramNode, _btwOrigHideDrop);
            }
            catch { }
            _btwCurrentlyHidden = false;
        }

        private void ResolveKerTypesOnce()
        {
            if (_kerResolved) return;
            _kerResolved = true;
            try
            {
                foreach (var la in AssemblyLoader.loadedAssemblies)
                {
                    if (la.assembly == null || la.assembly.GetName().Name != "KerbalEngineer") continue;
                    _tKerDisplayStack = la.assembly.GetType("KerbalEngineer.Flight.DisplayStack");
                    _tKerSectionWindow = la.assembly.GetType("KerbalEngineer.Flight.Sections.SectionWindow");
                    if (_tKerDisplayStack != null)
                        _pKerDisplayStackInst = _tKerDisplayStack.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static);
                    break;
                }
            }
            catch { }
        }

        private void SetKerHidden(bool hidden)
        {
            ResolveKerTypesOnce();
            if (_tKerDisplayStack == null && _tKerSectionWindow == null) return;

            try
            {
                if (hidden)
                {
                    _kerCurrentlyHidden = true;

                    // Disable DisplayStack MonoBehaviour.enabled (never mutates DisplayStack.xml!)
                    if (_pKerDisplayStackInst != null)
                    {
                        if (_pKerDisplayStackInst.GetValue(null) is Behaviour ds && ds != null)
                            SuppressBehaviour(ds);
                    }

                    // Disable all KER SectionWindow OnGUI MonoBehaviours (HUD 1, HUD 2, floating panels)
                    if (_tKerSectionWindow != null)
                    {
                        UnityEngine.Object[] wins = UnityEngine.Object.FindObjectsOfType(_tKerSectionWindow);
                        for (int i = 0; i < wins.Length; i++)
                        {
                            if (wins[i] is Behaviour b && b != null)
                                SuppressBehaviour(b);
                        }
                    }
                }
                else if (_kerCurrentlyHidden)
                {
                    RestoreKer();
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[VectorHUD] SetKerHidden warning: " + ex.Message);
            }
        }

        private void SuppressBehaviour(Behaviour b)
        {
            if (!_managedKerBehaviours.ContainsKey(b))
                _managedKerBehaviours[b] = b.enabled;
            if (b.enabled) b.enabled = false;
        }

        private void RestoreKer()
        {
            foreach (var kv in _managedKerBehaviours)
            {
                if (kv.Key != null) kv.Key.enabled = kv.Value;
            }
            _managedKerBehaviours.Clear();
            _kerCurrentlyHidden = false;
        }

        private void SetHidden(GameObject go, bool hidden, bool touchRenderersAndCameras = true)
        {
            if (go == null) return;

            if (!_managed.TryGetValue(go, out ManagedRoot entry))
            {
                var cg = go.GetComponent<CanvasGroup>();
                if (cg == null) cg = go.AddComponent<CanvasGroup>();
                entry = new ManagedRoot
                {
                    Root = go,
                    Group = cg,
                    OrigAlpha = cg.alpha > 0.01f ? cg.alpha : 1f,
                    IsHidden = false
                };
                _managed[go] = entry;
            }

            if (hidden)
            {
                entry.IsHidden = true;
                if (entry.Group != null)
                {
                    entry.Group.alpha = 0f;
                    entry.Group.blocksRaycasts = false;
                    entry.Group.interactable = false;
                }

                if (touchRenderersAndCameras)
                {
                    // Hide 3D MeshRenderers / SpriteRenderers (CanvasGroup.alpha ignores 3D Renderers!)
                    var renderers = go.GetComponentsInChildren<Renderer>(true);
                    for (int i = 0; i < renderers.Length; i++)
                    {
                        Renderer r = renderers[i];
                        if (r == null) continue;
                        if (!entry.OrigRenderers.ContainsKey(r))
                            entry.OrigRenderers[r] = r.enabled;
                        if (r.enabled) r.enabled = false;
                    }

                    // Disable embedded 3D UI cameras (e.g. KerbalPortraitGallery 3D portrait renders)
                    var cams = go.GetComponentsInChildren<Camera>(true);
                    for (int i = 0; i < cams.Length; i++)
                    {
                        Camera c = cams[i];
                        if (c == null) continue;
                        if (!entry.OrigCameras.ContainsKey(c))
                            entry.OrigCameras[c] = c.enabled;
                        if (c.enabled) c.enabled = false;
                    }
                }
            }
            else if (entry.IsHidden)
            {
                RestoreEntry(entry);
                entry.IsHidden = false;
            }
        }

        private static void RestoreEntry(ManagedRoot entry)
        {
            if (entry.Group != null)
            {
                entry.Group.alpha = entry.OrigAlpha;
                entry.Group.blocksRaycasts = true;
                entry.Group.interactable = true;
            }

            foreach (var kv in entry.OrigRenderers)
            {
                if (kv.Key != null) kv.Key.enabled = kv.Value;
            }
            entry.OrigRenderers.Clear();

            foreach (var kv in entry.OrigCameras)
            {
                if (kv.Key != null) kv.Key.enabled = kv.Value;
            }
            entry.OrigCameras.Clear();
        }
    }
}
