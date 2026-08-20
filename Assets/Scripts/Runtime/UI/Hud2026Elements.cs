using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace Tarsiege
{
    /// <summary>Shared geometry and palette for the 2026 combat HUD.</summary>
    public static class Hud2026Layout
    {
        public const float SafeMargin = 36f;
        public const float CornerInstrumentSize = 176f;
        public const float CornerOpticalTop = 34f;
        public const float Stroke = 2f;
        public const float GlassAlpha = 0.12f;

        public static readonly Color Ice = new Color32(0xE9, 0xF8, 0xFF, 0xFF);
        public static readonly Color Cyan = new Color32(0x32, 0xD7, 0xFF, 0xFF);
        public static readonly Color Mint = new Color32(0x67, 0xED, 0xC1, 0xFF);
        public static readonly Color Amber = new Color32(0xFF, 0xBE, 0x63, 0xFF);
        public static readonly Color Glass = new Color(0.012f, 0.035f, 0.052f, GlassAlpha);
        public static readonly Color Track = new Color(0.30f, 0.48f, 0.56f, 0.28f);
        public static readonly Color Halo = new Color(0f, 0f, 0f, 0.82f);
    }

    /// <summary>
    /// Symmetrical player instrument: speed in the centre, segmented speed ring,
    /// health on the left outer arc and energy on the right outer arc.
    /// </summary>
    public sealed class PlayerStatusDialElement : VisualElement
    {
        const int SpeedSegments = 28;
        const int SideSegments = 12;
        readonly Label _speed;
        float _health = 1f;
        float _energy = 1f;
        float _speed01;
        float _time;

        public PlayerStatusDialElement()
        {
            name = "hud-player-instrument";
            pickingMode = PickingMode.Ignore;
            style.width = Hud2026Layout.CornerInstrumentSize;
            style.height = Hud2026Layout.CornerInstrumentSize;
            style.backgroundColor = Hud2026Layout.Glass;
            Styles.Border(this, 1f, new Color(0.45f, 0.82f, 0.92f, 0.18f),
                Hud2026Layout.CornerInstrumentSize * 0.5f);

            _speed = Styles.HudText("0", 42, Hud2026Layout.Ice, true);
            _speed.style.position = Position.Absolute;
            _speed.style.left = 0f;
            _speed.style.right = 0f;
            _speed.style.top = 0f;
            _speed.style.bottom = 0f;
            _speed.style.unityTextAlign = TextAnchor.MiddleCenter;
            _speed.style.letterSpacing = -0.6f;
            Add(_speed);
            generateVisualContent += Draw;
        }

        public void SetState(float health01, float energy01, float speed, float speedCap, float time)
        {
            float nextHealth = Mathf.Clamp01(health01);
            float nextEnergy = Mathf.Clamp01(energy01);
            float nextSpeed = Mathf.Clamp01(speed / Mathf.Max(1f, speedCap));
            bool dirty = Mathf.Abs(nextHealth - _health) > 0.001f ||
                         Mathf.Abs(nextEnergy - _energy) > 0.001f ||
                         Mathf.Abs(nextSpeed - _speed01) > 0.001f ||
                         nextHealth < 0.30f;
            _health = nextHealth;
            _energy = nextEnergy;
            _speed01 = nextSpeed;
            _time = time;
            string number = Mathf.RoundToInt(Mathf.Max(0f, speed)).ToString();
            if (_speed.text != number) _speed.text = number;
            if (dirty) MarkDirtyRepaint();
        }

        void Draw(MeshGenerationContext ctx)
        {
            Painter2D p = ctx.painter2D;
            Rect rect = contentRect;
            Vector2 c = rect.center;
            float r = Mathf.Min(rect.width, rect.height) * 0.5f;

            // Quiet enamel interior and a precise inner keyline.
            p.fillColor = new Color(0.012f, 0.028f, 0.040f, 0.72f);
            p.BeginPath();
            p.Arc(c, r - 27f, 0f, 360f);
            p.Fill();
            StrokeArc(p, c, r - 29f, 0f, 360f,
                new Color(0.78f, 0.92f, 0.98f, 0.54f), 1.25f);

            // Speed is a complete segmented ring hugging the number.
            DrawSegments(p, c, r - 20f, -90f, 270f, SpeedSegments, _speed01,
                Hud2026Layout.Ice, Hud2026Layout.Track, 3.2f, 2.4f);

            // Side arcs deliberately leave top/bottom breathing points. Stable left/right
            // placement makes health and energy distinguishable without labels or red.
            Color health = Hud2026Layout.Mint;
            if (_health < 0.30f)
            {
                float pulse = 0.55f + 0.45f * Mathf.Sin(_time * 8f);
                health = Color.Lerp(Hud2026Layout.Mint, Color.white, pulse);
            }
            DrawSegments(p, c, r - 7f, 112f, 248f, SideSegments, _health,
                health, Hud2026Layout.Track, 6f, 3.2f);
            DrawSegments(p, c, r - 7f, -68f, 68f, SideSegments, _energy,
                Hud2026Layout.Cyan, Hud2026Layout.Track, 6f, 3.2f);
        }

        static void DrawSegments(Painter2D p, Vector2 c, float radius,
            float start, float end, int count, float fill, Color active,
            Color inactive, float width, float gapDegrees)
        {
            int lit = Mathf.CeilToInt(Mathf.Clamp01(fill) * count);
            float step = (end - start) / count;
            for (int i = 0; i < count; i++)
            {
                float a0 = start + i * step + gapDegrees * 0.5f;
                float a1 = start + (i + 1) * step - gapDegrees * 0.5f;
                StrokeArc(p, c, radius, a0, a1, i < lit ? active : inactive, width);
            }
        }

        static void StrokeArc(Painter2D p, Vector2 c, float radius,
            float start, float end, Color color, float width)
        {
            p.BeginPath();
            p.Arc(c, radius, start, end);
            p.strokeColor = Hud2026Layout.Halo;
            p.lineWidth = width + 2f;
            p.Stroke();
            p.strokeColor = color;
            p.lineWidth = width;
            p.Stroke();
        }
    }

    public enum RadarContactKind
    {
        Enemy,
        FriendlyFlagCarrier,
        Drop,
        Sensor
    }

    public struct RadarContact
    {
        public Vector2 local;
        public RadarContactKind kind;
        public float coverage01;
    }

    /// <summary>Transparent heading-up combat sensor. It never renders terrain.</summary>
    public sealed class SensorRadarElement : VisualElement
    {
        readonly List<RadarContact> _contacts = new List<RadarContact>(24);
        float _yaw;

        public SensorRadarElement()
        {
            name = "hud-sensor-radar";
            pickingMode = PickingMode.Ignore;
            style.width = Hud2026Layout.CornerInstrumentSize;
            style.height = Hud2026Layout.CornerInstrumentSize;
            style.backgroundColor = Hud2026Layout.Glass;
            Styles.Border(this, 1f, new Color(0.45f, 0.82f, 0.92f, 0.18f),
                Hud2026Layout.CornerInstrumentSize * 0.5f);
            generateVisualContent += Draw;
        }

        public void SetState(float yaw, List<RadarContact> contacts)
        {
            _yaw = yaw;
            _contacts.Clear();
            if (contacts != null) _contacts.AddRange(contacts);
            MarkDirtyRepaint();
        }

        void Draw(MeshGenerationContext ctx)
        {
            Painter2D p = ctx.painter2D;
            Rect r = contentRect;
            Vector2 c = r.center;
            float radius = Mathf.Min(r.width, r.height) * 0.5f - 5f;

            StrokeCircle(p, c, radius, new Color(Hud2026Layout.Cyan.r,
                Hud2026Layout.Cyan.g, Hud2026Layout.Cyan.b, 0.56f), 1.3f);
            StrokeCircle(p, c, radius * 0.53f, new Color(0.48f, 0.80f, 0.90f, 0.14f), 1f);

            for (int i = 0; i < 12; i++)
            {
                float a = i * 30f * Mathf.Deg2Rad;
                Vector2 d = new Vector2(Mathf.Sin(a), -Mathf.Cos(a));
                float length = i % 3 == 0 ? 7f : 4f;
                Line(p, c + d * (radius - length), c + d * radius,
                    new Color(0.67f, 0.90f, 0.96f, i % 3 == 0 ? 0.55f : 0.25f), 1f);
            }

            // Sensor circles first, contacts above them.
            for (int i = 0; i < _contacts.Count; i++)
            {
                RadarContact contact = _contacts[i];
                if (contact.kind != RadarContactKind.Sensor) continue;
                Vector2 pos = c + contact.local * radius;
                float cr = Mathf.Clamp01(contact.coverage01) * radius;
                DashedCircle(p, pos, cr, new Color(Hud2026Layout.Cyan.r,
                    Hud2026Layout.Cyan.g, Hud2026Layout.Cyan.b, 0.28f));
            }

            for (int i = 0; i < _contacts.Count; i++)
            {
                RadarContact contact = _contacts[i];
                Vector2 pos = c + contact.local * radius;
                switch (contact.kind)
                {
                    case RadarContactKind.Enemy:
                        Chevron(p, pos, 5f, Hud2026Layout.Amber);
                        break;
                    case RadarContactKind.FriendlyFlagCarrier:
                        Flag(p, pos, Hud2026Layout.Mint);
                        break;
                    case RadarContactKind.Drop:
                        Diamond(p, pos, 5f, Hud2026Layout.Amber, false);
                        break;
                    case RadarContactKind.Sensor:
                        Diamond(p, pos, 3.5f, Hud2026Layout.Cyan, true);
                        break;
                }
            }

            // Player: ice chevron, fixed heading-up.
            Chevron(p, c, 6f, Hud2026Layout.Ice);
        }

        static void StrokeCircle(Painter2D p, Vector2 c, float radius, Color color, float width)
        {
            p.BeginPath();
            p.Arc(c, radius, 0f, 360f);
            p.strokeColor = Hud2026Layout.Halo;
            p.lineWidth = width + 2f;
            p.Stroke();
            p.strokeColor = color;
            p.lineWidth = width;
            p.Stroke();
        }

        static void DashedCircle(Painter2D p, Vector2 c, float radius, Color color)
        {
            if (radius < 2f) return;
            for (int i = 0; i < 20; i += 2)
            {
                p.BeginPath();
                p.Arc(c, radius, i * 18f, (i + 1) * 18f - 2f);
                p.strokeColor = color;
                p.lineWidth = 1f;
                p.Stroke();
            }
        }

        static void Chevron(Painter2D p, Vector2 c, float s, Color color)
        {
            p.BeginPath();
            p.MoveTo(c + new Vector2(-s, s * 0.45f));
            p.LineTo(c + new Vector2(0f, -s));
            p.LineTo(c + new Vector2(s, s * 0.45f));
            p.strokeColor = Hud2026Layout.Halo;
            p.lineWidth = 4f;
            p.Stroke();
            p.strokeColor = color;
            p.lineWidth = 2f;
            p.Stroke();
        }

        static void Flag(Painter2D p, Vector2 c, Color color)
        {
            Line(p, c + new Vector2(-4f, 6f), c + new Vector2(-4f, -6f), color, 1.8f);
            p.fillColor = color;
            p.BeginPath();
            p.MoveTo(c + new Vector2(-3f, -6f));
            p.LineTo(c + new Vector2(6f, -3f));
            p.LineTo(c + new Vector2(-3f, 0f));
            p.ClosePath();
            p.Fill();
        }

        static void Diamond(Painter2D p, Vector2 c, float s, Color color, bool filled)
        {
            p.BeginPath();
            p.MoveTo(c + new Vector2(0f, -s));
            p.LineTo(c + new Vector2(s, 0f));
            p.LineTo(c + new Vector2(0f, s));
            p.LineTo(c + new Vector2(-s, 0f));
            p.ClosePath();
            if (filled)
            {
                p.fillColor = color;
                p.Fill();
            }
            else
            {
                p.strokeColor = color;
                p.lineWidth = 1.8f;
                p.Stroke();
            }
        }

        static void Line(Painter2D p, Vector2 a, Vector2 b, Color color, float width)
        {
            p.BeginPath();
            p.MoveTo(a);
            p.LineTo(b);
            p.strokeColor = Hud2026Layout.Halo;
            p.lineWidth = width + 2f;
            p.Stroke();
            p.strokeColor = color;
            p.lineWidth = width;
            p.Stroke();
        }
    }

    /// <summary>One continuous weapon recovery/heat line with no enclosing panel.</summary>
    public sealed class WeaponReadinessLineElement : VisualElement
    {
        float _value = 1f;
        bool _available = true;

        public WeaponReadinessLineElement()
        {
            pickingMode = PickingMode.Ignore;
            style.height = 7f;
            generateVisualContent += Draw;
        }

        public void SetState(float value, bool available)
        {
            float next = Mathf.Clamp01(value);
            if (Mathf.Abs(next - _value) < 0.002f && available == _available) return;
            _value = next;
            _available = available;
            MarkDirtyRepaint();
        }

        void Draw(MeshGenerationContext ctx)
        {
            Painter2D p = ctx.painter2D;
            Rect r = contentRect;
            float y = r.center.y;
            Color track = new Color(0.24f, 0.38f, 0.45f, 0.48f);
            Color fill = _available ? Hud2026Layout.Cyan : new Color(
                Hud2026Layout.Amber.r, Hud2026Layout.Amber.g, Hud2026Layout.Amber.b, 0.65f);
            Line(p, new Vector2(r.xMin + 2f, y), new Vector2(r.xMax - 2f, y), track, 2f);
            Line(p, new Vector2(r.xMin + 2f, y),
                new Vector2(Mathf.Lerp(r.xMin + 2f, r.xMax - 2f, _value), y), fill, 2.4f);
            Line(p, new Vector2(r.xMin, y - 3f), new Vector2(r.xMin, y + 3f), fill, 1f);
            Line(p, new Vector2(r.xMax, y - 3f), new Vector2(r.xMax, y + 3f), track, 1f);
        }

        static void Line(Painter2D p, Vector2 a, Vector2 b, Color color, float width)
        {
            p.BeginPath();
            p.MoveTo(a);
            p.LineTo(b);
            p.strokeColor = Hud2026Layout.Halo;
            p.lineWidth = width + 2f;
            p.Stroke();
            p.strokeColor = color;
            p.lineWidth = width;
            p.Stroke();
        }
    }
}
