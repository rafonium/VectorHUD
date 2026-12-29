using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using VectorHUD.Core;
using VectorHUD.Rendering;

namespace VectorHUD.Windowing
{
    /// <summary>
    /// Modular VectorHUD widget container enforcing DESIGN_GUIDE.md invariants:
    /// 1. Dedicated sub-Canvas per widget (Canvas Splitting for zero cross-widget rebuilds).
    /// 2. Zero-Expansion Full-Surface Edit Mode: pure 1px cyan outline, zero text/badge,
    ///    non-interactive interior shield, silky absolute-anchor drag, adaptive corner resize handle.
    /// 3. Zero-Cursor-Drift horizontal wing host with live dynamic screen-edge auto-flip
    ///    and OnWingSideChanged notifications so inner layout & icons adapt dynamically.
    /// 4. Dynamic Collision Push-Aside: when a wing opens into another widget's footprint,
    ///    the blocking sibling glides aside automatically and returns home when the wing closes
    ///    (without modifying the sibling's saved layout!).
    /// 5. Hover-only InputLockManager click-through guard (cleaned up in OnDisable/OnDestroy).
    /// </summary>
    public sealed class WidgetFrame : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        public static readonly List<WidgetFrame> ActiveFrames = new List<WidgetFrame>();

        public string WidgetId { get; private set; }
        public RectTransform RootRect { get; private set; }
        public RectTransform ContentRect { get; private set; }
        public RectTransform WingRect { get; private set; }
        public bool IsEditMode { get; private set; }
        public bool IsWingOpen { get; private set; }
        public bool IsWingFlippedLeft => _wingFlippedLeft;
        public float Scale { get; private set; } = 1f;
        public float CoreWidth { get; private set; }
        public float CoreHeight { get; private set; }
        public float WingWidth { get; private set; }

        public event Action<WidgetFrame> OnGeometryChanged;
        public event Action<bool> OnWingSideChanged;

        private VectorRectGraphic _coreBg;
        private VectorRectGraphic _wingBg;
        private VectorRectGraphic _coreShield;
        private VectorRectGraphic _wingShield;
        private VectorRectGraphic _resizeHandle;
        private RectTransform _resizeRt;

        private bool _wingFlippedLeft;
        private bool _pointerInside;
        private string _lockId;
        private float _boxOpacity = 1f;

        // Home position (top-left anchoredPosition, saved to layouts.cfg) vs temporary push-aside offset
        private Vector2 _homePos;
        private Vector2 _currentPushOffset;
        private Vector2 _targetPushOffset;

        public static WidgetFrame Create(string widgetId, Transform canvasRoot, float width, float height, float wingWidth = 0f)
        {
            var go = VectorResources.CreateUIObject("Widget_" + widgetId, canvasRoot);
            var subCanvas = go.AddComponent<Canvas>();
            subCanvas.overrideSorting = false;
            go.AddComponent<GraphicRaycaster>();

            var frame = go.AddComponent<WidgetFrame>();
            frame.Initialize(widgetId, width, height, wingWidth);
            return frame;
        }

