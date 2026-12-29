using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using VectorHUD.Rendering;

namespace VectorHUD.Windowing
{
    /// <summary>
    /// Shared fixed-height, header-draggable floating popup window enforcing DESIGN_GUIDE.md:
    /// - Fixed width & height (0px cursor drift on tab/operation switches).
    /// - Always draggable via top header bar (ignoring inner buttons/tabs).
    /// - Clamped inside screen bounds, remembers dragged position, click-to-focus front layering.
    /// - Safe hover InputLockManager guard.
    /// </summary>
    public sealed class PopupFrame : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler
    {
        public RectTransform RootRect { get; private set; }
        public RectTransform HeaderRect { get; private set; }
        public RectTransform BodyRect { get; private set; }
        public RectTransform FooterRect { get; private set; }
        public bool IsOpen => gameObject.activeSelf;

        public event Action OnClosed;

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
            popup.Initialize(id, width, height, headerH, footerH);
            go.SetActive(false);
            return popup;
        }

        private void Initialize(string id, float width, float height, float headerH, float footerH)
        {
            _lockId = "VectorHUD_Popup_" + id;
            RootRect = GetComponent<RectTransform>();
            VectorResources.SetTopLeft(RootRect, 100f, 100f, width, height);

            _bg = VectorResources.CreatePanel("PopupBg", transform, new Color(0.039f, 0.051f, 0.071f, 0.98f), VectorResources.LineStrong, 1f, true);
            VectorResources.Stretch(_bg.rectTransform);

            // Header bar (drag handle!)
            var headBg = VectorResources.CreatePanel("Header", transform, VectorResources.Surface1, VectorResources.Line, 1f, true);
            headBg.BorderTop = false; headBg.BorderLeft = false; headBg.BorderRight = false;
            HeaderRect = headBg.rectTransform;
            HeaderRect.anchorMin = new Vector2(0f, 1f);
            HeaderRect.anchorMax = new Vector2(1f, 1f);
            HeaderRect.pivot = new Vector2(0.5f, 1f);
            HeaderRect.anchoredPosition = Vector2.zero;
            HeaderRect.sizeDelta = new Vector2(0f, headerH);

            var dragProxy = headBg.gameObject.AddComponent<HeaderDragProxy>();
            dragProxy.Owner = this;

            // Close '×' button on top-right of header
            VectorResources.CreateButton("CloseBtn", HeaderRect, "×", 13f, Hide, out var closeBg, out var closeLbl);
            VectorResources.SetButtonStyle(closeBg, closeLbl, Color.clear, Color.clear, VectorResources.FgMuted);
            var crt = closeBg.rectTransform;
            crt.anchorMin = new Vector2(1f, 0.5f);
            crt.anchorMax = new Vector2(1f, 0.5f);
            crt.pivot = new Vector2(1f, 0.5f);
            crt.anchoredPosition = new Vector2(-4f, 0f);
            crt.sizeDelta = new Vector2(20f, 20f);

            // Footer bar (optional if footerH > 0)
            if (footerH > 0f)
            {
                var footBg = VectorResources.CreatePanel("Footer", transform, VectorResources.Surface1, VectorResources.Line, 1f, true);
                footBg.BorderBottom = false; footBg.BorderLeft = false; footBg.BorderRight = false;
                FooterRect = footBg.rectTransform;
                FooterRect.anchorMin = new Vector2(0f, 0f);
                FooterRect.anchorMax = new Vector2(1f, 0f);
                FooterRect.pivot = new Vector2(0.5f, 0f);
                FooterRect.anchoredPosition = Vector2.zero;
                FooterRect.sizeDelta = new Vector2(0f, footerH);
            }

            // Middle body container
            var bodyGo = VectorResources.CreateUIObject("Body", transform);
            BodyRect = bodyGo.GetComponent<RectTransform>();
            VectorResources.Stretch(BodyRect, 8f, headerH + 6f, 8f, footerH > 0f ? footerH + 6f : 6f);
        }

        public void Show()
        {
            gameObject.SetActive(true);
            if (!_posInitialized)
            {
                float cx = Mathf.Round((Screen.width - RootRect.sizeDelta.x) * 0.5f);
                float cy = Mathf.Round((Screen.height - RootRect.sizeDelta.y) * 0.5f);
                RootRect.anchoredPosition = new Vector2(cx, -cy);
                _posInitialized = true;
            }
            Clamp();
            BringToFront();
        }

        public void Hide()
        {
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
            _bg.BorderColor = dragging ? VectorResources.Accent : VectorResources.LineStrong;
            _bg.SetVerticesDirty();
        }

        private void Clamp()
        {
            float maxX = Mathf.Max(0f, Screen.width - RootRect.sizeDelta.x);
            float maxY = Mathf.Max(0f, Screen.height - RootRect.sizeDelta.y);
            float x = Mathf.Clamp(RootRect.anchoredPosition.x, 0f, maxX);
            float topY = Mathf.Clamp(-RootRect.anchoredPosition.y, 0f, maxY);
            RootRect.anchoredPosition = new Vector2(Mathf.Round(x), -Mathf.Round(topY));
        }

        public void OnPointerDown(PointerEventData eventData) => BringToFront();

        public void OnPointerEnter(PointerEventData eventData)
        {
            _pointerInside = true;
            // Never lock ControlTypes.CAMERACONTROLS in Flight/MapView: stock KSP's
            // PlanetariumCamera.LateUpdate() skips resetting pivot.rotation while CAMERACONTROLS
            // is locked (without ControlTypes.All), leaving the Map camera parented to
            // vessel.mapObject (ScaledMovement) so vessel roll/pitch/yaw rotates the Map View!
            // Scroll-wheel zoom and part clicks are already blocked natively via uGUI
            // EventSystem.current.IsPointerOverGameObject().
            InputLockManager.SetControlLock(ControlTypes.MAP_UI, _lockId);
        }

        public void OnPointerExit(PointerEventData eventData) => ClearLock();

        private void Update()
        {
            if (_pointerInside && !Input.GetMouseButton(0) &&
                (RootRect == null || !RectTransformUtility.RectangleContainsScreenPoint(RootRect, Input.mousePosition, null)))
            {
                ClearLock();
            }
        }

        private void OnDisable() => ClearLock();
        private void OnDestroy() => ClearLock();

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
