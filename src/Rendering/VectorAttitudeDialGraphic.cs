using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace VectorHUD.Rendering
{
    public enum AttitudeDialKind
    {
        Heading = 0, // 0..360 compass circle (N top, E right, S bottom, W left)
        Pitch   = 1, // -90..+90 right-opening semicircle arc
        Roll    = 2  // -180..+180 horizontal bank bar
    }

    /// <summary>
    /// Pure-vector interactive HDG compass dial, PIT semicircle arc, and ROL bank bar
    /// matching nav-control.html (DESIGN_GUIDE.md):
    /// - Zero jump on click (relative-delta drag only, 3px deadzone).
    /// - Fine low sensitivity (0.35 deg/px HDG/ROL, 0.30 deg/px PIT; hold Shift for 1/3 fine-tune).
    /// - Double-click ROL bar to reset roll to 0 deg.
    /// - Zero GC allocation inside OnPopulateMesh.
    /// </summary>
    public sealed class VectorAttitudeDialGraphic : MaskableGraphic, IBeginDragHandler, IDragHandler, IPointerClickHandler
    {
        public AttitudeDialKind Kind = AttitudeDialKind.Heading;
        public float AngleDegrees = 0f;
        public Color ActiveColor = VectorResources.Accent;

        public Action<float> OnDeltaDegrees;
        public Action OnDoubleClick;

        private Vector2 _dragOrigin;
        private Vector2 _lastPointer;
        private bool _pastDeadzone;

        public void SetState(float degrees, Color accent)
        {
            if (Mathf.Abs(AngleDegrees - degrees) > 0.01f || ActiveColor != accent)
            {
                AngleDegrees = degrees;
                ActiveColor = accent;
                SetVerticesDirty();
            }
        }

        public void OnBeginDrag(PointerEventData eventData)
        {
            _dragOrigin = eventData.position;
            _lastPointer = eventData.position;
            _pastDeadzone = false;
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (!_pastDeadzone)
            {
                if ((eventData.position - _dragOrigin).magnitude < 3f)
                    return;
                _pastDeadzone = true;
                _lastPointer = eventData.position;
                return;
            }

            Vector2 d = eventData.position - _lastPointer;
            _lastPointer = eventData.position;

            bool fine = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            float deltaDeg;
            if (Kind == AttitudeDialKind.Pitch)
                deltaDeg = d.y * (fine ? 0.10f : 0.30f);
            else
                deltaDeg = d.x * (fine ? 0.12f : 0.35f);

            if (Mathf.Abs(deltaDeg) > 0.0001f)
                OnDeltaDegrees?.Invoke(deltaDeg);
        }

        public void OnPointerClick(PointerEventData eventData)
        {
            if (eventData.clickCount == 2)
                OnDoubleClick?.Invoke();
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            Rect r = GetPixelAdjustedRect();
            if (r.width <= 2f || r.height <= 2f) return;

            switch (Kind)
            {
                case AttitudeDialKind.Heading: DrawHeadingDial(vh, r); break;
                case AttitudeDialKind.Pitch:   DrawPitchArc(vh, r); break;
                case AttitudeDialKind.Roll:    DrawRollBar(vh, r); break;
            }
        }

        private void DrawHeadingDial(VertexHelper vh, Rect r)
        {
            Vector2 c = new Vector2(r.center.x, r.center.y + 4f);
            float rad = Mathf.Min(r.width, r.height - 14f) * 0.40f;

            Color ringCol = new Color(1f, 1f, 1f, 0.24f);
            Color tickCol = new Color(1f, 1f, 1f, 0.28f);
            Color majCol  = new Color(1f, 1f, 1f, 0.55f);

            // Outer ring (36 segments)
            DrawArc(vh, c, rad, 0f, 360f, 36, 1.0f, ringCol);

            // 24 ticks (every 15 deg); North tick highlighted red
            for (int i = 0; i < 24; i++)
            {
                float compassDeg = i * 15f;
                float mathRad = (90f - compassDeg) * Mathf.Deg2Rad;
                Vector2 dir = new Vector2(Mathf.Cos(mathRad), Mathf.Sin(mathRad));
                bool cardinal = (i % 6) == 0;
                float len = cardinal ? 4.5f : 2.3f;
                Color tc = (i == 0) ? VectorResources.Danger : (cardinal ? majCol : tickCol);
                VectorRectGraphic.AddLine(vh, c + dir * (rad - len), c + dir * rad, cardinal ? 1.4f : 0.9f, tc);
            }

            // Active heading needle + tip dot + white center pivot
            float hRad = (90f - AngleDegrees) * Mathf.Deg2Rad;
            Vector2 tip = c + new Vector2(Mathf.Cos(hRad), Mathf.Sin(hRad)) * (rad - 1.5f);
            VectorRectGraphic.AddLine(vh, c, tip, 1.8f, ActiveColor);
            DrawDisk(vh, tip, 2.8f, 10, ActiveColor);
            DrawDisk(vh, c, 2.2f, 10, VectorResources.Fg);
        }

        private void DrawPitchArc(VertexHelper vh, Rect r)
        {
            Vector2 c = new Vector2(r.xMin + r.width * 0.28f, r.center.y + 4f);
            float rad = Mathf.Min(r.width * 0.54f, (r.height - 16f) * 0.44f);

            Color ringCol = new Color(1f, 1f, 1f, 0.24f);
            Color tickCol = new Color(1f, 1f, 1f, 0.34f);
            Color majCol  = new Color(1f, 1f, 1f, 0.55f);

            // Semicircle from -90 deg to +90 deg
            DrawArc(vh, c, rad, -90f, 90f, 24, 1.0f, ringCol);

            // Horizontal 0-deg reference line
            VectorRectGraphic.AddLine(vh, c, c + new Vector2(rad, 0f), 0.9f, new Color(1f, 1f, 1f, 0.20f));

            // Ticks every 15 deg from -90 to +90
            for (int deg = -90; deg <= 90; deg += 15)
            {
                float radA = deg * Mathf.Deg2Rad;
                Vector2 dir = new Vector2(Mathf.Cos(radA), Mathf.Sin(radA));
                bool major = (deg % 45) == 0;
                float len = major ? 4.5f : 2.3f;
                VectorRectGraphic.AddLine(vh, c + dir * (rad - len), c + dir * rad, major ? 1.4f : 0.9f, major ? majCol : tickCol);
            }

            // Active pitch needle + tip dot + white pivot
            float pRad = Mathf.Clamp(AngleDegrees, -90f, 90f) * Mathf.Deg2Rad;
            Vector2 tip = c + new Vector2(Mathf.Cos(pRad), Mathf.Sin(pRad)) * (rad - 1.5f);
            VectorRectGraphic.AddLine(vh, c, tip, 1.8f, ActiveColor);
            DrawDisk(vh, tip, 2.8f, 10, ActiveColor);
            DrawDisk(vh, c, 2.2f, 10, VectorResources.Fg);
        }

        private void DrawRollBar(VertexHelper vh, Rect r)
        {
            float y = r.center.y;
            float x0 = r.xMin + 6f;
            float x1 = r.xMax - 6f;
            float mid = (x0 + x1) * 0.5f;

            // Main baseline
            VectorRectGraphic.AddQuad(vh, x0, y - 0.6f, x1, y + 0.6f, new Color(1f, 1f, 1f, 0.24f));

            // Ticks at -180, -90, 0, +90, +180
            for (int i = -2; i <= 2; i++)
            {
                float tx = Mathf.Lerp(x0, x1, (i + 2) * 0.25f);
                float hh = i == 0 ? 4.5f : 2.6f;
                VectorRectGraphic.AddQuad(vh, tx - 0.55f, y - hh, tx + 0.55f, y + hh, new Color(1f, 1f, 1f, i == 0 ? 0.55f : 0.28f));
            }

            // Active roll fill segment from 0 to AngleDegrees (-180..+180)
            float norm = Mathf.Clamp(AngleDegrees / 180f, -1f, 1f);
            float px = Mathf.Lerp(x0, x1, (norm + 1f) * 0.5f);
            if (Mathf.Abs(px - mid) > 0.5f)
            {
                float lo = Mathf.Min(mid, px);
                float hi = Mathf.Max(mid, px);
                VectorRectGraphic.AddQuad(vh, lo, y - 1.1f, hi, y + 1.1f, new Color(ActiveColor.r, ActiveColor.g, ActiveColor.b, 0.65f));
            }

            // Knob dot
            DrawDisk(vh, new Vector2(px, y), 3.4f, 10, ActiveColor);
        }

        private static void DrawArc(VertexHelper vh, Vector2 center, float radius, float startDeg, float endDeg, int segs, float width, Color col)
        {
            float step = (endDeg - startDeg) / segs;
            for (int i = 0; i < segs; i++)
            {
                float a0 = (startDeg + i * step) * Mathf.Deg2Rad;
                float a1 = (startDeg + (i + 1) * step) * Mathf.Deg2Rad;
                VectorRectGraphic.AddLine(vh,
                    center + new Vector2(Mathf.Cos(a0), Mathf.Sin(a0)) * radius,
                    center + new Vector2(Mathf.Cos(a1), Mathf.Sin(a1)) * radius,
                    width, col);
            }
        }

        private static void DrawDisk(VertexHelper vh, Vector2 center, float radius, int segs, Color col)
        {
            for (int i = 0; i < segs; i++)
            {
                float a0 = (i / (float)segs) * Mathf.PI * 2f;
                float a1 = ((i + 1) / (float)segs) * Mathf.PI * 2f;
                VectorRectGraphic.AddTriangle(vh,
                    center,
                    center + new Vector2(Mathf.Cos(a0), Mathf.Sin(a0)) * radius,
                    center + new Vector2(Mathf.Cos(a1), Mathf.Sin(a1)) * radius,
                    col);
            }
        }
    }
}
