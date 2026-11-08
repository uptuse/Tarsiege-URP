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
        public const float SideRailWidth = 74f;
        public const float SideRailEdge = 20f;
        public const float SideRailTopPercent = 18f;
        public const float SideRailHeightPercent = 64f;
        public const float SideRailActiveAlpha = 0.72f;
        public const float HealthLowThreshold = 0.30f;
        public const float EnergyLowThreshold = 0.18f;
        public const float WarningRecoverMargin = 0.08f;
        public const int WarningFlashCount = 3;
        public const float WarningFlashDuration = 1.20f;
        public const float SpeedInstrumentWidth = 252f;
        public const float SpeedInstrumentHeight = 80f;
        public const float Stroke = 2f;
        public const float GlassAlpha = 0.12f;

        public static readonly Color Ice = new Color32(0xE9, 0xF8, 0xFF, 0xFF);
        public static readonly Color Cyan = new Color32(0x32, 0xD7, 0xFF, 0xFF);
        public static readonly Color Mint = new Color32(0x67, 0xED, 0xC1, 0xFF);
        public static readonly Color Amber = new Color32(0xFF, 0xBE, 0x63, 0xFF);
        /// <summary>Hostile marker face: hot red-orange, kin to Beta's signal orange but unmistakably "enemy".</summary>
        public static readonly Color Hostile = new Color32(0xFF, 0x3D, 0x2E, 0xFF);
        public static readonly Color Glass = new Color(0.012f, 0.035f, 0.052f, GlassAlpha);
        public static readonly Color Track = new Color(0.30f, 0.48f, 0.56f, 0.28f);
        public static readonly Color Halo = new Color(0f, 0f, 0f, 0.82f);
    }

    /// <summary>
    /// One half of the mirrored player-status instrument. Both screen edges repeat
    /// health (outer/mint) and energy (inner/cyan) for peripheral readability.
    /// </summary>
    public sealed class PlayerStatusRailElement : VisualElement
    {
        const int SegmentCount = 24;
        const float VerticalPadding = 13f;
        const float CurveBulge = 22f;
        const float CellWidth = 9.5f;
        const float OuterOffset = 4f;
        const float InnerOffset = 16f;

        readonly bool _rightSide;
        float _health = 1f;
        float _energy = 1f;
        float _time;
        float _healthFlashStartedAt = -999f;
        float _energyFlashStartedAt = -999f;
        bool _healthWarning;
        bool _energyWarning;

        public bool RightSide => _rightSide;

        public PlayerStatusRailElement(bool rightSide)
        {
            _rightSide = rightSide;
            name = rightSide ? "hud-status-rail-right" : "hud-status-rail-left";
            pickingMode = PickingMode.Ignore;
            style.width = Hud2026Layout.SideRailWidth;
            generateVisualContent += Draw;
        }

        public void SetState(float health01, float energy01, float time)
        {
            float nextHealth = Mathf.Clamp01(health01);
            float nextEnergy = Mathf.Clamp01(energy01);

            if (!_healthWarning && nextHealth <= Hud2026Layout.HealthLowThreshold)
            {
                _healthWarning = true;
                _healthFlashStartedAt = time;
            }
            else if (_healthWarning && nextHealth >= Hud2026Layout.HealthLowThreshold +
                     Hud2026Layout.WarningRecoverMargin)
            {
                _healthWarning = false;
            }

            if (!_energyWarning && nextEnergy <= Hud2026Layout.EnergyLowThreshold)
            {
                _energyWarning = true;
                _energyFlashStartedAt = time;
            }
            else if (_energyWarning && nextEnergy >= Hud2026Layout.EnergyLowThreshold +
                     Hud2026Layout.WarningRecoverMargin)
            {
                _energyWarning = false;
            }

            bool healthFlashing = IsFlashing(time, _healthFlashStartedAt);
            bool energyFlashing = IsFlashing(time, _energyFlashStartedAt);
            bool dirty = Mathf.Abs(nextHealth - _health) > 0.001f ||
                         Mathf.Abs(nextEnergy - _energy) > 0.001f ||
                         healthFlashing || energyFlashing;
            _health = nextHealth;
            _energy = nextEnergy;
            _time = time;
            if (dirty) MarkDirtyRepaint();
        }

        void Draw(MeshGenerationContext ctx)
        {
            Rect rect = contentRect;
            if (rect.width < 2f || rect.height < 2f) return;
            Painter2D p = ctx.painter2D;

            bool healthFlashing = IsFlashing(_time, _healthFlashStartedAt);
            bool energyFlashing = IsFlashing(_time, _energyFlashStartedAt);
            Color health = _healthWarning || healthFlashing
                ? new Color(1f, 0.16f, 0.12f, 0.82f)
                : Muted(Hud2026Layout.Mint, Hud2026Layout.SideRailActiveAlpha);
            Color energy = _energyWarning || energyFlashing
                ? new Color(0.94f, 0.98f, 1f, 0.88f)
                : Muted(Hud2026Layout.Cyan, Hud2026Layout.SideRailActiveAlpha);
            health = ApplyThreeFlash(health, _time, _healthFlashStartedAt);
            energy = ApplyThreeFlash(energy, _time, _energyFlashStartedAt);

            // Fine graphite spine gives the two close bands one deliberate silhouette.
            StrokeGuide(p, rect, 10f, new Color(0.02f, 0.07f, 0.09f, 0.46f), 2.2f);
            StrokeGuide(p, rect, 10f, new Color(0.52f, 0.78f, 0.84f, 0.18f), 0.8f);
            DrawBand(p, rect, OuterOffset, _health, health);
            DrawBand(p, rect, InnerOffset, _energy, energy);
            DrawCalibrationTicks(p, rect);
        }

        void DrawBand(Painter2D p, Rect rect, float offset, float fill, Color active)
        {
            int lit = Mathf.CeilToInt(Mathf.Clamp01(fill) * SegmentCount);
            for (int i = 0; i < SegmentCount; i++)
            {
                float gap = 0.18f / SegmentCount;
                float t0 = i / (float)SegmentCount + gap * 0.5f;
                float t1 = (i + 1f) / SegmentCount - gap * 0.5f;
                Vector2 a = Point(rect, t0, offset);
                Vector2 b = Point(rect, t1, offset);
                bool isActive = i >= SegmentCount - lit;
                Color cell = isActive ? active : new Color(0.18f, 0.31f, 0.35f, 0.27f);
                FillCell(p, a, b, CellWidth + 2f, new Color(0.004f, 0.012f, 0.017f, 0.78f));
                FillCell(p, a, b, CellWidth, cell);
            }
        }

        void StrokeGuide(Painter2D p, Rect rect, float offset, Color color, float width)
        {
            const int steps = 28;
            p.BeginPath();
            p.MoveTo(Point(rect, 0f, offset));
            for (int i = 1; i <= steps; i++)
                p.LineTo(Point(rect, i / (float)steps, offset));
            p.strokeColor = color;
            p.lineWidth = width;
            p.Stroke();
        }

        void DrawCalibrationTicks(Painter2D p, Rect rect)
        {
            Color tick = new Color(0.62f, 0.85f, 0.90f, 0.24f);
            for (int i = 0; i < 5; i++)
            {
                float t = i * 0.25f;
                Vector2 a = Point(rect, t, 25f);
                float direction = _rightSide ? -1f : 1f;
                Vector2 b = a + new Vector2(direction * (i == 0 || i == 4 ? 7f : 4f), 0f);
                p.BeginPath();
                p.MoveTo(a);
                p.LineTo(b);
                p.strokeColor = Hud2026Layout.Halo;
                p.lineWidth = 2.4f;
                p.Stroke();
                p.BeginPath();
                p.MoveTo(a);
                p.LineTo(b);
                p.strokeColor = tick;
                p.lineWidth = 1f;
                p.Stroke();
            }
        }

        Vector2 Point(Rect rect, float t, float offset)
        {
            float direction = _rightSide ? -1f : 1f;
            float edge = _rightSide ? rect.xMax - 8f : rect.xMin + 8f;
            float x = edge + direction * (offset + Mathf.Sin(t * Mathf.PI) * CurveBulge);
            float y = Mathf.Lerp(rect.yMin + VerticalPadding, rect.yMax - VerticalPadding, t);
            return new Vector2(x, y);
        }

        static void FillCell(Painter2D p, Vector2 a, Vector2 b, float width, Color color)
        {
            Vector2 tangent = b - a;
            if (tangent.sqrMagnitude < 0.001f) return;
            Vector2 normal = new Vector2(-tangent.y, tangent.x).normalized * (width * 0.5f);
            p.fillColor = color;
            p.BeginPath();
            p.MoveTo(a - normal);
            p.LineTo(a + normal);
            p.LineTo(b + normal);
            p.LineTo(b - normal);
            p.ClosePath();
            p.Fill();
        }

        static Color Muted(Color source, float alpha)
        {
            Color graphite = new Color(0.05f, 0.12f, 0.14f, 1f);
            Color result = Color.Lerp(source, graphite, 0.14f);
            result.a = alpha;
            return result;
        }

        static bool IsFlashing(float time, float startedAt)
        {
            float elapsed = time - startedAt;
            return elapsed >= 0f && elapsed < Hud2026Layout.WarningFlashDuration;
        }

        static Color ApplyThreeFlash(Color color, float time, float startedAt)
        {
            float elapsed = time - startedAt;
            if (elapsed < 0f || elapsed >= Hud2026Layout.WarningFlashDuration) return color;

            float progress = elapsed / Hud2026Layout.WarningFlashDuration;
            float wave = 0.5f + 0.5f * Mathf.Cos(progress *
                Hud2026Layout.WarningFlashCount * Mathf.PI * 2f);
            color.a = Mathf.Lerp(0.24f, 1f, wave);
            return color;
        }
    }

    /// <summary>Standalone bottom-centre ski speed: number plus symmetric fill cells.</summary>
    public sealed class TraversalSpeedElement : VisualElement
    {
        const int SegmentsPerSide = 10;
        readonly Label _number;
        float _speed01;

        public TraversalSpeedElement()
        {
            name = "hud-traversal-speed";
            pickingMode = PickingMode.Ignore;
            style.width = Hud2026Layout.SpeedInstrumentWidth;
            style.height = Hud2026Layout.SpeedInstrumentHeight;

            _number = Styles.HudText("0", 42, Hud2026Layout.Ice, true);
            _number.style.position = Position.Absolute;
            _number.style.left = 0f;
            _number.style.right = 0f;
            _number.style.top = 0f;
            _number.style.height = 52f;
            _number.style.unityTextAlign = TextAnchor.MiddleCenter;
            _number.style.letterSpacing = -0.5f;
            Add(_number);
            generateVisualContent += Draw;
        }

        public void SetState(float speed, float speedCap)
        {
            float next = Mathf.Clamp01(speed / Mathf.Max(1f, speedCap));
            bool dirty = Mathf.Abs(next - _speed01) > 0.001f;
            _speed01 = next;
            string number = Mathf.RoundToInt(Mathf.Max(0f, speed)).ToString();
            if (_number.text != number) _number.text = number;
            if (dirty) MarkDirtyRepaint();
        }

        void Draw(MeshGenerationContext ctx)
        {
            Painter2D p = ctx.painter2D;
            Rect rect = contentRect;
            float center = rect.center.x;
            const float y = 62f;
            const float halfGap = 7f;
            const float cellGap = 3f;
            float available = (rect.width - 24f) * 0.5f - halfGap;
            float cell = (available - cellGap * (SegmentsPerSide - 1)) / SegmentsPerSide;
            int lit = Mathf.CeilToInt(_speed01 * SegmentsPerSide);
            Color active = Color.Lerp(Hud2026Layout.Cyan,
                new Color(0.05f, 0.12f, 0.14f, 1f), 0.14f);
            active.a = Hud2026Layout.SideRailActiveAlpha;

            for (int side = -1; side <= 1; side += 2)
            {
                for (int i = 0; i < SegmentsPerSide; i++)
                {
                    float near = center + side * (halfGap + i * (cell + cellGap));
                    float far = near + side * cell;
                    float x0 = Mathf.Min(near, far);
                    float x1 = Mathf.Max(near, far);
                    Color fill = i < lit ? active : new Color(0.18f, 0.31f, 0.35f, 0.25f);
                    FillSpeedCell(p, new Rect(x0, y, x1 - x0, 7f), side, fill);
                }
            }

            // Empty centre notch is the visual hinge shared by both halves.
            p.fillColor = new Color(0.62f, 0.86f, 0.92f, 0.30f);
            p.BeginPath();
            p.MoveTo(new Vector2(center, y - 2f));
            p.LineTo(new Vector2(center + 3f, y + 3.5f));
            p.LineTo(new Vector2(center, y + 9f));
            p.LineTo(new Vector2(center - 3f, y + 3.5f));
            p.ClosePath();
            p.Fill();
        }

        static void FillSpeedCell(Painter2D p, Rect r, int direction, Color color)
        {
            const float taper = 2f;
            p.fillColor = new Color(0.004f, 0.012f, 0.017f, 0.78f);
            SpeedCellPath(p, new Rect(r.xMin - 1f, r.yMin - 1f, r.width + 2f, r.height + 2f), direction, taper);
            p.Fill();
            p.fillColor = color;
            SpeedCellPath(p, r, direction, taper);
            p.Fill();
        }

        static void SpeedCellPath(Painter2D p, Rect r, int direction, float taper)
        {
            p.BeginPath();
            if (direction < 0)
            {
                p.MoveTo(new Vector2(r.xMin, r.yMin + taper));
                p.LineTo(new Vector2(r.xMax, r.yMin));
                p.LineTo(new Vector2(r.xMax, r.yMax));
                p.LineTo(new Vector2(r.xMin, r.yMax - taper));
            }
            else
            {
                p.MoveTo(new Vector2(r.xMin, r.yMin));
                p.LineTo(new Vector2(r.xMax, r.yMin + taper));
                p.LineTo(new Vector2(r.xMax, r.yMax - taper));
                p.LineTo(new Vector2(r.xMin, r.yMax));
            }
            p.ClosePath();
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