        private void Initialize(string widgetId, float width, float height, float wingWidth)
        {
            WidgetId = widgetId;
            _lockId = "VectorHUD_Hover_" + widgetId;
            CoreWidth = width;
            CoreHeight = height;
            WingWidth = wingWidth;

            RootRect = GetComponent<RectTransform>();
            VectorResources.SetTopLeft(RootRect, 20f, 20f, width, height);
            _homePos = RootRect.anchoredPosition;

            _coreBg = VectorResources.CreatePanel("CoreBg", transform, VectorResources.PanelBg, VectorResources.Line, 1f, true);
            VectorResources.Stretch(_coreBg.rectTransform);

            var contentGo = VectorResources.CreateUIObject("Content", transform);
            ContentRect = contentGo.GetComponent<RectTransform>();
            VectorResources.Stretch(ContentRect);

            if (wingWidth > 0f)
            {
                var wingGo = VectorResources.CreateUIObject("Wing", transform);
                WingRect = wingGo.GetComponent<RectTransform>();
                _wingBg = wingGo.AddComponent<VectorRectGraphic>();
                _wingBg.FillColor = VectorResources.WingBg;
                _wingBg.BorderColor = VectorResources.Line;
                _wingBg.BorderThickness = 1f;
                _wingBg.raycastTarget = true;
                ApplyWingAnchors(false);
                wingGo.SetActive(false);

                _wingShield = VectorResources.CreatePanel("WingEditShield", wingGo.transform, VectorResources.EditTint, Color.clear, 0f, true);
                VectorResources.Stretch(_wingShield.rectTransform);
                _wingShield.gameObject.SetActive(false);
                var wd = _wingShield.gameObject.AddComponent<SurfaceDragProxy>();
                wd.Owner = this;
            }

            _coreShield = VectorResources.CreatePanel("CoreEditShield", transform, VectorResources.EditTint, Color.clear, 0f, true);
            VectorResources.Stretch(_coreShield.rectTransform);
            _coreShield.gameObject.SetActive(false);
            var cd = _coreShield.gameObject.AddComponent<SurfaceDragProxy>();
            cd.Owner = this;

            _resizeHandle = VectorResources.CreatePanel("ResizeHandle", _coreShield.transform,
                new Color(0.024f, 0.047f, 0.078f, 0.94f), VectorResources.Accent, 1f, true);
            _resizeHandle.BorderRight = false;
            _resizeHandle.BorderBottom = false;
            _resizeHandle.UseResizeGlyph = true;
            _resizeHandle.GlyphColor = VectorResources.Accent;
            _resizeRt = _resizeHandle.rectTransform;
            _resizeRt.anchorMin = new Vector2(1f, 0f);
            _resizeRt.anchorMax = new Vector2(1f, 0f);
            _resizeRt.pivot = new Vector2(1f, 0f);
            _resizeRt.anchoredPosition = Vector2.zero;
            _resizeRt.sizeDelta = new Vector2(16f, 16f);

            var rh = _resizeHandle.gameObject.AddComponent<CornerResizeProxy>();
            rh.Owner = this;

            if (!ActiveFrames.Contains(this)) ActiveFrames.Add(this);
        }

        private void Update()
        {
            // Zero-cost steady state; glides smoothly ONLY while push-aside offset is transitioning
            if ((_currentPushOffset - _targetPushOffset).sqrMagnitude > 0.04f)
            {
                float t = Mathf.Clamp01(Time.unscaledDeltaTime * 18f);
                _currentPushOffset = Vector2.Lerp(_currentPushOffset, _targetPushOffset, t);
                if ((_currentPushOffset - _targetPushOffset).sqrMagnitude <= 0.16f)
                    _currentPushOffset = _targetPushOffset;
                ApplyVisualPosition();
            }
        }

        private void OnDisable()
        {
            ClearInputLock();
        }

        private void OnDestroy()
        {
            ClearInputLock();
            ActiveFrames.Remove(this);
        }

        public void SetCoreSize(float width, float height, bool anchorRightEdge = false)
        {
            float prevW = CoreWidth;
            CoreWidth = width;
            CoreHeight = height;
            RootRect.sizeDelta = new Vector2(width, height);

            if (anchorRightEdge && Mathf.Abs(width - prevW) > 0.1f)
            {
                _homePos.x -= (width - prevW) * Scale;
                ClampHomePosition();
                ApplyVisualPosition();
            }

            RefreshDynamicWingSide(false);
            SyncOutlineAndResizeHandle();
            RefreshAllDynamicSides();
            ResolveAllWingCollisions();
        }

        public void SetWingOpen(bool open)
        {
            if (WingRect == null) return;
            IsWingOpen = open;
            RefreshDynamicWingSide(true);
            WingRect.gameObject.SetActive(open);
            SyncOutlineAndResizeHandle();
            if (open) transform.SetAsLastSibling();
            ResolveAllWingCollisions();
        }

