using System;
using TMPro;
using UnityEngine;
using VectorHUD.Integrations;
using VectorHUD.Rendering;

namespace VectorHUD.Widgets
{
    /// <summary>
    /// Native Finite-Burn Analysis &amp; Burn Strategy Optimizer hosted inside FMC EXEC -&gt; BURN (420x242):
    /// - Smart Ghost selector (AUTO | ON | OFF), Steering (PRO | HOLD), Node selector (&lt; #1/N &gt;),
    ///   and live MechJeb2 ignition sync indicator.
    /// - Full RK4 telemetry separating Requested, Available, Remaining, and Achieved dV plus
    ///   gravity loss, mass-weighted START T-, post-burn Pe/Ap, fuel sufficiency, and impact/atmo clearance.
    /// - 1-click OPTIMIZE BURN comparison table (SINGLE vs COMPENSATED vs PE-KICKS) with live emerald
    ///   Map Preview on click and explicit APPLY / CANCEL commit.
    /// </summary>
    internal sealed class ExecBurnPane
    {
        private readonly MoarConicsBridge _mc;
        private readonly Action<string, bool> _setStatus;
        private readonly Action _onNodesChanged;

        private readonly GameObject _rootGo;
        private bool _tabActive;
        private int _nodeIdx;
        private int _desiredKicks; // 0 = auto
        private int _selectedStrategy = -1; // 0=Single, 1=Compensated, 2=PeKicks
        private MoarBurnComparison _lastComp;

        // Top controls
        private TextMeshProUGUI _nodeIdxLbl;
        private readonly VectorRectGraphic[] _ghostBgs = new VectorRectGraphic[3];
        private readonly TextMeshProUGUI[] _ghostLbls = new TextMeshProUGUI[3];
        private VectorRectGraphic _steerProBg, _steerHoldBg, _mjSyncBg;
        private TextMeshProUGUI _steerProLbl, _steerHoldLbl, _mjSyncLbl;

        // RK4 Telemetry labels
        private TextMeshProUGUI _burnLbl, _startLbl, _glLbl;
        private TextMeshProUGUI _reqAvailLbl, _achLbl, _fuelBadgeLbl;
        private TextMeshProUGUI _peLbl, _apLbl, _clrLbl;
        private TextMeshProUGUI _diagLbl;

        // Strategy comparison rows
        private readonly VectorRectGraphic[] _kickMaxBgs = new VectorRectGraphic[4];
        private readonly TextMeshProUGUI[] _kickMaxLbls = new TextMeshProUGUI[4];
        private readonly VectorRectGraphic[] _kickCntBgs = new VectorRectGraphic[4];
        private readonly TextMeshProUGUI[] _kickCntLbls = new TextMeshProUGUI[4];
        private readonly VectorRectGraphic[] _stratBgs = new VectorRectGraphic[3];
        private readonly TextMeshProUGUI[] _stratLbls = new TextMeshProUGUI[3];

        // Bottom strips
        private GameObject _commitGo, _directGo;

        public ExecBurnPane(
            Transform parent,
            MoarConicsBridge mc,
            Action<string, bool> setStatus,
            Action onNodesChanged)
        {
            _mc = mc;
            _setStatus = setStatus;
            _onNodesChanged = onNodesChanged;

            _rootGo = VectorResources.CreateUIObject("ExecBurnPane", parent);
            VectorResources.Stretch(_rootGo.GetComponent<RectTransform>());

            BuildUI(_rootGo.transform);
        }

        public void SetTabActive(bool active)
        {
            if (_tabActive == active) return;
            _tabActive = active;
            _mc.ForceShowGhostFromUi = active;
            if (!active)
            {
                _mc.CancelPreview();
                _mc.ActiveGhostNodeIndex = 0;
                _selectedStrategy = -1;
            }
            else
            {
                _mc.ActiveGhostNodeIndex = _nodeIdx;
                SyncLive(FlightGlobals.ActiveVessel, force: true);
            }
        }

