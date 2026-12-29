using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using VectorHUD.Core;
using VectorHUD.Rendering;
using VectorHUD.Windowing;

namespace VectorHUD.Widgets
{
    /// <summary>
    /// Compact Crew Indicator & On-Demand Horizontal Roster (DESIGN_GUIDE.md + crew.html):
    /// - Replaces heavy 3D Stock Kerbal Portraits with zero-overhead vector seat matrix (P/E/S).
    /// - Core (92x106): occupancy count, right-expand toggle, 4x2 role seat pips, control authority.
    /// - Right-expand Roster wing (264px, 0px core shift): IVA, EVA, and XFR (pod transfer modal).
    /// </summary>
    public sealed class CrewWidget
    {
        public WidgetFrame Frame { get; }

        private TextMeshProUGUI _countLbl, _toggleLbl, _ctrlLbl;
        private VectorRectGraphic _toggleBg, _ctrlBg, _topSeam, _footSeam;
        private readonly VectorRectGraphic[] _pipBgs = new VectorRectGraphic[8];
        private readonly TextMeshProUGUI[] _pipLbls = new TextMeshProUGUI[8];
        private WidgetLayoutVariant _variant = WidgetLayoutVariant.Default;

        // Roster wing
        private RectTransform _rosterContent;

        // Transfer modal
        private PopupFrame _xfrPopup;
        private TextMeshProUGUI _xfrHeader;
        private RectTransform _xfrContent;

        private Guid _lastVesselId;
        private int _lastCrewHash = -1;
        private float _nextPoll;

        public CrewWidget(Transform canvasRoot)
        {
            Frame = WidgetFrame.Create("crew", canvasRoot, 92f, 106f, 264f);
            BuildCore();
            BuildRosterWing();
            BuildTransferPopup(canvasRoot);
            Frame.OnWingSideChanged += ApplySideLayout;
            ApplySideLayout(Frame.IsWingFlippedLeft);
        }

