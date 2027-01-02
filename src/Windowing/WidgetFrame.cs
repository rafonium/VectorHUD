using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using VectorHUD.Rendering;

namespace VectorHUD.Windowing
{
    public enum CornerAnchor
    {
        TopLeft = 0,
        TopRight = 1,
        BottomLeft = 2,
        BottomRight = 3
    }

    public enum WingExpandDir
    {
        Right = 0,
        Left = 1,
        Down = 2,
        Up = 3
    }

    /// <summary>
    /// Fixed 4-Corner Flight Deck host container enforcing DESIGN_GUIDE.md v2 invariants:
    /// 1. Dedicated sub-Canvas per corner panel (Canvas Splitting -> zero cross-corner rebuilds).
    /// 2. True native screen-corner anchoring & pivot (TopLeft/TopRight/BottomLeft/BottomRight):
    ///    changing Master UI Scale or dynamic core height/width expands cleanly inward with 0 px edge drift!
    /// 3. Deterministic attached Tier-2 Expand Drawer (Right/Left/Down/Up) with 0 px core shift.
    /// 4. Hover-only InputLockManager click-through guard (cleaned up in OnDisable/OnDestroy).
    /// </summary>
    public sealed class WidgetFrame : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        public static readonly List<WidgetFrame> ActiveFrames = new List<WidgetFrame>();

        public string WidgetId { get; private set; }
        public CornerAnchor Corner { get; private set; }
        public WingExpandDir WingDir { get; private set; }
        public RectTransform RootRect { get; private set; }
        public RectTransform ContentRect { get; private set; }
        public RectTransform WingRect { get; private set; }
        public bool IsWingOpen { get; private set; }
        public float Scale { get; private set; } = 1f;
        public float CoreWidth { get; private set; }
        public float CoreHeight { get; private set; }
        public float WingWidth { get; private set; }
        public float WingHeight { get; private set; }
        public bool WingAlignEnd { get; private set; }
        public float OffsetX { get; private set; }
        public float OffsetY { get; private set; }

        public event Action<WidgetFrame> OnCoreSizeChanged;
        public event Action<bool> OnWingOpenChanged;

        private VectorRectGraphic _coreBg;
        private VectorRectGraphic _wingBg;
        private bool _pointerInside;
        private string _lockId;
        private float _boxOpacity = 1f;

        public static WidgetFrame Create(
            string widgetId,
            Transform canvasRoot,
            CornerAnchor corner,
            float width,
            float height,
            WingExpandDir wingDir = WingExpandDir.Right,
            float wingWidth = 0f,
            float wingHeight = 0f,
            bool wingAlignEnd = false)
        {
            var go = VectorResources.CreateUIObject("Corner_" + widgetId, canvasRoot);
            var subCanvas = go.AddComponent<Canvas>();
            subCanvas.overrideSorting = false;
            go.AddComponent<GraphicRaycaster>();

            var frame = go.AddComponent<WidgetFrame>();
            frame.Initialize(widgetId, corner, width, height, wingDir, wingWidth, wingHeight, wingAlignEnd);
            return frame;
        }

        private void Initialize(
            string widgetId,
            CornerAnchor corner,
            float width,
            float height,
            WingExpandDir wingDir,
            float wingWidth,
            float wingHeight,
            bool wingAlignEnd)
        {
            WidgetId = widgetId;
            Corner = corner;
            WingDir = wingDir;
            _lockId = "VectorHUD_Hover_" + widgetId;
            CoreWidth = width;
            CoreHeight = height;
            WingWidth = wingWidth;
            WingHeight = wingHeight;
            WingAlignEnd = wingAlignEnd;

            RootRect = GetComponent<RectTransform>();
            ApplyCornerAnchor();
            RootRect.sizeDelta = new Vector2(width, height);
            SetCornerOffset(VectorResources.CornerMargin, VectorResources.CornerMargin);

            _coreBg = VectorResources.CreatePanel("CoreBg", transform, VectorResources.PanelBg, Color.clear, 0f, true);
            VectorResources.Stretch(_coreBg.rectTransform);

            var contentGo = VectorResources.CreateUIObject("Content", transform);
            ContentRect = contentGo.GetComponent<RectTransform>();
            VectorResources.Stretch(ContentRect);

            if (wingWidth > 0f || wingHeight > 0f)
            {
                var wingGo = VectorResources.CreateUIObject("ExpandDrawer", transform);
                WingRect = wingGo.GetComponent<RectTransform>();
                _wingBg = wingGo.AddComponent<VectorRectGraphic>();
                _wingBg.FillColor = VectorResources.WingBg;
                _wingBg.BorderColor = Color.clear;
                _wingBg.BorderThickness = 0f;
                _wingBg.raycastTarget = true;
                ApplyWingAnchors();
                wingGo.SetActive(false);
            }

            if (!ActiveFrames.Contains(this)) ActiveFrames.Add(this);
        }

