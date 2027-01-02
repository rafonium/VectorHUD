using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using VectorHUD.Rendering;

namespace VectorHUD.Windowing
{
    /// <summary>
    /// Shared fixed-height, header-draggable floating popup window enforcing DESIGN_GUIDE.md:
    /// - Fixed width & height (0px cursor drift on tab/operation switches).
    /// - Scales cleanly with global UI MasterScale while staying clamped in screen bounds.
    /// - Always draggable via top header bar (ignoring inner buttons/tabs).
    /// - Clamped inside screen bounds, remembers dragged position, click-to-focus front layering.
    /// - Safe hover InputLockManager guard.
    /// </summary>
    public sealed class PopupFrame : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler
    {
        public static readonly List<PopupFrame> ActivePopups = new List<PopupFrame>();
        private static float _globalScale = 1f;

        public RectTransform RootRect { get; private set; }
        public RectTransform HeaderRect { get; private set; }
        public RectTransform BodyRect { get; private set; }
        public RectTransform FooterRect { get; private set; }
        public float Scale { get; private set; } = 1f;
        public bool IsEmbedded { get; private set; }
        public bool IsOpen => IsEmbedded ? gameObject.activeInHierarchy : gameObject.activeSelf;

        public event Action OnClosed;
        public Action OnRequestHostShow;
        public Action OnRequestHostHide;

        private VectorRectGraphic _bg;
        private string _lockId;
        private bool _pointerInside;
        private bool _posInitialized;

        public static PopupFrame Create(string id, Transform canvasRoot, float width, float height, float headerH = 26f, float footerH = 28f)
        {
            var go = VectorResources.CreateUIObject("Popup_" + id, canvasRoot);
            var subCanvas = go.AddComponent<Canvas>();
            subCanvas.overrideSorting = true;
            subCanvas.sortingOrder = 100;
            go.AddComponent<GraphicRaycaster>();

            var popup = go.AddComponent<PopupFrame>();
            popup.Initialize(id, width, height, headerH, footerH, embedded: false);
            popup.SetScale(_globalScale);
            go.SetActive(false);
            return popup;
        }

        /// <summary>
        /// Creates a non-floating embedded pane inside a parent unified PopupFrame (e.g. FMC).
        /// Shares the parent's Canvas, drag header, scaling, and InputLockManager with zero duplicate chrome.
        /// </summary>
        public static PopupFrame CreateEmbedded(string id, Transform hostParent, float width, float height, float headerH = 24f, float footerH = 26f)
        {
            var go = VectorResources.CreateUIObject("Emb_" + id, hostParent);
            var popup = go.AddComponent<PopupFrame>();
            popup.Initialize(id, width, height, headerH, footerH, embedded: true);
            return popup;
        }

        public static void SetAllScale(float scale, PopupFrame except = null)
        {
            _globalScale = Mathf.Clamp(scale, 0.70f, 1.35f);
            for (int i = ActivePopups.Count - 1; i >= 0; i--)
            {
                if (ActivePopups[i] != null)
                {
                    if (ActivePopups[i] != except)
                        ActivePopups[i].SetScale(_globalScale);
                }
                else ActivePopups.RemoveAt(i);
            }
        }

        public void SetScale(float scale)
        {
            Scale = Mathf.Clamp(scale, 0.70f, 1.35f);
            if (RootRect != null)
            {
                RootRect.localScale = new Vector3(Scale, Scale, 1f);
                if (_posInitialized) Clamp();
            }
        }

        /// <summary>
        /// Resizes the popup while keeping its top-left header anchored in place (0 px tab-bar cursor drift).
        /// </summary>
        public void SetSize(float width, float height)
        {
            if (RootRect == null) return;
            RootRect.sizeDelta = new Vector2(width, height);
            if (_posInitialized) Clamp();
        }

