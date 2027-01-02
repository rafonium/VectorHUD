using System;
using TMPro;
using UnityEngine;
using VectorHUD.Core;
using VectorHUD.Integrations;
using VectorHUD.Rendering;
using VectorHUD.Windowing;

namespace VectorHUD.Widgets
{
    public enum FmcTab
    {
        Launch = 0,
        Orbit = 1,
        Target = 2,
        Transfer = 3,
        Reentry = 4,
        Queue = 5
    }

    /// <summary>
    /// Tier-3 Unified Flight Management Computer (FMC — DESIGN_GUIDE.md v2):
    /// Clean chronological 6-tab cockpit computer (zero raw mod names):
    ///   LAUNCH (436x254) | ORBIT | TARGET (Route/Lambert/Phasing/Classic) | XFER | REENTRY (436x306) | EXEC (Queue/Burn)
    /// Features Smart Auto-Tab (only on open from closed state — never steals focus while editing),
    /// 0 px tab-bar cursor drift, 0 px dead bottom void, and clean non-destructive preview cancel on close.
    /// </summary>
    public sealed class FlightComputerPopup
    {
        private readonly PopupFrame _popup;
        private readonly bool _isTrackingStation;
        private readonly bool _hasLaunch;
        private readonly bool _hasReentry;

        private readonly MechJebAscentBridge _asc;
        private readonly TrajectoriesBridge _trj;
        private readonly MoarConicsBridge _mc;
        private Action _onOpenSettings;

        public LaunchGuidancePopup Launch { get; }
        public FlightPlannerPopup Planner { get; }
        public ReentryPopup Reentry { get; }

        public bool IsOpen => _popup.IsOpen;
        public FmcTab ActiveTab { get; private set; } = FmcTab.Orbit;

        private readonly VectorRectGraphic[] _tabBgs = new VectorRectGraphic[6];
        private readonly TextMeshProUGUI[] _tabLbls = new TextMeshProUGUI[6];
        private readonly GameObject _launchHostGo;
        private readonly GameObject _plannerHostGo;
        private readonly GameObject _reentryHostGo;

        public FlightComputerPopup(
            Transform canvasRoot,
            VectorHudSettings cfg,
            bool isTrackingStation,
            MechJebAscentBridge asc,
            FmrsBridge fmrs,
            MechJebManeuverBridge mnvBridge,
            TwpBridge twp,
            TrajectoriesBridge trj,
            FarBridge far,
            VesselDeltaVProvider dv,
            MoarConicsBridge mc)
        {
            _isTrackingStation = isTrackingStation;
            _asc = asc;
            _trj = trj;
            _mc = mc;
            _hasLaunch = !isTrackingStation && asc != null;
            _hasReentry = !isTrackingStation && trj != null && trj.IsInstalled;

            _popup = PopupFrame.Create("FMC", canvasRoot, 436f, 340f, 28f, 0f);
            VectorResources.Stretch(_popup.BodyRect, 0f, 28f, 0f, 0f);
            _popup.OnClosed += () =>
            {
                Planner?.OnHostHidden();
                Reentry?.OnHostHidden();
                _mc?.CancelPreview();
                if (_mc != null && _mc.IsInstalled)
                {
                    _mc.ForceShowGhostFromUi = false;
                    _mc.ActiveGhostNodeIndex = 0;
                }
            };

            BuildHeaderTabs();

            _plannerHostGo = VectorResources.CreateUIObject("FmcPlannerHost", _popup.BodyRect);
            VectorResources.Stretch(_plannerHostGo.GetComponent<RectTransform>());
            Planner = new FlightPlannerPopup(
                canvasRoot, mnvBridge, twp, isTrackingStation, mc,
                embeddedHost: _plannerHostGo.transform,
                onRequestHostShow: () => Open(MapPlannerTabToFmc(Planner.ActivePlannerTab)),
                onRequestHostHide: () => _popup.Hide());

            if (_hasLaunch)
            {
                _launchHostGo = VectorResources.CreateUIObject("FmcLaunchHost", _popup.BodyRect);
                VectorResources.Stretch(_launchHostGo.GetComponent<RectTransform>());
                Launch = new LaunchGuidancePopup(
                    canvasRoot, asc, fmrs,
                    embeddedHost: _launchHostGo.transform,
                    onRequestHostShow: () => Open(FmcTab.Launch),
                    onRequestHostHide: () => _popup.Hide());
            }

            if (_hasReentry)
            {
                _reentryHostGo = VectorResources.CreateUIObject("FmcReentryHost", _popup.BodyRect);
                VectorResources.Stretch(_reentryHostGo.GetComponent<RectTransform>());
                Reentry = new ReentryPopup(
                    canvasRoot, trj, far, cfg, dv, mc, mnvBridge,
                    embeddedHost: _reentryHostGo.transform,
                    onRequestHostShow: () => Open(FmcTab.Reentry),
                    onRequestHostHide: () => _popup.Hide());
            }

            SelectTab(isTrackingStation ? FmcTab.Transfer : FmcTab.Orbit);
        }

