using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Tarsiege
{
    /// <summary>
    /// Blender-style modal transform gizmo drawn in screen space over the game
    /// view. G grabs, R rotates, X/Y/Z constrain to an axis, Shift is precision,
    /// left-click or Enter confirms, right-click or Esc cancels and restores.
    ///
    /// Screen-space projection rather than 3D handle geometry: the gizmo must sit
    /// on top of a viewmodel that is centimetres from the near plane, where real
    /// 3D handles would be clipped or buried inside the gun.
    /// </summary>
    public sealed class PoseGizmo
    {
#if UNITY_EDITOR
        public enum Mode { None, Move, Rotate }

        public enum Space { Camera, World, Gun }

        const float AxisPixels = 74f;
        const float RingPixels = 58f;

        static Texture2D _pixel;

        Mode _mode;
        int _axis = -1;             // -1 free, 0/1/2 = X/Y/Z of the active space
        Vector2 _startMouse;
        Vector2 _lastMouse;
        Vector3 _accumulatedPosition;
        Vector3 _accumulatedEuler;

        public Mode Active => _mode;
        public Space GizmoSpace { get; set; } = Space.Camera;
        public int Axis => _axis;
        public Vector3 AccumulatedPosition => _accumulatedPosition;
        public Vector3 AccumulatedEuler => _accumulatedEuler;

        /// <summary>Axis frame the gizmo operates in for the current space.</summary>
        public Quaternion Frame(Camera camera, Transform gun)
        {
            switch (GizmoSpace)
            {
                case Space.World: return Quaternion.identity;
                case Space.Gun:
                    return gun != null ? gun.rotation : Quaternion.identity;
                default:
                    return camera != null ? camera.transform.rotation
                                          : Quaternion.identity;
            }
        }

        public string StatusLine()
        {
            if (_mode == Mode.None) return "";
            string axis = _axis < 0 ? "free" : ("XYZ"[_axis]).ToString();
            string amount = _mode == Mode.Move
                ? Format(_accumulatedPosition * 100f) + " cm"
                : Format(_accumulatedEuler) + "°";
            return _mode.ToString().ToUpperInvariant() + " [" + GizmoSpace + "/" +
                   axis + "]  " + amount +
                   "   (X/Y/Z axis · Shift slow · click=OK · Esc=cancel)";
        }

        public void Begin(Mode mode, Vector2 mouse)
        {
            _mode = mode;
            _axis = -1;
            _startMouse = mouse;
            _lastMouse = mouse;
            _accumulatedPosition = Vector3.zero;
            _accumulatedEuler = Vector3.zero;
        }

        public void SetAxis(int axis) => _axis = _axis == axis ? -1 : axis;

        public void Stop()
        {
            _mode = Mode.None;
            _axis = -1;
            _accumulatedPosition = Vector3.zero;
            _accumulatedEuler = Vector3.zero;
        }

        /// <summary>
        /// Converts this frame's mouse motion into a world-space translation or a
        /// frame-space euler delta. Returns false when nothing moved.
        /// </summary>
        public bool Poll(Camera camera, Vector3 jointWorld, Quaternion frame,
            Vector2 mouse, bool precision,
            out Vector3 worldPositionDelta, out Vector3 frameEulerDelta)
        {
            worldPositionDelta = Vector3.zero;
            frameEulerDelta = Vector3.zero;
            if (_mode == Mode.None || camera == null) return false;

            Vector2 delta = mouse - _lastMouse;
            _lastMouse = mouse;
            if (delta.sqrMagnitude < 1e-6f) return false;
            // A cursor warp (alt-tab, window focus, a programmatic start point)
            // must not translate the joint a kilometre on one frame.
            const float maxPixelsPerFrame = 220f;
            if (delta.sqrMagnitude > maxPixelsPerFrame * maxPixelsPerFrame)
                return false;
            float scale = precision ? .2f : 1f;

            if (_mode == Mode.Move)
            {
                if (_axis < 0)
                {
                    // Free move slides along the camera plane, which is what the
                    // eye expects when dragging something on screen.
                    float perPixel = MetersPerPixel(camera, jointWorld);
                    worldPositionDelta =
                        camera.transform.right * (delta.x * perPixel * scale) +
                        camera.transform.up * (delta.y * perPixel * scale);
                }
                else
                {
                    Vector3 axis = frame * AxisVector(_axis);
                    Vector2 screenAxis = ScreenDirection(camera, jointWorld, axis,
                        out float pixelsPerMeter);
                    if (pixelsPerMeter < 1e-3f) return false;
                    float along = Vector2.Dot(delta, screenAxis);
                    worldPositionDelta = axis * (along / pixelsPerMeter * scale);
                }
                _accumulatedPosition += InverseFrame(frame, worldPositionDelta);
                return true;
            }

            Vector3 jointScreen = camera.WorldToScreenPoint(jointWorld);
            if (jointScreen.z <= 0f) return false;
            Vector2 pivot = new Vector2(jointScreen.x, jointScreen.y);
            Vector2 previous = mouse - delta - pivot;
            Vector2 current = mouse - pivot;
            if (previous.sqrMagnitude < 4f || current.sqrMagnitude < 4f) return false;
            float degrees = Vector2.SignedAngle(previous, current) * scale;

            int axisIndex = _axis < 0 ? 2 : _axis;
            Vector3 rotationAxis = _axis < 0
                ? camera.transform.forward
                : frame * AxisVector(axisIndex);
            // Screen angle is measured counter-clockwise; a rotation axis pointing
            // away from the viewer has to flip so the model follows the cursor.
            if (Vector3.Dot(rotationAxis, camera.transform.forward) > 0f)
                degrees = -degrees;

            Vector3 localAxis = _axis < 0
                ? InverseFrame(frame, camera.transform.forward).normalized
                : AxisVector(axisIndex);
            frameEulerDelta = localAxis * degrees;
            _accumulatedEuler += frameEulerDelta;
            return true;
        }

        // ------------------------------------------------------------- drawing

        public void Draw(Camera camera, Vector3 jointWorld, Quaternion frame,
            bool pinned, string label)
        {
            if (camera == null) return;
            Vector3 screen = camera.WorldToScreenPoint(jointWorld);

            // Elbows are SUPPOSED to sit below the frame, so the selected joint is
            // routinely off-screen. Clamp the marker to the edge instead of hiding
            // it: the modal math never needed the joint visible, only the user did.
            bool behind = screen.z <= 0f;
            if (behind) screen = -screen;
            Vector2 origin = ToGui(screen);
            bool offScreen = behind || origin.x < 8f || origin.x > Screen.width - 8f ||
                             origin.y < 8f || origin.y > Screen.height - 8f;
            if (offScreen)
            {
                Vector2 clamped = new Vector2(
                    Mathf.Clamp(origin.x, 26f, Screen.width - 26f),
                    Mathf.Clamp(origin.y, 26f, Screen.height - 26f));
                Vector2 toward = (origin - clamped).sqrMagnitude > 1f
                    ? (origin - clamped).normalized : Vector2.down;
                Color edge = pinned ? new Color(1f, .78f, .2f, .9f)
                                    : new Color(.6f, .8f, 1f, .8f);
                Line(clamped, clamped + toward * 16f, edge, 3f);
                DrawDot(clamped, 6f, edge);
                GUI.color = edge;
                GUI.Label(new Rect(clamped.x + 12f, clamped.y - 10f, 260f, 20f),
                    label + (pinned ? "  [PINNED]" : "") + "  (off-screen)");
                GUI.color = Color.white;
                return;
            }

            Color previousColor = GUI.color;
            if (_mode == Mode.Rotate) DrawRings(camera, jointWorld, frame, origin);
            else DrawAxes(camera, jointWorld, frame, origin);

            Color dot = pinned ? new Color(1f, .78f, .2f) : new Color(.95f, .95f, 1f);
            DrawDot(origin, pinned ? 9f : 6f, dot);
            if (pinned)
                DrawRing(origin, 13f, new Color(1f, .78f, .2f, .9f), 2f);
            if (!string.IsNullOrEmpty(label))
            {
                GUI.color = dot;
                GUI.Label(new Rect(origin.x + 14f, origin.y - 10f, 220f, 20f),
                    label + (pinned ? "  [PINNED]" : ""));
            }
            GUI.color = previousColor;
        }

        void DrawAxes(Camera camera, Vector3 jointWorld, Quaternion frame,
            Vector2 origin)
        {
            for (int i = 0; i < 3; i++)
            {
                Vector3 axis = frame * AxisVector(i);
                Vector2 direction = ScreenDirection(camera, jointWorld, axis, out _);
                if (direction.sqrMagnitude < 1e-6f) continue;
                // Screen-space Y is inverted relative to GUI space.
                Vector2 guiDirection = new Vector2(direction.x, -direction.y);
                Vector2 tip = origin + guiDirection * AxisPixels;
                Color color = _axis == i || _axis < 0
                    ? AxisColor(i, _axis == i)
                    : AxisColor(i, false) * .35f;
                Line(origin, tip, color, _axis == i ? 3.5f : 2f);
                Vector2 normal = new Vector2(-guiDirection.y, guiDirection.x);
                Line(tip, tip - guiDirection * 9f + normal * 5f, color, 2f);
                Line(tip, tip - guiDirection * 9f - normal * 5f, color, 2f);
                GUI.color = color;
                GUI.Label(new Rect(tip.x + 3f, tip.y - 9f, 16f, 18f),
                    ("XYZ"[i]).ToString());
            }
        }

        void DrawRings(Camera camera, Vector3 jointWorld, Quaternion frame,
            Vector2 origin)
        {
            for (int i = 0; i < 3; i++)
            {
                Vector3 axis = frame * AxisVector(i);
                Vector3 u = frame * AxisVector((i + 1) % 3);
                Vector3 v = frame * AxisVector((i + 2) % 3);
                float meters = RingPixels * MetersPerPixel(camera, jointWorld);
                Color color = _axis == i || _axis < 0
                    ? AxisColor(i, _axis == i)
                    : AxisColor(i, false) * .35f;
                const int segments = 28;
                Vector2 previous = Vector2.zero;
                for (int s = 0; s <= segments; s++)
                {
                    float t = s / (float)segments * Mathf.PI * 2f;
                    Vector3 point = jointWorld +
                        (u * Mathf.Cos(t) + v * Mathf.Sin(t)) * meters;
                    Vector3 screen = camera.WorldToScreenPoint(point);
                    if (screen.z <= 0f) { previous = Vector2.zero; continue; }
                    Vector2 gui = ToGui(screen);
                    if (s > 0 && previous != Vector2.zero)
                        Line(previous, gui, color, _axis == i ? 3f : 1.8f);
                    previous = gui;
                }
            }
        }

        // -------------------------------------------------------------- helpers

        static Vector2 ToGui(Vector3 screen) =>
            new Vector2(screen.x, Screen.height - screen.y);

        static Vector3 AxisVector(int index) =>
            index == 0 ? Vector3.right : index == 1 ? Vector3.up : Vector3.forward;

        static Color AxisColor(int index, bool active)
        {
            if (active) return new Color(1f, .95f, .35f);
            return index == 0 ? new Color(1f, .35f, .35f)
                 : index == 1 ? new Color(.4f, 1f, .45f)
                              : new Color(.4f, .6f, 1f);
        }

        static Vector3 InverseFrame(Quaternion frame, Vector3 world) =>
            Quaternion.Inverse(frame) * world;

        /// <summary>Screen-space unit direction of a world axis, plus its scale.</summary>
        static Vector2 ScreenDirection(Camera camera, Vector3 origin, Vector3 axis,
            out float pixelsPerMeter)
        {
            Vector3 a = camera.WorldToScreenPoint(origin);
            Vector3 b = camera.WorldToScreenPoint(origin + axis);
            Vector2 delta = new Vector2(b.x - a.x, b.y - a.y);
            pixelsPerMeter = delta.magnitude;
            return pixelsPerMeter < 1e-4f ? Vector2.zero : delta / pixelsPerMeter;
        }

        static float MetersPerPixel(Camera camera, Vector3 point)
        {
            Vector3 screen = camera.WorldToScreenPoint(point);
            Vector3 offset = camera.ScreenToWorldPoint(
                new Vector3(screen.x + 1f, screen.y, screen.z));
            return Vector3.Distance(point, offset);
        }

        public static void Line(Vector2 a, Vector2 b, Color color, float width)
        {
            EnsurePixel();
            Matrix4x4 savedMatrix = GUI.matrix;
            Color savedColor = GUI.color;
            float angle = Mathf.Atan2(b.y - a.y, b.x - a.x) * Mathf.Rad2Deg;
            float length = Vector2.Distance(a, b);
            GUI.color = color;
            GUIUtility.RotateAroundPivot(angle, a);
            GUI.DrawTexture(new Rect(a.x, a.y - width * .5f, length, width), _pixel);
            GUI.matrix = savedMatrix;
            GUI.color = savedColor;
        }

        public static void DrawDot(Vector2 center, float radius, Color color)
        {
            EnsurePixel();
            Color saved = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(new Rect(center.x - radius, center.y - radius,
                radius * 2f, radius * 2f), _pixel);
            GUI.color = saved;
        }

        public static void DrawRing(Vector2 center, float radius, Color color,
            float width)
        {
            const int segments = 20;
            Vector2 previous = center + new Vector2(radius, 0f);
            for (int i = 1; i <= segments; i++)
            {
                float t = i / (float)segments * Mathf.PI * 2f;
                Vector2 point = center +
                    new Vector2(Mathf.Cos(t), Mathf.Sin(t)) * radius;
                Line(previous, point, color, width);
                previous = point;
            }
        }

        static void EnsurePixel()
        {
            if (_pixel != null) return;
            _pixel = new Texture2D(1, 1);
            _pixel.SetPixel(0, 0, Color.white);
            _pixel.Apply();
            _pixel.hideFlags = HideFlags.HideAndDontSave;
        }

        static string Format(Vector3 value) =>
            "(" + value.x.ToString("0.0") + ", " + value.y.ToString("0.0") +
            ", " + value.z.ToString("0.0") + ")";
#endif
    }
}