        /// <summary>
        /// Evaluates effective horizontal room on BOTH right and left sides — subtracting any
        /// sibling widgets sitting in the same vertical band that cannot be pushed further off-screen.
        /// If a right-hand neighbor is pinned against the right edge (no pushable room left),
        /// this widget automatically behaves as if it were at the far right edge and expands LEFT!
        /// </summary>
        public void RefreshDynamicWingSide(bool forceNotify = false)
        {
            if (WingRect == null) return;
            float needed = WingWidth * Scale + 6f;

            float rightSlack = ComputeHorizontalPushableSlack(true);
            float leftSlack = ComputeHorizontalPushableSlack(false);

            bool shouldFlip = _wingFlippedLeft;
            if (rightSlack >= needed)
                shouldFlip = false;
            else if (leftSlack >= needed)
                shouldFlip = true;
            else
                shouldFlip = leftSlack > rightSlack;

            bool changed = shouldFlip != _wingFlippedLeft;
            if (changed || forceNotify)
            {
                ApplyWingAnchors(shouldFlip);
                SyncOutlineAndResizeHandle();
                OnWingSideChanged?.Invoke(_wingFlippedLeft);
            }
        }

        private float ComputeHorizontalPushableSlack(bool checkRight)
        {
            const float pad = 6f;
            float myXMin = _homePos.x;
            float myXMax = _homePos.x + CoreWidth * Scale;
            float myYMin = -_homePos.y;
            float myYMax = myYMin + CoreHeight * Scale;

            float totalAvail = checkRight ? ((Screen.width - 4f) - myXMax) : (myXMin - 4f);
            float occupied = 0f;

            for (int i = 0; i < ActiveFrames.Count; i++)
            {
                WidgetFrame other = ActiveFrames[i];
                if (other == null || other == this || !other.gameObject.activeInHierarchy) continue;

                float oyMin = -other._homePos.y;
                float oyMax = oyMin + other.CoreHeight * other.Scale;
                // Only count siblings overlapping our vertical band (with small 4px tolerance)
                if (oyMax <= myYMin - 4f || oyMin >= myYMax + 4f) continue;

                float oxMin = other._homePos.x;
                float oxMax = other._homePos.x + other.CoreWidth * other.Scale;
                float ow = other.CoreWidth * other.Scale;

                if (checkRight && oxMax > myXMax + 1f)
                    occupied += ow + pad;
                else if (!checkRight && oxMin < myXMin - 1f)
                    occupied += ow + pad;
            }

            return totalAvail - occupied;
        }

        public static void RefreshAllDynamicSides()
        {
            for (int i = 0; i < ActiveFrames.Count; i++)
            {
                WidgetFrame f = ActiveFrames[i];
                if (f != null && f.WingRect != null && f.gameObject.activeInHierarchy)
                    f.RefreshDynamicWingSide(false);
            }
        }

        private void ApplyWingAnchors(bool flipLeft)
        {
            _wingFlippedLeft = flipLeft;
            if (WingRect == null) return;
            if (flipLeft)
            {
                WingRect.anchorMin = new Vector2(0f, 0f);
                WingRect.anchorMax = new Vector2(0f, 1f);
                WingRect.pivot = new Vector2(1f, 0.5f);
                WingRect.anchoredPosition = Vector2.zero;
                WingRect.sizeDelta = new Vector2(WingWidth, 0f);
            }
            else
            {
                WingRect.anchorMin = new Vector2(1f, 0f);
                WingRect.anchorMax = new Vector2(1f, 1f);
                WingRect.pivot = new Vector2(0f, 0.5f);
                WingRect.anchoredPosition = Vector2.zero;
                WingRect.sizeDelta = new Vector2(WingWidth, 0f);
            }
        }

        public void SetEditMode(bool edit)
        {
            IsEditMode = edit;
            _coreShield.gameObject.SetActive(edit);
            if (_wingShield != null) _wingShield.gameObject.SetActive(edit);
            SyncOutlineAndResizeHandle();
            ResolveAllWingCollisions();
        }

        public void ApplyLayout(WidgetLayoutEntry entry, float masterScale = 1f)
        {
            if (entry == null) return;
            float prevScale = Scale;
            Scale = Mathf.Clamp(entry.Scale * masterScale, 0.70f, 1.35f);
            RootRect.localScale = new Vector3(Scale, Scale, 1f);
            _homePos = new Vector2(entry.X, -entry.Y);
            _currentPushOffset = Vector2.zero;
            _targetPushOffset = Vector2.zero;
            ClampHomePosition();
            ApplyVisualPosition();
            gameObject.SetActive(entry.Visible);
            if (WingRect != null)
            {
                RefreshDynamicWingSide(true);
                SetWingOpen(entry.WingOpen);
            }
            if (Mathf.Abs(Scale - prevScale) > 0.005f)
                RefreshScaledVectorGraphics();
            RefreshAllDynamicSides();
            ResolveAllWingCollisions();
        }