        public void BindSettingsCallback(Action onOpenSettings)
        {
            _onOpenSettings = onOpenSettings;
        }

        private void BuildHeaderTabs()
        {
            Transform h = _popup.HeaderRect;

            if (_isTrackingStation)
            {
                var title = VectorResources.CreateText("FmcTitle", h, "FLIGHT COMPUTER · TRANSFER", 8.8f, VectorResources.Fg, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
                VectorResources.SetTopLeft(title.rectTransform, 10f, 5f, 260f, 18f);
                return;
            }

            string[] labels = { "LAUNCH", "ORBIT", "TARGET", "XFER", "REENTRY", "EXEC" };
            bool[] vis = { _hasLaunch, true, true, true, _hasReentry, true };

            int visCount = 0;
            for (int i = 0; i < 6; i++) if (vis[i]) visCount++;

            float availW = 398f;
            float gap = 3f;
            float tabW = Mathf.Floor((availW - gap * Math.Max(0, visCount - 1)) / Math.Max(1, visCount));
            float x = 8f;

            for (int i = 0; i < 6; i++)
            {
                FmcTab tab = (FmcTab)i;
                VectorResources.CreateButton("FmcTab_" + labels[i], h, labels[i], 7.5f, () => SelectTab(tab), out _tabBgs[i], out _tabLbls[i]);
                if (!vis[i])
                {
                    _tabBgs[i].gameObject.SetActive(false);
                    continue;
                }
                VectorResources.SetTopLeft(_tabBgs[i].rectTransform, x, 5f, tabW, 18f);
                x += tabW + gap;
            }
        }

        public void ToggleSmart(Vessel v)
        {
            if (_popup.IsOpen)
            {
                _popup.Hide();
                return;
            }
            bool openBurnSub = false;
            FmcTab tab = ResolveSmartTab(v, out openBurnSub);
            Open(tab);
            if (openBurnSub)
                Planner?.SelectExecSubTab(1);
        }

        public void Toggle(FmcTab tab)
        {
            if (_popup.IsOpen && ActiveTab == tab)
            {
                _popup.Hide();
                return;
            }
            Open(tab);
        }

        public void Open(FmcTab tab)
        {
            tab = SanitizeTab(tab);
            _popup.Show();
            SelectTab(tab);
        }

        public void OpenTargetMode(int mode)
        {
            Open(FmcTab.Target);
            Planner?.SelectTargetSubMode(mode);
        }

        public void OpenExecBurn()
        {
            Open(FmcTab.Queue);
            Planner?.SelectExecSubTab(1);
        }

        /// <summary>
        /// Backward-compatible command router for legacy mc.* shortcut IDs into the unified 6-tab FMC.
        /// 0=Route/Optimize, 1=Phasing/Scan, 2=Lambert, 3/null=Exec Burn, 4=Settings/Solver.
        /// </summary>
        public void ToggleBurst(int? subTab = null)
        {
            if (subTab == 4)
            {
                if (_onOpenSettings != null) _onOpenSettings();
                else OpenExecBurn();
                return;
            }
            if (subTab == 0) { OpenTargetMode(TargetRoutePane.ModeRoute); return; }
            if (subTab == 1) { OpenTargetMode(TargetRoutePane.ModePhasing); return; }
            if (subTab == 2) { OpenTargetMode(TargetRoutePane.ModeLambert); return; }

            if (_popup.IsOpen && ActiveTab == FmcTab.Queue && !subTab.HasValue)
            {
                _popup.Hide();
                return;
            }
            OpenExecBurn();
        }

        public void OpenReentrySubTab(int subTab)
        {
            if (!_hasReentry) return;
            Open(FmcTab.Reentry);
            Reentry?.OpenOnTab(subTab);
        }

        public void OpenPlannerTabIndex(int? plannerTab)
        {
            if (!plannerTab.HasValue) { Open(FmcTab.Orbit); return; }
            Open(MapPlannerTabToFmc(plannerTab.Value));
        }

        public bool IsReentryTabOpen => _popup.IsOpen && ActiveTab == FmcTab.Reentry;

        public void UpdateFrame(Vessel v)
        {
            if (!_popup.IsOpen)
            {
                if (Reentry != null && Reentry.IsPickingOnMap) Reentry.UpdateFrame(v);
                return;
            }

            if (ActiveTab == FmcTab.Launch) Launch?.UpdateFrame(v);
            else if (ActiveTab == FmcTab.Reentry) Reentry?.UpdateFrame(v);
            else Planner?.UpdateFrame(v);
        }

        private FmcTab ResolveSmartTab(Vessel v, out bool openBurnSub)
        {
            openBurnSub = false;
            if (_isTrackingStation) return FmcTab.Transfer;
            if (v == null) return FmcTab.Orbit;

            if (_hasLaunch && (_asc.IsEngaged || _asc.IsTimedLaunch || v.situation == Vessel.Situations.PRELAUNCH))
                return FmcTab.Launch;

            if (_hasReentry && !v.LandedOrSplashed && (_trj.HasImpact || _trj.HasTarget))
                return FmcTab.Reentry;

            bool hasNodes = v.patchedConicSolver != null && v.patchedConicSolver.maneuverNodes.Count > 0;
            if (hasNodes && _mc != null && _mc.IsInstalled && _mc.Finite0.Valid &&
                (!_mc.Finite0.FuelSufficient || _mc.Finite0.ImpactWarning || _mc.Finite0.GravLossDv >= 15.0 || _mc.Finite0.TotalBurnSec >= 180.0))
            {
                openBurnSub = true;
                return FmcTab.Queue;
            }

            if (FlightGlobals.fetch?.VesselTarget != null && v.situation == Vessel.Situations.ORBITING)
                return FmcTab.Target;

            if (hasNodes)
                return FmcTab.Queue;

            return FmcTab.Orbit;
        }

        private FmcTab SanitizeTab(FmcTab tab)
        {
            if (_isTrackingStation) return FmcTab.Transfer;
            if (tab == FmcTab.Launch && !_hasLaunch) return FmcTab.Orbit;
            if (tab == FmcTab.Reentry && !_hasReentry) return FmcTab.Orbit;
            return tab;
        }

        private void SelectTab(FmcTab tab)
        {
            tab = SanitizeTab(tab);
            ActiveTab = tab;

            bool isLaunch = tab == FmcTab.Launch;
            bool isReentry = tab == FmcTab.Reentry;
            bool isPlanner = !isLaunch && !isReentry;

            if (isLaunch) _popup.SetSize(436f, 254f);
            else if (isReentry) _popup.SetSize(436f, 306f);
            else _popup.SetSize(436f, 340f);

            if (_launchHostGo != null) _launchHostGo.SetActive(isLaunch);
            if (_reentryHostGo != null) _reentryHostGo.SetActive(isReentry);
            if (_plannerHostGo != null) _plannerHostGo.SetActive(isPlanner);

            if (!isPlanner) Planner?.OnHostHidden();
            if (!isReentry) Reentry?.OnHostHidden();

            if (isLaunch) Launch?.RefreshNow();
            else if (isReentry) Reentry?.RefreshNow();
            else Planner?.SelectEmbeddedTab(MapFmcTabToPlanner(tab));

            if (!_isTrackingStation)
            {
                for (int i = 0; i < 6; i++)
                {
                    if (_tabBgs[i] == null || !_tabBgs[i].gameObject.activeSelf) continue;
                    bool on = i == (int)tab;
                    Color activeFill = i == (int)FmcTab.Launch || i == (int)FmcTab.Reentry
                        ? VectorResources.OkFill
                        : (i == (int)FmcTab.Target ? VectorResources.AccentFill : VectorResources.AmberFill);
                    Color activeTxt = i == (int)FmcTab.Launch || i == (int)FmcTab.Reentry
                        ? VectorResources.Ok
                        : (i == (int)FmcTab.Target ? VectorResources.Accent : VectorResources.Amber);
                    VectorResources.SetSegmentedStyle(_tabBgs[i], _tabLbls[i], on, activeFill, activeTxt);
                }
            }
        }

        private static int MapFmcTabToPlanner(FmcTab tab)
        {
            switch (tab)
            {
                case FmcTab.Target:   return 1;
                case FmcTab.Transfer: return 2;
                case FmcTab.Queue:    return 3;
                default:              return 0;
            }
        }

        private static FmcTab MapPlannerTabToFmc(int plannerTab)
        {
            switch (plannerTab)
            {
                case 1:  return FmcTab.Target;
                case 2:  return FmcTab.Transfer;
                case 3:  return FmcTab.Queue;
                default: return FmcTab.Orbit;
            }
        }
    }
}