        private void BuildCore()
        {
            Transform root = Frame.ContentRect;

            _countLbl = VectorResources.CreateText("CrewCnt", root, "0/0", 10.5f, VectorResources.Fg, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(_countLbl.rectTransform, 8f, 6f, 52f, 16f);

            VectorResources.CreateButton("CrewToggle", root, "›", 10f, ToggleRoster, out _toggleBg, out _toggleLbl);
            VectorResources.SetTopLeft(_toggleBg.rectTransform, 68f, 5f, 18f, 18f);

            _topSeam = VectorResources.CreatePanel("TopSeam", root, VectorResources.LineSoft, Color.clear, 0f);
            VectorResources.SetTopLeft(_topSeam.rectTransform, 0f, 27f, 92f, 1f);

            // 4x2 Seat Role Pips
            for (int i = 0; i < 8; i++)
            {
                int r = i / 4;
                int c = i % 4;
                _pipBgs[i] = VectorResources.CreatePanel("Pip_" + i, root, VectorResources.WellBg, VectorResources.LineSoft, 1f);
                VectorResources.SetTopLeft(_pipBgs[i].rectTransform, 8f + c * 20f, 34f + r * 20f, 17f, 17f);
                _pipLbls[i] = VectorResources.CreateText("L", _pipBgs[i].transform, "", 8f, VectorResources.FgDim, TextAlignmentOptions.Center, FontStyles.Bold);
                VectorResources.Stretch(_pipLbls[i].rectTransform);
            }

            // Control authority footer
            _footSeam = VectorResources.CreatePanel("FootSeam", root, VectorResources.LineSoft, Color.clear, 0f);
            VectorResources.SetTopLeft(_footSeam.rectTransform, 0f, 79f, 92f, 1f);

            _ctrlBg = VectorResources.CreatePanel("CtrlPill", root, VectorResources.OkFill, new Color(0.133f, 0.773f, 0.369f, 0.45f), 1f);
            VectorResources.SetTopLeft(_ctrlBg.rectTransform, 8f, 84f, 76f, 16f);
            _ctrlLbl = VectorResources.CreateText("CtrlLbl", _ctrlBg.transform, "FULL", 7.5f, VectorResources.Ok, TextAlignmentOptions.Center, FontStyles.Bold);
            VectorResources.Stretch(_ctrlLbl.rectTransform);
        }

        private void BuildRosterWing()
        {
            var host = VectorResources.CreateUIObject("RosterScroll", Frame.WingRect);
            VectorResources.SetTopLeft(host.GetComponent<RectTransform>(), 6f, 6f, 252f, 94f);
            PopupFrame.CreateOverlayScrollView(host.transform, out _rosterContent);
        }

        private void BuildTransferPopup(Transform canvasRoot)
        {
            _xfrPopup = PopupFrame.Create("CrewTransfer", canvasRoot, 310f, 214f, 26f, 26f);
            _xfrHeader = VectorResources.CreateText("XfrTitle", _xfrPopup.HeaderRect, "TRANSFER", 8.5f, VectorResources.Fg, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(_xfrHeader.rectTransform, 10f, 6f, 260f, 14f);

            PopupFrame.CreateOverlayScrollView(_xfrPopup.BodyRect, out _xfrContent);

            VectorResources.CreateButton("XfrCancel", _xfrPopup.FooterRect, "CLOSE", 8f, () => _xfrPopup.Hide(), out var cBg, out _);
            VectorResources.SetTopLeft(cBg.rectTransform, 250f, 4f, 52f, 18f);
        }

        private void ToggleRoster()
        {
            bool next = !Frame.IsWingOpen;
            Frame.SetWingOpen(next);
            UpdateToggleVisual();
            if (next) RebuildRoster(FlightGlobals.ActiveVessel);
        }

        public void SetVariant(WidgetLayoutVariant variant)
        {
            variant = VectorHudSettings.SanitizeVariant("crew", variant);
            _variant = variant;

            if (_variant == WidgetLayoutVariant.HorizontalSlim)
            {
                Frame.SetCoreSize(264f, 28f);
                Frame.ConfigureWing(WingDockAxis.Vertical, 264f, 106f, alignBottom: false, verticalAlignRight: true);

                _topSeam.gameObject.SetActive(false);
                _footSeam.gameObject.SetActive(false);

                VectorResources.SetTopLeft(_countLbl.rectTransform, 6f, 6f, 38f, 16f);
                _countLbl.fontSize = 8.4f * VectorResources.FontScale;
                _countLbl.alignment = TextAlignmentOptions.MidlineLeft;

                for (int i = 0; i < 8; i++)
                {
                    VectorResources.SetTopLeft(_pipBgs[i].rectTransform, 46f + i * 17f, 6f, 15f, 16f);
                    _pipLbls[i].fontSize = 7.4f * VectorResources.FontScale;
                }

                VectorResources.SetTopLeft(_ctrlBg.rectTransform, 186f, 6f, 52f, 16f);
                _ctrlLbl.fontSize = 7.2f * VectorResources.FontScale;
                VectorResources.SetTopLeft(_toggleBg.rectTransform, 242f, 5f, 17f, 18f);
            }
            else if (_variant == WidgetLayoutVariant.VerticalSlim)
            {
                Frame.SetCoreSize(60f, 144f);
                Frame.ConfigureWing(WingDockAxis.Horizontal, 264f, 106f, alignBottom: false);

                _topSeam.gameObject.SetActive(true);
                VectorResources.SetTopLeft(_topSeam.rectTransform, 0f, 24f, 60f, 1f);
                _footSeam.gameObject.SetActive(true);
                VectorResources.SetTopLeft(_footSeam.rectTransform, 0f, 112f, 60f, 1f);

                _countLbl.fontSize = 8.4f * VectorResources.FontScale;

                for (int i = 0; i < 8; i++)
                {
                    int r = i / 2;
                    int c = i % 2;
                    VectorResources.SetTopLeft(_pipBgs[i].rectTransform, 11f + c * 20f, 29f + r * 20f, 18f, 18f);
                    _pipLbls[i].fontSize = 8.0f * VectorResources.FontScale;
                }

                VectorResources.SetTopLeft(_ctrlBg.rectTransform, 5f, 118f, 50f, 20f);
                _ctrlLbl.fontSize = 6.8f * VectorResources.FontScale;
            }
            else
            {
                Frame.SetCoreSize(92f, 106f);
                Frame.ConfigureWing(WingDockAxis.Horizontal, 264f, 0f, alignBottom: false);

                _topSeam.gameObject.SetActive(true);
                VectorResources.SetTopLeft(_topSeam.rectTransform, 0f, 27f, 92f, 1f);
                _footSeam.gameObject.SetActive(true);
                VectorResources.SetTopLeft(_footSeam.rectTransform, 0f, 79f, 92f, 1f);

                _countLbl.fontSize = 10.5f * VectorResources.FontScale;

                for (int i = 0; i < 8; i++)
                {
                    int r = i / 4;
                    int c = i % 4;
                    VectorResources.SetTopLeft(_pipBgs[i].rectTransform, 8f + c * 20f, 34f + r * 20f, 17f, 17f);
                    _pipLbls[i].fontSize = 8.0f * VectorResources.FontScale;
                }

                VectorResources.SetTopLeft(_ctrlBg.rectTransform, 8f, 84f, 76f, 16f);
                _ctrlLbl.fontSize = 7.5f * VectorResources.FontScale;
            }

            ApplySideLayout(_variant == WidgetLayoutVariant.HorizontalSlim ? Frame.IsWingFlippedUp : Frame.IsWingFlippedLeft);
        }

        private void ApplySideLayout(bool flipped)
        {
            if (_variant == WidgetLayoutVariant.HorizontalSlim)
            {
                VectorResources.SetTopLeft(_countLbl.rectTransform, 6f, 6f, 38f, 16f);
                _countLbl.alignment = TextAlignmentOptions.MidlineLeft;
                VectorResources.SetTopLeft(_toggleBg.rectTransform, 242f, 5f, 17f, 18f);
            }
            else if (_variant == WidgetLayoutVariant.VerticalSlim)
            {
                if (flipped)
                {
                    VectorResources.SetTopLeft(_toggleBg.rectTransform, 4f, 4f, 16f, 16f);
                    VectorResources.SetTopLeft(_countLbl.rectTransform, 22f, 4f, 34f, 16f);
                    _countLbl.alignment = TextAlignmentOptions.Right;
                }
                else
                {
                    VectorResources.SetTopLeft(_countLbl.rectTransform, 5f, 4f, 34f, 16f);
                    _countLbl.alignment = TextAlignmentOptions.Left;
                    VectorResources.SetTopLeft(_toggleBg.rectTransform, 40f, 4f, 16f, 16f);
                }
            }
            else if (flipped)
            {
                VectorResources.SetTopLeft(_toggleBg.rectTransform, 6f, 5f, 18f, 18f);
                VectorResources.SetTopLeft(_countLbl.rectTransform, 28f, 6f, 58f, 16f);
                _countLbl.alignment = TextAlignmentOptions.Right;
            }
            else
            {
                VectorResources.SetTopLeft(_countLbl.rectTransform, 8f, 6f, 56f, 16f);
                _countLbl.alignment = TextAlignmentOptions.Left;
                VectorResources.SetTopLeft(_toggleBg.rectTransform, 68f, 5f, 18f, 18f);
            }
            UpdateToggleVisual();
        }

        private void UpdateToggleVisual()
        {
            bool open = Frame.IsWingOpen;
            if (Frame.WingAxis == WingDockAxis.Vertical)
            {
                bool up = Frame.IsWingFlippedUp;
                _toggleLbl.text = up ? (open ? "v" : "^") : (open ? "^" : "v");
            }
            else
            {
                bool left = Frame.IsWingFlippedLeft;
                _toggleLbl.text = left ? (open ? "›" : "‹") : (open ? "‹" : "›");
            }
            VectorResources.SetButtonStyle(_toggleBg, _toggleLbl,
                open ? VectorResources.AccentFill : VectorResources.Surface1,
                open ? VectorResources.Accent : VectorResources.Line,
                open ? VectorResources.Accent : VectorResources.FgMuted);
        }

        public void UpdateFrame(Vessel v)
        {
            if (v == null || !Frame.gameObject.activeInHierarchy) return;
            if (Time.unscaledTime < _nextPoll) return;
            _nextPoll = Time.unscaledTime + 0.5f; // 2 Hz

            int crewCount = v.GetCrewCount();
            int cap = v.GetCrewCapacity();
            int hash = crewCount * 397 ^ cap * 31 ^ (int)v.CurrentControlLevel;

            if (v.id != _lastVesselId || hash != _lastCrewHash)
            {
                _lastVesselId = v.id;
                _lastCrewHash = hash;
                RefreshCore(v, crewCount, cap);
                if (Frame.IsWingOpen) RebuildRoster(v);
            }
        }

        private void RefreshCore(Vessel v, int crewCount, int cap)
        {
            _countLbl.text = cap > 0 ? $"{crewCount}/{cap}" : "PROBE";

            List<ProtoCrewMember> crew = v.GetVesselCrew();
            for (int i = 0; i < 8; i++)
            {
                if (i < crew.Count)
                {
                    ProtoCrewMember pcm = crew[i];
                    string code = RoleCode(pcm.trait);
                    Color col = RoleColor(pcm.trait);
                    _pipBgs[i].FillColor = new Color(col.r, col.g, col.b, 0.16f);
                    _pipBgs[i].BorderColor = new Color(col.r, col.g, col.b, 0.70f);
                    _pipBgs[i].SetVerticesDirty();
                    _pipLbls[i].text = code;
                    _pipLbls[i].color = col;
                }
                else if (i < cap)
                {
                    _pipBgs[i].FillColor = VectorResources.WellBg;
                    _pipBgs[i].BorderColor = VectorResources.Line;
                    _pipBgs[i].SetVerticesDirty();
                    _pipLbls[i].text = "·";
                    _pipLbls[i].color = VectorResources.FgDim;
                }
                else
                {
                    _pipBgs[i].FillColor = Color.clear;
                    _pipBgs[i].BorderColor = VectorResources.LineSoft;
                    _pipBgs[i].SetVerticesDirty();
                    _pipLbls[i].text = string.Empty;
                }
            }

            // Control authority indicator
            Color ctrlCol;
            Color ctrlFill;
            string ctrlTxt;
            switch (v.CurrentControlLevel)
            {
                case Vessel.ControlLevel.FULL:
                    ctrlTxt = v.isEVA ? "EVA" : (cap == 0 ? "PROBE" : "FULL");
                    ctrlCol = cap == 0 ? VectorResources.Accent : VectorResources.Ok;
                    ctrlFill = cap == 0 ? VectorResources.AccentFill : VectorResources.OkFill;
                    break;
                case Vessel.ControlLevel.PARTIAL_MANNED:
                case Vessel.ControlLevel.PARTIAL_UNMANNED:
                    ctrlTxt = "PARTIAL";
                    ctrlCol = VectorResources.Amber;
                    ctrlFill = VectorResources.AmberFill;
                    break;
                default:
                    ctrlTxt = "NO CTRL";
                    ctrlCol = VectorResources.Danger;
                    ctrlFill = VectorResources.DangerFill;
                    break;
            }

            _ctrlBg.FillColor = ctrlFill;
            _ctrlBg.BorderColor = new Color(ctrlCol.r, ctrlCol.g, ctrlCol.b, 0.55f);
            _ctrlBg.SetVerticesDirty();
            _ctrlLbl.text = ctrlTxt;
            _ctrlLbl.color = ctrlCol;
        }

        private void RebuildRoster(Vessel v)
        {
            ClearChildren(_rosterContent);
            if (v == null || v.Parts == null) return;

            int shown = 0;
            for (int pIdx = 0; pIdx < v.Parts.Count; pIdx++)
            {
                Part part = v.Parts[pIdx];
                if (part == null || part.protoModuleCrew == null || part.protoModuleCrew.Count == 0) continue;

                for (int cIdx = 0; cIdx < part.protoModuleCrew.Count; cIdx++)
                {
                    ProtoCrewMember pcm = part.protoModuleCrew[cIdx];
                    if (pcm == null) continue;
                    shown++;

                    Part srcPart = part;
                    ProtoCrewMember member = pcm;

                    var row = VectorResources.CreatePanel("CrewRow_" + shown, _rosterContent, VectorResources.Surface1, VectorResources.LineSoft, 1f);
                    var le = row.gameObject.AddComponent<LayoutElement>();
                    le.preferredHeight = 24f;

                    Color roleCol = RoleColor(member.trait);
                    var badge = VectorResources.CreatePanel("R", row.transform, new Color(roleCol.r, roleCol.g, roleCol.b, 0.18f), roleCol, 1f);
                    VectorResources.SetTopLeft(badge.rectTransform, 4f, 4f, 16f, 16f);
                    var rLbl = VectorResources.CreateText("RL", badge.transform, RoleCode(member.trait), 7.5f, roleCol, TextAlignmentOptions.Center, FontStyles.Bold);
                    VectorResources.Stretch(rLbl.rectTransform);

                    string shortName = member.name.Replace(" Kerman", "");
                    var nameLbl = VectorResources.CreateText("Name", row.transform, shortName, 8.5f, VectorResources.Fg, TextAlignmentOptions.Left, FontStyles.Bold, true);
                    VectorResources.SetTopLeft(nameLbl.rectTransform, 25f, 2f, 114f, 20f);

                    // IVA
                    VectorResources.CreateButton("IVA", row.transform, "IVA", 7.5f, () => TriggerIva(srcPart, member), out var iBg, out var iLbl);
                    VectorResources.SetTopLeft(iBg.rectTransform, 142f, 3f, 32f, 18f);

                    // EVA
                    bool canEva = srcPart.airlock != null && HighLogic.CurrentGame.Parameters.Flight.CanEVA;
                    VectorResources.CreateButton("EVA", row.transform, "EVA", 7.5f, () => TriggerEva(srcPart, member), out var eBg, out var eLbl);
                    VectorResources.SetButtonStyle(eBg, eLbl,
                        canEva ? VectorResources.Surface1 : VectorResources.WellBg,
                        canEva ? VectorResources.Line : VectorResources.LineSoft,
                        canEva ? VectorResources.Fg2 : VectorResources.FgDim);
                    VectorResources.SetTopLeft(eBg.rectTransform, 177f, 3f, 32f, 18f);

                    // XFR
                    VectorResources.CreateButton("XFR", row.transform, "XFR", 7.5f, () => OpenTransferPopup(v, srcPart, member), out var xBg, out _);
                    VectorResources.SetTopLeft(xBg.rectTransform, 212f, 3f, 32f, 18f);
                }
            }

            if (shown == 0)
            {
                var empty = VectorResources.CreateText("Empty", _rosterContent, "UNMANNED VESSEL", 8.5f, VectorResources.FgDim, TextAlignmentOptions.Center);
                var le = empty.gameObject.AddComponent<LayoutElement>();
                le.preferredHeight = 28f;
            }
        }

        private static void TriggerIva(Part part, ProtoCrewMember pcm)
        {
            try
            {
                if (CameraManager.Instance == null || part == null) return;
                if (CameraManager.Instance.currentCameraMode == CameraManager.CameraMode.IVA)
                    CameraManager.Instance.SetCameraFlight();
                else if (pcm?.KerbalRef != null)
                    CameraManager.Instance.SetCameraIVA(pcm.KerbalRef, true);
                else
                    CameraManager.Instance.SetCameraIVA();
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[VectorHUD] IVA switch failed: " + ex.Message);
            }
        }

        private static void TriggerEva(Part part, ProtoCrewMember pcm)
        {
            try
            {
                if (FlightEVA.fetch == null || part == null || pcm == null || part.airlock == null) return;
                FlightEVA.fetch.spawnEVA(pcm, part, part.airlock);
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[VectorHUD] EVA spawn failed: " + ex.Message);
            }
        }

        private void OpenTransferPopup(Vessel v, Part srcPart, ProtoCrewMember pcm)
        {
            _xfrHeader.text = "TRANSFER · " + pcm.name.Replace(" Kerman", "").ToUpperInvariant();
            ClearChildren(_xfrContent);

            int destCount = 0;
            for (int i = 0; i < v.Parts.Count; i++)
            {
                Part dst = v.Parts[i];
                if (dst == null || dst == srcPart || dst.CrewCapacity <= 0) continue;
                int occ = dst.protoModuleCrew.Count;
                bool hasSpace = occ < dst.CrewCapacity;
                destCount++;

                Part targetPart = dst;
                var row = VectorResources.CreatePanel("Pod_" + destCount, _xfrContent, VectorResources.Surface1, VectorResources.Line, 1f);
                var le = row.gameObject.AddComponent<LayoutElement>();
                le.preferredHeight = 26f;

                string title = dst.partInfo != null ? dst.partInfo.title : dst.name;
                var lbl = VectorResources.CreateText("T", row.transform, $"{title}  ({occ}/{dst.CrewCapacity})", 8.5f,
                    hasSpace ? VectorResources.Fg : VectorResources.FgDim, TextAlignmentOptions.Left, FontStyles.Normal, true);
                VectorResources.SetTopLeft(lbl.rectTransform, 8f, 3f, 210f, 20f);

                if (hasSpace)
                {
                    VectorResources.CreateButton("Go", row.transform, "MOVE", 7.5f, () =>
                    {
                        ExecuteTransfer(v, srcPart, targetPart, pcm);
                        _xfrPopup.Hide();
                    }, out var mBg, out var mLbl);
                    VectorResources.SetButtonStyle(mBg, mLbl, VectorResources.AccentFill, VectorResources.Accent, VectorResources.Accent);
                    VectorResources.SetTopLeft(mBg.rectTransform, 232f, 4f, 48f, 18f);
                }
            }

            if (destCount == 0)
            {
                var empty = VectorResources.CreateText("NoPods", _xfrContent, "NO OTHER HABITABLE PODS", 8.5f, VectorResources.FgDim, TextAlignmentOptions.Center);
                var le = empty.gameObject.AddComponent<LayoutElement>();
                le.preferredHeight = 30f;
            }

            _xfrPopup.Show();
        }

        private void ExecuteTransfer(Vessel v, Part src, Part dst, ProtoCrewMember pcm)
        {
            try
            {
                if (src == null || dst == null || pcm == null) return;
                if (dst.protoModuleCrew.Count >= dst.CrewCapacity) return;

                src.RemoveCrewmember(pcm);
                pcm.seat = null;
                dst.AddCrewmember(pcm);
                pcm.rosterStatus = ProtoCrewMember.RosterStatus.Assigned;
                v.SpawnCrew();
                GameEvents.onVesselCrewWasModified.Fire(v);
                _lastCrewHash = -1;
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[VectorHUD] Crew transfer failed: " + ex.Message);
            }
        }

        private static string RoleCode(string trait)
        {
            if (string.IsNullOrEmpty(trait)) return "K";
            if (trait.StartsWith("P", StringComparison.OrdinalIgnoreCase)) return "P";
            if (trait.StartsWith("E", StringComparison.OrdinalIgnoreCase)) return "E";
            if (trait.StartsWith("S", StringComparison.OrdinalIgnoreCase)) return "S";
            return "T";
        }

        private static Color RoleColor(string trait)
        {
            if (string.IsNullOrEmpty(trait)) return VectorResources.Fg2;
            if (trait.StartsWith("P", StringComparison.OrdinalIgnoreCase)) return VectorResources.Accent;
            if (trait.StartsWith("E", StringComparison.OrdinalIgnoreCase)) return VectorResources.Amber;
            if (trait.StartsWith("S", StringComparison.OrdinalIgnoreCase)) return VectorResources.Ok;
            return VectorResources.FgMuted;
        }

        private static void ClearChildren(Transform t)
        {
            for (int i = t.childCount - 1; i >= 0; i--)
                UnityEngine.Object.Destroy(t.GetChild(i).gameObject);
        }
    }
}