        public void WriteLayout(WidgetLayoutEntry entry, float masterScale = 1f)
        {
            if (entry == null) return;
            // Always persist the user's true _homePos (never temporary push-aside offsets!)
            entry.X = _homePos.x;
            entry.Y = -_homePos.y;
            entry.Scale = masterScale > 0.01f ? Scale / masterScale : Scale;
            entry.Visible = gameObject.activeSelf;
            entry.WingOpen = IsWingOpen;
        }

        public void SyncOutlineAndResizeHandle()
        {
            bool wingVis = WingRect != null && IsWingOpen;

            if (IsEditMode)
            {
                _coreBg.BorderColor = VectorResources.Accent;
                _coreBg.BorderRight = !(wingVis && !_wingFlippedLeft);
                _coreBg.BorderLeft = !(wingVis && _wingFlippedLeft);
                _coreBg.SetVerticesDirty();

                if (_wingBg != null)
                {
                    _wingBg.BorderColor = VectorResources.Accent;
                    _wingBg.BorderLeft = _wingFlippedLeft;
                    _wingBg.BorderRight = !_wingFlippedLeft;
                    _wingBg.SetVerticesDirty();
                }

                Transform host = (wingVis && !_wingFlippedLeft && _wingShield != null)
                    ? _wingShield.transform
                    : _coreShield.transform;
                if (_resizeRt.parent != host)
                {
                    _resizeRt.SetParent(host, false);
                    _resizeRt.anchoredPosition = Vector2.zero;
                }
                _coreShield.transform.SetAsLastSibling();
                if (_wingShield != null) _wingShield.transform.SetAsLastSibling();
            }
            else
            {
                Color border = ComputeBoxBorderColor();
                _coreBg.BorderColor = border;
                _coreBg.BorderLeft = true;
                _coreBg.BorderRight = true;
                _coreBg.SetVerticesDirty();

                if (_wingBg != null)
                {
                    _wingBg.BorderColor = border;
                    _wingBg.BorderLeft = _wingFlippedLeft;
                    _wingBg.BorderRight = !_wingFlippedLeft;
                    _wingBg.SetVerticesDirty();
                }
            }
        }

        private Color ComputeBoxBorderColor()
        {
            if (_boxOpacity <= 0.01f) return Color.clear;
            return new Color(VectorResources.Line.r, VectorResources.Line.g, VectorResources.Line.b,
                VectorResources.Line.a * Mathf.Lerp(0.35f, 1f, _boxOpacity));
        }

        /// <summary>
        /// Adjusts ONLY the module box background/border opacity (never affects buttons, text, numbers, or icons).
        /// Lightweight dirty-checked update (0 B GC, 0 per-frame cost).
        /// </summary>
        public void SetBoxOpacity(float opacity)
        {
            float clamped = Mathf.Clamp01(opacity);
            if (Mathf.Abs(clamped - _boxOpacity) < 0.002f) return;
            _boxOpacity = clamped;

            Color coreFill = new Color(VectorResources.PanelBg.r, VectorResources.PanelBg.g, VectorResources.PanelBg.b,
                VectorResources.PanelBg.a * _boxOpacity);
            Color border = IsEditMode ? VectorResources.Accent : ComputeBoxBorderColor();

            if (_coreBg != null && (_coreBg.FillColor != coreFill || _coreBg.BorderColor != border))
            {
                _coreBg.FillColor = coreFill;
                _coreBg.BorderColor = border;
                _coreBg.SetVerticesDirty();
            }

            if (_wingBg != null)
            {
                Color wingFill = new Color(VectorResources.WingBg.r, VectorResources.WingBg.g, VectorResources.WingBg.b,
                    VectorResources.WingBg.a * _boxOpacity);
                if (_wingBg.FillColor != wingFill || _wingBg.BorderColor != border)
                {
                    _wingBg.FillColor = wingFill;
                    _wingBg.BorderColor = border;
                    _wingBg.SetVerticesDirty();
                }
            }
        }