        private void ApplyCornerAnchor()
        {
            Vector2 a;
            switch (Corner)
            {
                case CornerAnchor.TopRight:    a = new Vector2(1f, 1f); break;
                case CornerAnchor.BottomLeft:  a = new Vector2(0f, 0f); break;
                case CornerAnchor.BottomRight: a = new Vector2(1f, 0f); break;
                default:                       a = new Vector2(0f, 1f); break;
            }
            RootRect.anchorMin = a;
            RootRect.anchorMax = a;
            RootRect.pivot = a;
        }

        /// <summary>
        /// Sets distance (in unscaled screen pixels from the anchored screen edges).
        /// Positive values always move inward from the assigned corner.
        /// Pass snapYToPixel=false when docking flush (0px gap) against a scaled sibling so
        /// touching edges share the exact float coordinate without 1px sub-pixel cracks or alpha overlap.
        /// </summary>
        public void SetCornerOffset(float offsetX, float offsetY, bool snapYToPixel = true)
        {
            OffsetX = offsetX;
            OffsetY = offsetY;
            if (RootRect == null) return;
            float sx = (Corner == CornerAnchor.TopRight || Corner == CornerAnchor.BottomRight) ? -offsetX : offsetX;
            float sy = (Corner == CornerAnchor.TopLeft || Corner == CornerAnchor.TopRight) ? -offsetY : offsetY;
            RootRect.anchoredPosition = new Vector2(Mathf.Round(sx), snapYToPixel ? Mathf.Round(sy) : sy);
        }

        public void SetScale(float scale)
        {
            Scale = Mathf.Clamp(scale, 0.70f, 1.35f);
            if (RootRect != null)
                RootRect.localScale = new Vector3(Scale, Scale, 1f);
        }

        public void SetCoreSize(float width, float height)
        {
            bool changed = Mathf.Abs(CoreWidth - width) > 0.1f || Mathf.Abs(CoreHeight - height) > 0.1f;
            CoreWidth = width;
            CoreHeight = height;
            if (RootRect != null)
                RootRect.sizeDelta = new Vector2(width, height);
            if (WingRect != null)
                ApplyWingAnchors();
            if (changed)
                OnCoreSizeChanged?.Invoke(this);
            if (_pointerInside && !IsScreenPointInside(Input.mousePosition))
                ClearInputLock();
        }

        public void ConfigureWing(WingExpandDir dir, float wingWidth, float wingHeight = 0f, bool alignEnd = false)
        {
            if (WingRect == null) return;
            WingDir = dir;
            WingWidth = wingWidth;
            WingHeight = wingHeight;
            WingAlignEnd = alignEnd;
            ApplyWingAnchors();
            if (_pointerInside && !IsScreenPointInside(Input.mousePosition))
                ClearInputLock();
        }

        public void SetWingOpen(bool open)
        {
            if (WingRect == null) return;
            if (IsWingOpen == open && WingRect.gameObject.activeSelf == open) return;
            IsWingOpen = open;
            ApplyWingAnchors();
            WingRect.gameObject.SetActive(open);
            if (open) transform.SetAsLastSibling();
            OnWingOpenChanged?.Invoke(open);
            if (!open && _pointerInside && !IsScreenPointInside(Input.mousePosition))
                ClearInputLock();
        }

        public void SetVisible(bool visible)
        {
            if (gameObject.activeSelf != visible)
                gameObject.SetActive(visible);
            if (!visible) ClearInputLock();
            OnCoreSizeChanged?.Invoke(this);
        }

        public void SetBoxOpacity(float opacity)
        {
            _boxOpacity = Mathf.Clamp01(opacity);
            if (_coreBg != null)
            {
                Color c = new Color(VectorResources.PanelBg.r, VectorResources.PanelBg.g, VectorResources.PanelBg.b, VectorResources.PanelBg.a * _boxOpacity);
                if (_coreBg.FillColor != c)
                {
                    _coreBg.FillColor = c;
                    _coreBg.SetVerticesDirty();
                }
            }
            if (_wingBg != null)
            {
                Color w = new Color(VectorResources.WingBg.r, VectorResources.WingBg.g, VectorResources.WingBg.b, VectorResources.WingBg.a * _boxOpacity);
                if (_wingBg.FillColor != w)
                {
                    _wingBg.FillColor = w;
                    _wingBg.SetVerticesDirty();
                }
            }
        }

        public static void SetAllBoxOpacity(float opacity)
        {
            for (int i = ActiveFrames.Count - 1; i >= 0; i--)
            {
                if (ActiveFrames[i] != null) ActiveFrames[i].SetBoxOpacity(opacity);
                else ActiveFrames.RemoveAt(i);
            }
        }

        public static void SetAllScale(float scale)
        {
            for (int i = ActiveFrames.Count - 1; i >= 0; i--)
            {
                if (ActiveFrames[i] != null) ActiveFrames[i].SetScale(scale);
                else ActiveFrames.RemoveAt(i);
            }
        }