        private void BuildUI(Transform p)
        {
            // Row 0 (y = 0..20): Node switcher | Ghost AUTO/ON/OFF | PRO/HOLD | MJ SYNC
            VectorResources.CreateButton("BnPrev", p, "<", 8.0f, () => CycleNode(-1), out var pb, out _);
            VectorResources.SetTopLeft(pb.rectTransform, 0f, 0f, 16f, 20f);
            _nodeIdxLbl = VectorResources.CreateText("BnIdx", p, "#1/1", 7.4f, VectorResources.Fg, TextAlignmentOptions.Center, FontStyles.Bold);
            VectorResources.SetTopLeft(_nodeIdxLbl.rectTransform, 17f, 0f, 40f, 20f);
            VectorResources.CreateButton("BnNext", p, ">", 8.0f, () => CycleNode(1), out var nb, out _);
            VectorResources.SetTopLeft(nb.rectTransform, 58f, 0f, 16f, 20f);

            string[] gNames = { "AUTO", "ON", "OFF" };
            for (int i = 0; i < 3; i++)
            {
                int m = i;
                VectorResources.CreateButton("Gh_" + gNames[i], p, gNames[i], 7.1f, () =>
                {
                    _mc.GhostMode = m;
                    _mc.SaveSettings();
                    RefreshControlStyles();
                }, out _ghostBgs[i], out _ghostLbls[i]);
                VectorResources.SetTopLeft(_ghostBgs[i].rectTransform, 80f + i * 44f, 0f, 42f, 20f);
            }

            VectorResources.CreateButton("StPro", p, "PRO", 7.1f, () =>
            {
                _mc.FiniteBurnSteeringMode = 0;
                _mc.SaveSettings();
                RefreshControlStyles();
                SyncLive(FlightGlobals.ActiveVessel, true);
            }, out _steerProBg, out _steerProLbl);
            VectorResources.SetTopLeft(_steerProBg.rectTransform, 220f, 0f, 44f, 20f);

            VectorResources.CreateButton("StHold", p, "HOLD", 7.1f, () =>
            {
                _mc.FiniteBurnSteeringMode = 1;
                _mc.SaveSettings();
                RefreshControlStyles();
                SyncLive(FlightGlobals.ActiveVessel, true);
            }, out _steerHoldBg, out _steerHoldLbl);
            VectorResources.SetTopLeft(_steerHoldBg.rectTransform, 267f, 0f, 46f, 20f);

            VectorResources.CreateButton("MjSync", p, "MJ SYNC", 7.0f, () =>
            {
                _mc.SyncMechJebIgnitionTiming = !_mc.SyncMechJebIgnitionTiming;
                _mc.SaveSettings();
                RefreshControlStyles();
            }, out _mjSyncBg, out _mjSyncLbl);
            VectorResources.SetTopLeft(_mjSyncBg.rectTransform, 322f, 0f, 98f, 20f);

            // RK4 Telemetry Card (y = 25..106, h = 81)
            var tel = VectorResources.CreatePanel("BnTel", p, VectorResources.WellBg, Color.clear, 0f);
            VectorResources.SetTopLeft(tel.rectTransform, 0f, 25f, 420f, 81f);
            Transform t = tel.transform;

            _burnLbl = VectorResources.CreateText("BnDur", t, "BURN  --", 8.0f, VectorResources.Fg, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(_burnLbl.rectTransform, 8f, 5f, 132f, 17f);
            _startLbl = VectorResources.CreateText("BnSt", t, "START  --", 8.0f, VectorResources.Accent, TextAlignmentOptions.Center, FontStyles.Bold);
            VectorResources.SetTopLeft(_startLbl.rectTransform, 142f, 5f, 136f, 17f);
            _glLbl = VectorResources.CreateText("BnGl", t, "GL  --", 8.0f, VectorResources.Amber, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
            VectorResources.SetTopLeft(_glLbl.rectTransform, 280f, 5f, 132f, 17f);

            _reqAvailLbl = VectorResources.CreateText("BnRqAv", t, "REQ -- / AVAIL --", 7.8f, VectorResources.Fg2, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(_reqAvailLbl.rectTransform, 8f, 24f, 224f, 16f);
            _achLbl = VectorResources.CreateText("BnAch", t, "ACH --", 7.6f, VectorResources.FgMuted, TextAlignmentOptions.Center, FontStyles.Bold);
            VectorResources.SetTopLeft(_achLbl.rectTransform, 232f, 24f, 96f, 16f);
            _fuelBadgeLbl = VectorResources.CreateText("BnFl", t, "FUEL --", 7.8f, VectorResources.Ok, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
            VectorResources.SetTopLeft(_fuelBadgeLbl.rectTransform, 328f, 24f, 84f, 16f);

            _peLbl = VectorResources.CreateText("BnPe", t, "FIN PE  --", 7.8f, VectorResources.Fg, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(_peLbl.rectTransform, 8f, 42f, 148f, 16f);
            _apLbl = VectorResources.CreateText("BnAp", t, "FIN AP  --", 7.8f, VectorResources.Fg2, TextAlignmentOptions.Center, FontStyles.Bold);
            VectorResources.SetTopLeft(_apLbl.rectTransform, 158f, 42f, 140f, 16f);
            _clrLbl = VectorResources.CreateText("BnClr", t, "CLR OK", 7.8f, VectorResources.Ok, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
            VectorResources.SetTopLeft(_clrLbl.rectTransform, 300f, 42f, 112f, 16f);

            _diagLbl = VectorResources.CreateText("BnDiag", t, "CREATE A MANEUVER NODE TO SIMULATE", 7.4f, VectorResources.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, true);
            VectorResources.SetTopLeft(_diagLbl.rectTransform, 8f, 61f, 404f, 15f);

            // Strategy Comparison Card (y = 111..212, h = 101)
            var cmp = VectorResources.CreatePanel("BnCmp", p, VectorResources.WellBg, Color.clear, 0f);
            VectorResources.SetTopLeft(cmp.rectTransform, 0f, 111f, 420f, 101f);
            Transform c = cmp.transform;

            VectorResources.CreateButton("OptBurn", c, "OPTIMIZE BURN", 7.5f, OnOptimizeBurnClicked, out var ob, out var ol);
            VectorResources.SetButtonStyle(ob, ol, VectorResources.AccentFill, Color.clear, VectorResources.Accent);
            VectorResources.SetTopLeft(ob.rectTransform, 8f, 5f, 102f, 19f);

            var ml = VectorResources.CreateText("KmL", c, "MAX", 6.8f, VectorResources.FgMuted, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
            VectorResources.SetTopLeft(ml.rectTransform, 114f, 5f, 26f, 19f);
            double[] maxVals = { 120.0, 240.0, 360.0, 480.0 };
            string[] maxNames = { "2m", "4m", "6m", "8m" };
            for (int i = 0; i < 4; i++)
            {
                double sec = maxVals[i];
                VectorResources.CreateButton("Km_" + i, c, maxNames[i], 7.0f, () =>
                {
                    _mc.MaxKickBurnSeconds = sec;
                    _mc.SaveSettings();
                    RefreshKickPills();
                    if (_lastComp.Valid) OnOptimizeBurnClicked();
                }, out _kickMaxBgs[i], out _kickMaxLbls[i]);
                VectorResources.SetTopLeft(_kickMaxBgs[i].rectTransform, 143f + i * 33f, 5f, 31f, 19f);
            }

            var kl = VectorResources.CreateText("KcL", c, "K", 6.8f, VectorResources.FgMuted, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
            VectorResources.SetTopLeft(kl.rectTransform, 280f, 5f, 12f, 19f);
            int[] kVals = { 0, 2, 3, 4 };
            string[] kNames = { "A", "2", "3", "4" };
            for (int i = 0; i < 4; i++)
            {
                int kv = kVals[i];
                VectorResources.CreateButton("Kc_" + i, c, kNames[i], 7.0f, () =>
                {
                    _desiredKicks = kv;
                    RefreshKickPills();
                    if (_lastComp.Valid) OnOptimizeBurnClicked();
                }, out _kickCntBgs[i], out _kickCntLbls[i]);
                VectorResources.SetTopLeft(_kickCntBgs[i].rectTransform, 296f + i * 29f, 5f, 27f, 19f);
            }

            string[] defRows =
            {
                "SINGLE        Click OPTIMIZE BURN to compare strategies",
                "COMPENSATED   --",
                "PE-KICKS      --"
            };
            for (int i = 0; i < 3; i++)
            {
                int sIdx = i;
                VectorResources.CreateButton("Strat_" + i, c, defRows[i], 7.4f, () => SelectStrategyRow(sIdx), out _stratBgs[i], out _stratLbls[i]);
                _stratLbls[i].alignment = TextAlignmentOptions.MidlineLeft;
                VectorResources.Stretch(_stratLbls[i].rectTransform, 8f, 0f, 6f, 0f);
                VectorResources.SetTopLeft(_stratBgs[i].rectTransform, 8f, 29f + i * 23f, 404f, 20f);
            }

            // Bottom Strip (y = 218..240)
            _commitGo = VectorResources.CreateUIObject("BnCommit", p);
            VectorResources.SetTopLeft(_commitGo.GetComponent<RectTransform>(), 0f, 218f, 420f, 22f);

            VectorResources.CreateButton("BnApply", _commitGo.transform, "APPLY STRATEGY", 7.8f, () =>
            {
                bool ok = _mc.ApplyPreview(out string msg);
                _selectedStrategy = -1;
                _lastComp = default;
                _setStatus?.Invoke(string.IsNullOrEmpty(msg) ? (ok ? "STRATEGY APPLIED" : "FAILED") : msg, !ok);
                if (ok) _onNodesChanged?.Invoke();
                SyncLive(FlightGlobals.ActiveVessel, true);
            }, out var ab, out var al);
            VectorResources.SetButtonStyle(ab, al, VectorResources.OkFill, Color.clear, VectorResources.Ok);
            VectorResources.SetTopLeft(ab.rectTransform, 0f, 0f, 278f, 22f);

            VectorResources.CreateButton("BnCan", _commitGo.transform, "CANCEL", 7.8f, () =>
            {
                _mc.CancelPreview();
                _selectedStrategy = -1;
                RefreshStrategyStyles();
                RefreshBottomStrip();
            }, out var cb, out var cl);
            VectorResources.SetButtonStyle(cb, cl, VectorResources.DangerFill, Color.clear, VectorResources.Danger);
            VectorResources.SetTopLeft(cb.rectTransform, 284f, 0f, 136f, 22f);
            _commitGo.SetActive(false);

            _directGo = VectorResources.CreateUIObject("BnDirect", p);
            VectorResources.SetTopLeft(_directGo.GetComponent<RectTransform>(), 0f, 218f, 420f, 22f);

            VectorResources.CreateButton("BnCompDir", _directGo.transform, "COMPENSATE NODE", 7.6f, () =>
            {
                bool ok = _mc.RunFiniteBurnCompensate(_nodeIdx, out string msg);
                _setStatus?.Invoke(msg, !ok);
                _lastComp = default;
                if (ok) _onNodesChanged?.Invoke();
                SyncLive(FlightGlobals.ActiveVessel, true);
            }, out var dcb, out var dcl);
            VectorResources.SetButtonStyle(dcb, dcl, VectorResources.Surface1, Color.clear, VectorResources.Accent);
            VectorResources.SetTopLeft(dcb.rectTransform, 0f, 0f, 206f, 22f);

            VectorResources.CreateButton("BnSplitDir", _directGo.transform, "SPLIT PERIAPSIS KICKS", 7.6f, () =>
            {
                bool ok = _mc.RunSplitPeriapsisKicks(_nodeIdx, _desiredKicks, out string msg);
                _setStatus?.Invoke(msg, !ok);
                _lastComp = default;
                if (ok) _onNodesChanged?.Invoke();
                SyncLive(FlightGlobals.ActiveVessel, true);
            }, out var dsb, out var dsl);
            VectorResources.SetButtonStyle(dsb, dsl, VectorResources.Surface1, Color.clear, VectorResources.Amber);
            VectorResources.SetTopLeft(dsb.rectTransform, 214f, 0f, 206f, 22f);

            RefreshControlStyles();
            RefreshKickPills();
        }

        private void CycleNode(int dir)
        {
            int cnt = FlightGlobals.ActiveVessel?.patchedConicSolver?.maneuverNodes?.Count ?? 0;
            if (cnt <= 1) return;
            _nodeIdx = (_nodeIdx + dir + cnt) % cnt;
            _mc.ActiveGhostNodeIndex = _nodeIdx;
            _mc.CancelPreview();
            _lastComp = default;
            _selectedStrategy = -1;
            SyncLive(FlightGlobals.ActiveVessel, true);
        }

        private void OnOptimizeBurnClicked()
        {
            _lastComp = _mc.EvaluateBurnStrategies(_nodeIdx, _desiredKicks);
            if (!_lastComp.Valid)
            {
                _setStatus?.Invoke("NO MANEUVER NODE OR ACTIVE ENGINE STAGE", true);
                return;
            }

            // Default preview to the best improvement automatically (Pe-Kicks if long burn & valid, else Compensated)
            int rec = (_lastComp.KicksValid && _lastComp.SingleBurnSec > _mc.MaxKickBurnSeconds) ? 2 : (_lastComp.CompValid ? 1 : 0);
            RefreshStrategyRowsText();
            SelectStrategyRow(rec);
        }

        private void SelectStrategyRow(int idx)
        {
            if (!_lastComp.Valid)
            {
                OnOptimizeBurnClicked();
                return;
            }
            if (idx == 1 && !_lastComp.CompValid) return;
            if (idx == 2 && !_lastComp.KicksValid) return;

            _selectedStrategy = idx;
            bool ok = _mc.PreviewBurnStrategy(_nodeIdx, idx, out string msg);
            if (!string.IsNullOrEmpty(msg))
                _setStatus?.Invoke(msg, !ok);
            RefreshStrategyStyles();
            RefreshBottomStrip();
        }

        private void RefreshControlStyles()
        {
            int gm = _mc.GhostMode;
            for (int i = 0; i < 3; i++)
                VectorResources.SetSegmentedStyle(_ghostBgs[i], _ghostLbls[i], gm == i,
                    i == 2 ? VectorResources.DangerFill : VectorResources.AccentFill,
                    i == 2 ? VectorResources.Danger : VectorResources.Accent);

            int st = _mc.FiniteBurnSteeringMode;
            VectorResources.SetSegmentedStyle(_steerProBg, _steerProLbl, st == 0, VectorResources.AmberFill, VectorResources.Amber);
            VectorResources.SetSegmentedStyle(_steerHoldBg, _steerHoldLbl, st == 1, VectorResources.AmberFill, VectorResources.Amber);

            bool synced = _mc.IsMechJebIgnitionSynced;
            bool pref = _mc.SyncMechJebIgnitionTiming;
            _mjSyncLbl.text = synced ? "MJ SYNC: ON" : (pref ? "MJ SYNC: N/A" : "MJ SYNC: OFF");
            VectorResources.SetSegmentedStyle(_mjSyncBg, _mjSyncLbl, synced, VectorResources.OkFill, VectorResources.Ok);
        }

        private void RefreshKickPills()
        {
            double[] maxVals = { 120.0, 240.0, 360.0, 480.0 };
            double curMax = _mc.MaxKickBurnSeconds;
            for (int i = 0; i < 4; i++)
                VectorResources.SetSegmentedStyle(_kickMaxBgs[i], _kickMaxLbls[i], Math.Abs(curMax - maxVals[i]) < 15.0, VectorResources.AmberFill, VectorResources.Amber);

            int[] kVals = { 0, 2, 3, 4 };
            for (int i = 0; i < 4; i++)
                VectorResources.SetSegmentedStyle(_kickCntBgs[i], _kickCntLbls[i], _desiredKicks == kVals[i], VectorResources.AccentFill, VectorResources.Accent);
        }

        private void RefreshStrategyRowsText()
        {
            if (!_lastComp.Valid)
            {
                _stratLbls[0].text = "SINGLE        Click OPTIMIZE BURN to compare options";
                _stratLbls[1].text = "COMPENSATED   --";
                _stratLbls[2].text = "PE-KICKS      --";
                return;
            }

            _stratLbls[0].text = $"SINGLE        {FormatDur(_lastComp.SingleBurnSec)} · GL {_lastComp.SingleGravLoss:0.0} m/s · 1 node";
            _stratLbls[1].text = _lastComp.CompValid
                ? $"COMPENSATED   {FormatDur(_lastComp.CompBurnSec)} · +{_lastComp.CompExtraDv:0.0} m/s · err {_lastComp.CompErrDeg:0.00}°"
                : "COMPENSATED   UNAVAILABLE";
            _stratLbls[2].text = _lastComp.KicksValid
                ? $"PE-KICKS ×{_lastComp.KickCount}   max {FormatDur(_lastComp.KickMaxBurnSec)} · GL ~{_lastComp.KickGravLossEst:0.0} m/s · +{FormatDur(_lastComp.KickExtraTimeSec)}"
                : "PE-KICKS      Requires closed orbit prograde burn";
        }

        private void RefreshStrategyStyles()
        {
            for (int i = 0; i < 3; i++)
            {
                bool sel = i == _selectedStrategy;
                Color fill = sel ? (i == 0 ? VectorResources.Surface2 : VectorResources.OkFill) : VectorResources.Surface1;
                Color txt = sel ? (i == 0 ? VectorResources.Fg : VectorResources.Ok) : VectorResources.Fg2;
                VectorResources.SetButtonStyle(_stratBgs[i], _stratLbls[i], fill, Color.clear, txt);
            }
        }

        private void RefreshBottomStrip()
        {
            bool prev = _mc.HasActivePreview;
            _commitGo.SetActive(prev);
            _directGo.SetActive(!prev);
        }

        public void SyncLive(Vessel v, bool force)
        {
            if (!_tabActive) return;

            int cnt = v?.patchedConicSolver?.maneuverNodes?.Count ?? 0;
            _nodeIdx = cnt > 0 ? Mathf.Clamp(_nodeIdx, 0, cnt - 1) : 0;
            _mc.ActiveGhostNodeIndex = _nodeIdx;
            _nodeIdxLbl.text = cnt > 0 ? $"#{_nodeIdx + 1}/{cnt}" : "--";

            RefreshControlStyles();
            RefreshKickPills();
            RefreshBottomStrip();

            if (cnt == 0)
            {
                _burnLbl.text = "BURN  --";
                _startLbl.text = "START  --";
                _glLbl.text = "GL  --";
                _reqAvailLbl.text = "REQ -- / AVAIL --";
                _achLbl.text = "ACH --";
                _fuelBadgeLbl.text = "FUEL --";
                _fuelBadgeLbl.color = VectorResources.FgMuted;
                _peLbl.text = "FIN PE  --";
                _apLbl.text = "FIN AP  --";
                _clrLbl.text = "CLR --";
                _clrLbl.color = VectorResources.FgMuted;
                _diagLbl.text = "NO MANEUVER NODES SCHEDULED";
                _diagLbl.color = VectorResources.FgMuted;
                return;
            }

            MoarFiniteBurnSnapshot fb = _mc.GetFiniteBurnTelemetry(_nodeIdx);
            if (!fb.Valid)
            {
                _diagLbl.text = "NO ACTIVE PROPULSION STAGES DETECTED";
                _diagLbl.color = VectorResources.Amber;
                return;
            }

            _burnLbl.text = $"BURN  {FormatDur(fb.TotalBurnSec)}";
            _startLbl.text = $"START T-{FormatDur(fb.PreBurnSec)}";
            _glLbl.text = $"GL  {fb.GravLossDv:0.1} m/s";
            _glLbl.color = fb.GravLossDv >= 15.0 ? VectorResources.Amber : VectorResources.Fg2;

            _reqAvailLbl.text = $"REQ {fb.RemainingDv:N0} / AVAIL {fb.AvailableDv:N0} m/s";
            _achLbl.text = $"ACH {fb.AchievedDv:N0}";

            if (fb.FuelSufficient)
            {
                _fuelBadgeLbl.text = "FUEL OK";
                _fuelBadgeLbl.color = VectorResources.Ok;
            }
            else
            {
                double shortDv = Math.Max(0.0, fb.RemainingDv - fb.AvailableDv);
                _fuelBadgeLbl.text = $"-{shortDv:N0} m/s";
                _fuelBadgeLbl.color = VectorResources.Danger;
            }

            _peLbl.text = $"FIN PE  {FormatAlt(fb.PostPeAlt)}";
            _peLbl.color = fb.ImpactWarning ? VectorResources.Danger : VectorResources.Fg;
            _apLbl.text = $"FIN AP  {(double.IsInfinity(fb.PostApAlt) ? "ESCAPE" : FormatAlt(fb.PostApAlt))}";

            if (fb.ImpactWarning)
            {
                _clrLbl.text = fb.ImpactKind == 2 ? "ARC IMPACT" : "IMPACT";
                _clrLbl.color = VectorResources.Danger;
            }
            else if (fb.EntersAtmo)
            {
                _clrLbl.text = "ATMO ENTRY";
                _clrLbl.color = VectorResources.Amber;
            }
            else
            {
                _clrLbl.text = "CLR OK";
                _clrLbl.color = VectorResources.Ok;
            }

            if (fb.ImpactWarning)
            {
                _diagLbl.text = "CONFIRMED SURFACE IMPACT — COMPENSATE OR RAISE PE";
                _diagLbl.color = VectorResources.Danger;
            }
            else if (!fb.FuelSufficient)
            {
                _diagLbl.text = $"PROPELLANT EXHAUSTED AT {fb.AchievedDv:N0} m/s (AMBER DIAMOND ON MAP)";
                _diagLbl.color = VectorResources.Amber;
            }
            else if (fb.EncounterChanged)
            {
                _diagLbl.text = "FINITE BURN SHIFTS ENCOUNTER — CLICK OPTIMIZE BURN";
                _diagLbl.color = VectorResources.Amber;
            }
            else
            {
                _diagLbl.text = $"NOMINAL · RK4 {fb.Rk4Ms:0.00} ms · GHOST {(fb.ShouldAutoShow ? "ACTIVE" : "AUTO-IDLE")}";
                _diagLbl.color = VectorResources.FgMuted;
            }

            RefreshStrategyRowsText();
            RefreshStrategyStyles();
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