        public static void SetAllBoxOpacity(float opacity)
        {
            for (int i = 0; i < ActiveFrames.Count; i++)
            {
                if (ActiveFrames[i] != null)
                    ActiveFrames[i].SetBoxOpacity(opacity);
            }
        }

        internal void DragTo(Vector2 rawAnchoredPos)
        {
            Vector2 pos = rawAnchoredPos;

            bool snapEnabled = VectorHudSettings.Instance != null && VectorHudSettings.Instance.SnapToEdges;
            if (snapEnabled && !Input.GetKey(KeyCode.LeftShift) && !Input.GetKey(KeyCode.RightShift))
            {
                const float snap = 8f;
                float visW = TotalVisibleWidth() * Scale;
                float visH = CoreHeight * Scale;
                float x = pos.x;
                float topY = -pos.y;

                if (Mathf.Abs(x) <= snap) x = 0f;
                else if (Mathf.Abs((x + visW) - Screen.width) <= snap) x = Screen.width - visW;

                if (Mathf.Abs(topY) <= snap) topY = 0f;
                else if (Mathf.Abs((topY + visH) - Screen.height) <= snap) topY = Screen.height - visH;

                for (int i = 0; i < ActiveFrames.Count; i++)
                {
                    WidgetFrame other = ActiveFrames[i];
                    if (other == null || other == this || !other.gameObject.activeInHierarchy) continue;
                    float ox = other._homePos.x;
                    float oy = -other._homePos.y;
                    float ow = other.TotalVisibleWidth() * other.Scale;
                    float oh = other.CoreHeight * other.Scale;

                    if (Mathf.Abs(x - (ox + ow + 4f)) <= snap) x = ox + ow + 4f;
                    else if (Mathf.Abs((x + visW + 4f) - ox) <= snap) x = ox - visW - 4f;
                    else if (Mathf.Abs(x - ox) <= snap) x = ox;

                    if (Mathf.Abs(topY - oy) <= snap) topY = oy;
                    else if (Mathf.Abs((topY + visH) - (oy + oh)) <= snap) topY = oy + oh - visH;
                }

                pos = new Vector2(x, -topY);
            }

            _homePos = pos;
            _currentPushOffset = Vector2.zero;
            _targetPushOffset = Vector2.zero;
            ClampHomePosition();
            ApplyVisualPosition();
            RefreshAllDynamicSides();
            ResolveAllWingCollisions();
            OnGeometryChanged?.Invoke(this);
        }

        internal void SetScale(float newScale)
        {
            float prevScale = Scale;
            Scale = Mathf.Clamp(newScale, 0.72f, 1.30f);
            RootRect.localScale = new Vector3(Scale, Scale, 1f);
            ClampHomePosition();
            ApplyVisualPosition();
            if (Mathf.Abs(Scale - prevScale) > 0.005f)
                RefreshScaledVectorGraphics();
            RefreshAllDynamicSides();
            ResolveAllWingCollisions();
            OnGeometryChanged?.Invoke(this);
        }

        private void RefreshScaledVectorGraphics()
        {
            // Recalculates scale-adaptive analytical AA feather width ONLY when widget scale actually changes
            var graphics = GetComponentsInChildren<MaskableGraphic>(true);
            for (int i = 0; i < graphics.Length; i++)
            {
                MaskableGraphic g = graphics[i];
                if (g is VectorRectGraphic vr)
                {
                    if (vr.Glyph != VectorGlyphType.None || vr.UseResizeGlyph)
                        vr.SetVerticesDirty();
                }
                else if (g is VectorNavBallGraphic || g is VectorAttitudeDialGraphic || g is VectorAscentCurveGraphic)
                {
                    g.SetVerticesDirty();
                }
            }
        }

        internal float TotalVisibleWidth()
        {
            return CoreWidth + ((WingRect != null && IsWingOpen) ? WingWidth : 0f);
        }

