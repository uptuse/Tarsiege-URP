using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace Tarsiege
{
    /// <summary>
    /// Top-center compass strip: heading ticks + cardinal letters drawn from camera yaw,
    /// with colored pips for waypoints and pings by bearing. Vector-drawn (Painter2D);
    /// cardinal letters are child Labels repositioned in SetState.
    /// </summary>
    public class CompassElement : VisualElement
    {
        public struct Pip
        {
            public float bearing; // world bearing in degrees (0 = +Z / north)
            public Color color;
        }

        public const float Width = 520f;
        public const float Height = 42f;
        const float HalfRangeDeg = 60f;
        const float EdgePad = 14f;

        float _yaw = float.MinValue;
        readonly List<Pip> _pips = new List<Pip>(8);
        readonly Label[] _cardinals = new Label[4];

        public CompassElement()
        {
            // Local rather than a static array: StaticResetTests audits the assembly
            // for mutable statics, and one compass is built per HUD, so this is cold.
            string[] cardinalNames = { "N", "E", "S", "W" };
            pickingMode = PickingMode.Ignore;
            style.width = Width;
            style.height = Height;
            for (int i = 0; i < 4; i++)
            {
                var l = Styles.HudText(cardinalNames[i], 14, Styles.Text, true);
                l.style.position = Position.Absolute;
                l.style.top = 0f;
                l.style.translate = new Translate(Length.Percent(-50), 0f);
                l.style.display = DisplayStyle.None;
                Add(l);
                _cardinals[i] = l;
            }
            generateVisualContent += OnGenerateVisualContent;
        }

        /// <summary>Feed camera yaw + this frame's pip list (copied; caller may reuse the list).</summary>
        public void SetState(float yawDegrees, List<Pip> pips)
        {
            bool dirty = Mathf.Abs(Mathf.DeltaAngle(yawDegrees, _yaw)) > 0.05f
                || pips.Count != _pips.Count
                || pips.Count > 0; // moving targets shift bearings without yaw change
            _yaw = yawDegrees;
            _pips.Clear();
            _pips.AddRange(pips);

            for (int i = 0; i < 4; i++)
            {
                float delta = Mathf.DeltaAngle(_yaw, i * 90f);
                if (Mathf.Abs(delta) <= HalfRangeDeg)
                {
                    _cardinals[i].style.display = DisplayStyle.Flex;
                    _cardinals[i].style.left = BearingToX(delta, Width);
                }
                else
                {
                    _cardinals[i].style.display = DisplayStyle.None;
                }
            }

            if (dirty) MarkDirtyRepaint();
        }

        static float BearingToX(float delta, float width)
        {
            return width * 0.5f + delta / HalfRangeDeg * (width * 0.5f - EdgePad);
        }

        void OnGenerateVisualContent(MeshGenerationContext ctx)
        {
            var p = ctx.painter2D;
            float w = contentRect.width > 1f ? contentRect.width : Width;
            const float baseY = 33f;

            // Baseline.
            p.strokeColor = Styles.OutlineDim;
            p.lineWidth = 1f;
            p.BeginPath();
            p.MoveTo(new Vector2(EdgePad, baseY));
            p.LineTo(new Vector2(w - EdgePad, baseY));
            p.Stroke();

            // Heading ticks every 15 degrees, taller on 45s, edge-faded.
            for (int b = 0; b < 360; b += 15)
            {
                float delta = Mathf.DeltaAngle(_yaw, b);
                if (Mathf.Abs(delta) > HalfRangeDeg) continue;
                float x = BearingToX(delta, w);
                bool major = b % 45 == 0;
                float fade = 1f - Mathf.Abs(delta) / HalfRangeDeg * 0.7f;
                Color col = Styles.Text;
                col.a = fade * (major ? 0.9f : 0.5f);
                p.strokeColor = col;
                p.lineWidth = major ? 2f : 1f;
                p.BeginPath();
                p.MoveTo(new Vector2(x, major ? 19f : 25f));
                p.LineTo(new Vector2(x, baseY));
                p.Stroke();
            }

            // Center caret (current heading).
            p.fillColor = Styles.Accent;
            p.BeginPath();
            p.MoveTo(new Vector2(w * 0.5f - 4f, Height - 1f));
            p.LineTo(new Vector2(w * 0.5f + 4f, Height - 1f));
            p.LineTo(new Vector2(w * 0.5f, Height - 7f));
            p.ClosePath();
            p.Fill();

            // Pips: diamonds under the baseline; off-range ones clamp to the edge, dimmed.
            for (int i = 0; i < _pips.Count; i++)
            {
                float delta = Mathf.DeltaAngle(_yaw, _pips[i].bearing);
                bool inRange = Mathf.Abs(delta) <= HalfRangeDeg;
                float x = Mathf.Clamp(BearingToX(delta, w), EdgePad, w - EdgePad);
                Color col = _pips[i].color;
                if (!inRange) col.a *= 0.45f;
                const float r = 5f;
                float y = baseY + 4f;
                p.fillColor = col;
                p.BeginPath();
                p.MoveTo(new Vector2(x, y - r));
                p.LineTo(new Vector2(x + r, y));
                p.LineTo(new Vector2(x, y + r));
                p.LineTo(new Vector2(x - r, y));
                p.ClosePath();
                p.Fill();
            }
        }
    }

    /// <summary>
    /// Full-screen radial speed streaks for ski flow. Streaks slide outward near the screen
    /// edges; intensity 0..1 gates both alpha and repaint (no cost while invisible).
    /// </summary>
    public class SpeedLinesElement : VisualElement
    {
        const int StreakCount = 24;

        float _intensity;
        float _time;

        public SpeedLinesElement()
        {
            pickingMode = PickingMode.Ignore;
            Styles.AbsoluteFill(this);
            generateVisualContent += OnGenerateVisualContent;
        }

        public void SetState(float intensity, float time)
        {
            bool wasVisible = _intensity > 0.01f;
            _intensity = Mathf.Clamp01(intensity);
            _time = time;
            if (_intensity > 0.01f || wasVisible) MarkDirtyRepaint();
        }

        void OnGenerateVisualContent(MeshGenerationContext ctx)
        {
            if (_intensity <= 0.01f) return;
            var p = ctx.painter2D;
            Rect rect = contentRect;
            if (rect.width < 2f || rect.height < 2f) return;
            Vector2 c = rect.center;
            float maxR = c.magnitude; // half-diagonal

            p.lineWidth = 2f;
            for (int i = 0; i < StreakCount; i++)
            {
                float h0 = Hash(i);
                float h1 = Hash(i * 7 + 3);
                float ang = (i + h0 * 0.8f) / StreakCount * Mathf.PI * 2f;
                float cycles = 1.6f + h0 * 1.4f; // outward sweeps per second
                float phase = Frac(_time * cycles + h1 * 7.13f);
                float r0 = Mathf.Lerp(0.55f, 0.78f, h1) * maxR;
                float len = Mathf.Lerp(50f, 130f, h0) * _intensity;

                var dir = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang));
                Vector2 a = c + dir * (r0 + phase * (maxR - r0));
                Vector2 b = a + dir * len;

                var col = new Color(1f, 1f, 1f,
                    _intensity * 0.28f * (0.4f + 0.6f * h0) * (1f - phase * 0.5f));
                p.strokeColor = col;
                p.BeginPath();
                p.MoveTo(a);
                p.LineTo(b);
                p.Stroke();
            }
        }

        static float Hash(int i)
        {
            return Frac(Mathf.Sin(i * 12.9898f + 78.233f) * 43758.5453f);
        }

        static float Frac(float v) => v - Mathf.Floor(v);
    }
}