        private void ApplyWingAnchors()
        {
            if (WingRect == null) return;

            switch (WingDir)
            {
                case WingExpandDir.Right:
                    if (WingHeight > 0.1f)
                    {
                        float ay = WingAlignEnd ? 0f : 1f;
                        WingRect.anchorMin = new Vector2(1f, ay);
                        WingRect.anchorMax = new Vector2(1f, ay);
                        WingRect.pivot = new Vector2(0f, ay);
                        WingRect.anchoredPosition = Vector2.zero;
                        WingRect.sizeDelta = new Vector2(WingWidth, WingHeight);
                    }
                    else
                    {
                        WingRect.anchorMin = new Vector2(1f, 0f);
                        WingRect.anchorMax = new Vector2(1f, 1f);
                        WingRect.pivot = new Vector2(0f, 0.5f);
                        WingRect.anchoredPosition = Vector2.zero;
                        WingRect.sizeDelta = new Vector2(WingWidth, 0f);
                    }
                    break;

                case WingExpandDir.Left:
                    if (WingHeight > 0.1f)
                    {
                        float ay = WingAlignEnd ? 0f : 1f;
                        WingRect.anchorMin = new Vector2(0f, ay);
                        WingRect.anchorMax = new Vector2(0f, ay);
                        WingRect.pivot = new Vector2(1f, ay);
                        WingRect.anchoredPosition = Vector2.zero;
                        WingRect.sizeDelta = new Vector2(WingWidth, WingHeight);
                    }
                    else
                    {
                        WingRect.anchorMin = new Vector2(0f, 0f);
                        WingRect.anchorMax = new Vector2(0f, 1f);
                        WingRect.pivot = new Vector2(1f, 0.5f);
                        WingRect.anchoredPosition = Vector2.zero;
                        WingRect.sizeDelta = new Vector2(WingWidth, 0f);
                    }
                    break;

                case WingExpandDir.Down:
                    if (WingWidth > 0.1f)
                    {
                        float ax = WingAlignEnd ? 1f : 0f;
                        WingRect.anchorMin = new Vector2(ax, 0f);
                        WingRect.anchorMax = new Vector2(ax, 0f);
                        WingRect.pivot = new Vector2(ax, 1f);
                        WingRect.anchoredPosition = Vector2.zero;
                        WingRect.sizeDelta = new Vector2(WingWidth, WingHeight);
                    }
                    else
                    {
                        WingRect.anchorMin = new Vector2(0f, 0f);
                        WingRect.anchorMax = new Vector2(1f, 0f);
                        WingRect.pivot = new Vector2(0.5f, 1f);
                        WingRect.anchoredPosition = Vector2.zero;
                        WingRect.sizeDelta = new Vector2(0f, WingHeight);
                    }
                    break;

                case WingExpandDir.Up:
                    if (WingWidth > 0.1f)
                    {
                        float ax = WingAlignEnd ? 1f : 0f;
                        WingRect.anchorMin = new Vector2(ax, 1f);
                        WingRect.anchorMax = new Vector2(ax, 1f);
                        WingRect.pivot = new Vector2(ax, 0f);
                        WingRect.anchoredPosition = Vector2.zero;
                        WingRect.sizeDelta = new Vector2(WingWidth, WingHeight);
                    }
                    else
                    {
                        WingRect.anchorMin = new Vector2(0f, 1f);
                        WingRect.anchorMax = new Vector2(1f, 1f);
                        WingRect.pivot = new Vector2(0.5f, 0f);
                        WingRect.anchoredPosition = Vector2.zero;
                        WingRect.sizeDelta = new Vector2(0f, WingHeight);
                    }
                    break;
            }
        }

        private void Update()
        {
            if (_pointerInside && !Input.GetMouseButton(0) && !IsScreenPointInside(Input.mousePosition))
                ClearInputLock();
        }

        private void OnDisable() => ClearInputLock();

        private void OnDestroy()
        {
            ClearInputLock();
            ActiveFrames.Remove(this);
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            _pointerInside = true;
            // Never lock CAMERACONTROLS so PlanetariumCamera in MapView never inherits vessel rotation.
            InputLockManager.SetControlLock(ControlTypes.MAP_UI, _lockId);
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            if (!IsScreenPointInside(eventData.position))
                ClearInputLock();
        }

        private bool IsScreenPointInside(Vector2 screenPos)
        {
            if (RootRect != null && RectTransformUtility.RectangleContainsScreenPoint(RootRect, screenPos, null))
                return true;
            if (IsWingOpen && WingRect != null && WingRect.gameObject.activeInHierarchy &&
                RectTransformUtility.RectangleContainsScreenPoint(WingRect, screenPos, null))
                return true;
            return false;
        }

        private void ClearInputLock()
        {
            if (_pointerInside)
            {
                _pointerInside = false;
                InputLockManager.RemoveControlLock(_lockId);
            }
        }
    }
}