        private void ClampHomePosition()
        {
            float visH = CoreHeight * Scale;
            float minX = (WingRect != null && IsWingOpen && _wingFlippedLeft) ? WingWidth * Scale : 0f;
            float maxX = Mathf.Max(minX, Screen.width - (CoreWidth + (WingRect != null && IsWingOpen && !_wingFlippedLeft ? WingWidth : 0f)) * Scale);
            float maxY = Mathf.Max(0f, Screen.height - visH);

            float x = Mathf.Clamp(_homePos.x, minX, maxX);
            float topY = Mathf.Clamp(-_homePos.y, 0f, maxY);
            _homePos = new Vector2(Mathf.Round(x), -Mathf.Round(topY));
        }

        private void ApplyVisualPosition()
        {
            Vector2 p = _homePos + _currentPushOffset;
            float visH = CoreHeight * Scale;
            float minX = (WingRect != null && IsWingOpen && _wingFlippedLeft) ? WingWidth * Scale : 0f;
            float maxX = Mathf.Max(minX, Screen.width - (CoreWidth + (WingRect != null && IsWingOpen && !_wingFlippedLeft ? WingWidth : 0f)) * Scale);
            float maxY = Mathf.Max(0f, Screen.height - visH);

            float x = Mathf.Clamp(p.x, minX, maxX);
            float topY = Mathf.Clamp(-p.y, 0f, maxY);
            RootRect.anchoredPosition = new Vector2(Mathf.Round(x), -Mathf.Round(topY));
        }

        private Rect GetFootprintRect(Vector2 anchorPos, bool includeWing)
        {
            float xMin = anchorPos.x;
            float xMax = anchorPos.x + CoreWidth * Scale;
            if (includeWing && WingRect != null && IsWingOpen)
            {
                if (_wingFlippedLeft) xMin -= WingWidth * Scale;
                else xMax += WingWidth * Scale;
            }
            float yMin = -anchorPos.y;
            float yMax = yMin + CoreHeight * Scale;
            return Rect.MinMaxRect(xMin, yMin, xMax, yMax);
        }

        private Rect GetWingOnlyRect(Vector2 anchorPos)
        {
            float yMin = -anchorPos.y;
            float yMax = yMin + CoreHeight * Scale;
            if (_wingFlippedLeft)
                return Rect.MinMaxRect(anchorPos.x - WingWidth * Scale, yMin, anchorPos.x, yMax);
            return Rect.MinMaxRect(anchorPos.x + CoreWidth * Scale, yMin, anchorPos.x + (CoreWidth + WingWidth) * Scale, yMax);
        }

        /// <summary>
        /// Dynamically pushes aside any sibling widgets overlapping an expanded wing (without ever moving
        /// the expanded widget itself or modifying saved home positions!). When wings close, displaced
        /// widgets glide smoothly back to their original home positions.
        /// </summary>
        public static void ResolveAllWingCollisions()
        {
            const float pad = 6f;

            // Reset targets to zero; in Edit Mode keep everything stationary at user's exact placement
            for (int i = 0; i < ActiveFrames.Count; i++)
            {
                var f = ActiveFrames[i];
                if (f != null) f._targetPushOffset = Vector2.zero;
            }

            // Skip collision push while actively laying out in Edit Mode so handles never dodge the cursor
            for (int i = 0; i < ActiveFrames.Count; i++)
            {
                if (ActiveFrames[i] != null && ActiveFrames[i].IsEditMode) return;
            }

            // 2 relaxation passes cleanly handle chained neighbors (e.g. A pushes B, B pushes C)
            for (int pass = 0; pass < 2; pass++)
            {
                for (int i = 0; i < ActiveFrames.Count; i++)
                {
                    WidgetFrame exp = ActiveFrames[i];
                    if (exp == null || !exp.gameObject.activeInHierarchy || !exp.IsWingOpen || exp.WingRect == null)
                        continue;

                    Rect wingRect = exp.GetWingOnlyRect(exp._homePos + exp._targetPushOffset);
                    bool expandedLeft = exp._wingFlippedLeft;

                    for (int j = 0; j < ActiveFrames.Count; j++)
                    {
                        WidgetFrame other = ActiveFrames[j];
                        if (other == null || other == exp || !other.gameObject.activeInHierarchy) continue;

                        Vector2 otherPos = other._homePos + other._targetPushOffset;
                        Rect otherRect = other.GetFootprintRect(otherPos, true);

                        if (!OverlapsWithPad(wingRect, otherRect, 2f)) continue;

                        float otherW = otherRect.width;
                        float otherH = otherRect.height;
                        float dx = 0f;
                        float dyTop = 0f;

                        if (!expandedLeft)
                        {
                            // Try shifting right past the right-expanding wing
                            float neededX = wingRect.xMax + pad;
                            float shiftR = neededX - otherRect.xMin;
                            if (otherRect.xMax + shiftR <= Screen.width - 4f)
                                dx = shiftR;
                            else
                                dyTop = ComputeVerticalEscape(wingRect, otherRect, otherH, pad);
                        }
                        else
                        {
                            // Try shifting left past the left-expanding wing
                            float neededRight = wingRect.xMin - pad;
                            float shiftL = neededRight - otherRect.xMax;
                            if (otherRect.xMin + shiftL >= 4f)
                                dx = shiftL;
                            else
                                dyTop = ComputeVerticalEscape(wingRect, otherRect, otherH, pad);
                        }

                        // anchoredPosition.y is inverted relative to top-down screen Y
                        other._targetPushOffset += new Vector2(dx, -dyTop);
                    }
                }
            }
        }