        private void Initialize(string id, float width, float height, float headerH, float footerH, bool embedded)
        {
            IsEmbedded = embedded;
            _lockId = "VectorHUD_Popup_" + id;
            RootRect = GetComponent<RectTransform>();
            VectorResources.SetTopLeft(RootRect, embedded ? 0f : 100f, embedded ? 0f : 100f, width, height);

            if (!embedded)
            {
                _bg = VectorResources.CreatePanel("PopupBg", transform, VectorResources.PopupBg, Color.clear, 1f, true);
                VectorResources.Stretch(_bg.rectTransform);
            }

            if (headerH > 0f)
            {
                var headBg = VectorResources.CreatePanel("Header", transform, VectorResources.Surface1, Color.clear, 0f, !embedded);
                HeaderRect = headBg.rectTransform;
                HeaderRect.anchorMin = new Vector2(0f, 1f);
                HeaderRect.anchorMax = new Vector2(1f, 1f);
                HeaderRect.pivot = new Vector2(0.5f, 1f);
                HeaderRect.anchoredPosition = Vector2.zero;
                HeaderRect.sizeDelta = new Vector2(0f, headerH);

                if (!embedded)
                {
                    var dragProxy = headBg.gameObject.AddComponent<HeaderDragProxy>();
                    dragProxy.Owner = this;

                    VectorResources.CreateButton("CloseBtn", HeaderRect, "×", 13f, Hide, out var closeBg, out var closeLbl);
                    VectorResources.SetButtonStyle(closeBg, closeLbl, Color.clear, Color.clear, VectorResources.FgMuted);
                    var crt = closeBg.rectTransform;
                    crt.anchorMin = new Vector2(1f, 0.5f);
                    crt.anchorMax = new Vector2(1f, 0.5f);
                    crt.pivot = new Vector2(1f, 0.5f);
                    crt.anchoredPosition = new Vector2(-4f, 0f);
                    crt.sizeDelta = new Vector2(20f, 20f);
                }
            }

            if (footerH > 0f)
            {
                var footBg = VectorResources.CreatePanel("Footer", transform, VectorResources.Surface1, Color.clear, 0f, !embedded);
                FooterRect = footBg.rectTransform;
                FooterRect.anchorMin = new Vector2(0f, 0f);
                FooterRect.anchorMax = new Vector2(1f, 0f);
                FooterRect.pivot = new Vector2(0.5f, 0f);
                FooterRect.anchoredPosition = Vector2.zero;
                FooterRect.sizeDelta = new Vector2(0f, footerH);
            }

            var bodyGo = VectorResources.CreateUIObject("Body", transform);
            BodyRect = bodyGo.GetComponent<RectTransform>();
            float topPad = headerH > 0f ? headerH + 6f : 4f;
            float botPad = footerH > 0f ? footerH + 6f : 4f;
            VectorResources.Stretch(BodyRect, 8f, topPad, 8f, botPad);

            if (!embedded && !ActivePopups.Contains(this)) ActivePopups.Add(this);
        }

        public void Show()
        {
            if (IsEmbedded)
            {
                OnRequestHostShow?.Invoke();
                return;
            }
            gameObject.SetActive(true);
            if (!_posInitialized)
            {
                float effW = RootRect.sizeDelta.x * Scale;
                float effH = RootRect.sizeDelta.y * Scale;
                float cx = Mathf.Round((Screen.width - effW) * 0.5f);
                float cy = Mathf.Round((Screen.height - effH) * 0.5f);
                RootRect.anchoredPosition = new Vector2(cx, -cy);
                _posInitialized = true;
            }
            Clamp();
            BringToFront();
        }

        public void Hide()
        {
            if (IsEmbedded)
            {
                OnRequestHostHide?.Invoke();
                return;
            }
            ClearLock();
            if (gameObject.activeSelf)
            {
                gameObject.SetActive(false);
                OnClosed?.Invoke();
            }
        }

        public void Toggle()
        {
            if (IsOpen) Hide(); else Show();
        }

        public void BringToFront()
        {
            transform.SetAsLastSibling();
        }

        internal void DragBy(Vector2 delta)
        {
            RootRect.anchoredPosition += delta;
            Clamp();
        }

        internal void SetDragVisual(bool dragging)
        {
            _bg.BorderColor = dragging ? VectorResources.Accent : Color.clear;
            _bg.SetVerticesDirty();
        }

        private void Clamp()
        {
            float effW = RootRect.sizeDelta.x * Scale;
            float effH = RootRect.sizeDelta.y * Scale;
            float maxX = Mathf.Max(0f, Screen.width - effW);
            float maxY = Mathf.Max(0f, Screen.height - effH);
            float x = Mathf.Clamp(RootRect.anchoredPosition.x, 0f, maxX);
            float topY = Mathf.Clamp(-RootRect.anchoredPosition.y, 0f, maxY);
            RootRect.anchoredPosition = new Vector2(Mathf.Round(x), -Mathf.Round(topY));
        }