        private static bool OverlapsWithPad(Rect a, Rect b, float pad)
        {
            return a.xMin < b.xMax + pad && a.xMax + pad > b.xMin
                && a.yMin < b.yMax + pad && a.yMax + pad > b.yMin;
        }

        private static float ComputeVerticalEscape(Rect blocker, Rect subject, float subjectH, float pad)
        {
            float upY = blocker.yMin - pad - subjectH;
            float downY = blocker.yMax + pad;
            bool inBottomHalf = subject.center.y >= Screen.height * 0.5f;

            if (inBottomHalf && upY >= 4f) return upY - subject.yMin;
            if (!inBottomHalf && downY + subjectH <= Screen.height - 4f) return downY - subject.yMin;
            if (upY >= 4f) return upY - subject.yMin;
            if (downY + subjectH <= Screen.height - 4f) return downY - subject.yMin;
            return 0f;
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            _pointerInside = true;
            InputLockManager.SetControlLock(ControlTypes.CAMERACONTROLS | ControlTypes.MAP_UI, _lockId);
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            ClearInputLock();
        }

        private void ClearInputLock()
        {
            if (_pointerInside)
            {
                _pointerInside = false;
                InputLockManager.RemoveControlLock(_lockId);
            }
        }

        private sealed class SurfaceDragProxy : MonoBehaviour, IBeginDragHandler, IDragHandler, IScrollHandler
        {
            public WidgetFrame Owner;
            private Vector2 _startPointer;
            private Vector2 _startHomePos;

            public void OnBeginDrag(PointerEventData eventData)
            {
                _startPointer = eventData.position;
                _startHomePos = Owner._homePos;
                Owner.transform.SetAsLastSibling();
            }

            public void OnDrag(PointerEventData eventData)
            {
                Vector2 rawTarget = _startHomePos + (eventData.position - _startPointer);
                Owner.DragTo(rawTarget);
            }

            public void OnScroll(PointerEventData eventData)
            {
            }
        }

        private sealed class CornerResizeProxy : MonoBehaviour, IBeginDragHandler, IDragHandler, IPointerClickHandler
        {
            public WidgetFrame Owner;
            private Vector2 _startPos;
            private float _startScale;

            public void OnBeginDrag(PointerEventData eventData)
            {
                _startPos = eventData.position;
                _startScale = Owner.Scale;
            }

            public void OnDrag(PointerEventData eventData)
            {
                float dx = eventData.position.x - _startPos.x;
                float dy = _startPos.y - eventData.position.y;
                float delta = Mathf.Abs(dx) >= Mathf.Abs(dy)
                    ? dx / Mathf.Max(100f, Owner.TotalVisibleWidth())
                    : dy / Mathf.Max(60f, Owner.CoreHeight);
                Owner.SetScale(_startScale + delta);
            }

            public void OnPointerClick(PointerEventData eventData)
            {
                if (eventData.clickCount == 2)
                    Owner.SetScale(1.0f);
            }
        }
    }
}