        public void OnPointerDown(PointerEventData eventData) { if (!IsEmbedded) BringToFront(); }

        public void OnPointerEnter(PointerEventData eventData)
        {
            if (IsEmbedded) return;
            _pointerInside = true;
            InputLockManager.SetControlLock(ControlTypes.MAP_UI, _lockId);
        }

        public void OnPointerExit(PointerEventData eventData) { if (!IsEmbedded) ClearLock(); }

        private void Update()
        {
            if (IsEmbedded) return;
            if (_pointerInside && !Input.GetMouseButton(0) &&
                (RootRect == null || !RectTransformUtility.RectangleContainsScreenPoint(RootRect, Input.mousePosition, null)))
            {
                ClearLock();
            }
        }

        private void OnDisable() => ClearLock();
        private void OnDestroy()
        {
            ClearLock();
            ActivePopups.Remove(this);
        }

        private void ClearLock()
        {
            if (_pointerInside)
            {
                _pointerInside = false;
                InputLockManager.RemoveControlLock(_lockId);
            }
        }

        /// <summary>
        /// Creates a ScrollRect with a 3px floating overlay scrollbar (0px layout footprint — DESIGN_GUIDE.md).
        /// </summary>
        public static ScrollRect CreateOverlayScrollView(Transform parent, out RectTransform content)
        {
            var vpGo = VectorResources.CreateUIObject("ScrollViewport", parent);
            var vpRt = vpGo.GetComponent<RectTransform>();
            VectorResources.Stretch(vpRt);
            vpGo.AddComponent<RectMask2D>();
            var vpImg = vpGo.AddComponent<Image>();
            vpImg.color = Color.clear;
            vpImg.raycastTarget = true;

            var contentGo = VectorResources.CreateUIObject("ScrollContent", vpGo.transform);
            content = contentGo.GetComponent<RectTransform>();
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.anchoredPosition = Vector2.zero;
            content.sizeDelta = new Vector2(0f, 0f);

            var vlg = contentGo.AddComponent<VerticalLayoutGroup>();
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            vlg.spacing = 3f;
            vlg.padding = new RectOffset(0, 5, 0, 0);

            var csf = contentGo.AddComponent<ContentSizeFitter>();
            csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            // Floating 3px overlay scrollbar on right edge (0px layout shift)
            var sbGo = VectorResources.CreateUIObject("OverlayScrollBar", vpGo.transform);
            var sbRt = sbGo.GetComponent<RectTransform>();
            sbRt.anchorMin = new Vector2(1f, 0f);
            sbRt.anchorMax = new Vector2(1f, 1f);
            sbRt.pivot = new Vector2(1f, 0.5f);
            sbRt.offsetMin = new Vector2(-3f, 2f);
            sbRt.offsetMax = new Vector2(0f, -2f);

            var handleArea = VectorResources.CreateUIObject("SlidingArea", sbGo.transform);
            VectorResources.Stretch(handleArea.GetComponent<RectTransform>());
            var handleImg = VectorResources.CreatePanel("Handle", handleArea.transform, new Color(1f, 1f, 1f, 0.22f), Color.clear, 0f, false);
            VectorResources.Stretch(handleImg.rectTransform);

            var sb = sbGo.AddComponent<Scrollbar>();
            sb.direction = Scrollbar.Direction.BottomToTop;
            sb.handleRect = handleImg.rectTransform;

            var sr = vpGo.AddComponent<ScrollRect>();
            sr.viewport = vpRt;
            sr.content = content;
            sr.horizontal = false;
            sr.vertical = true;
            sr.movementType = ScrollRect.MovementType.Clamped;
            sr.scrollSensitivity = 24f;
            sr.verticalScrollbar = sb;
            sr.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
            return sr;
        }

        private sealed class HeaderDragProxy : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
        {
            public PopupFrame Owner;
            private Vector2 _lastPos;

            public void OnBeginDrag(PointerEventData eventData)
            {
                _lastPos = eventData.position;
                Owner.BringToFront();
                Owner.SetDragVisual(true);
            }

            public void OnDrag(PointerEventData eventData)
            {
                Vector2 delta = eventData.position - _lastPos;
                _lastPos = eventData.position;
                Owner.DragBy(delta);
            }

            public void OnEndDrag(PointerEventData eventData) => Owner.SetDragVisual(false);
        }
    }
}
