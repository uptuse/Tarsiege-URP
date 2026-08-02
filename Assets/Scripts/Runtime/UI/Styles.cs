using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace Tarsiege
{
    /// <summary>
    /// Palette + inline-style helpers for the fully C#-constructed UI Toolkit interface.
    /// No UXML/USS assets exist anywhere — every element is styled through these helpers.
    /// </summary>
    public static class Styles
    {
        // ---- Palette (dark military) ----
        public static readonly Color Bg = new Color(10f / 255f, 14f / 255f, 18f / 255f, 0.82f);
        public static readonly Color PanelBg = new Color(0x16 / 255f, 0x20 / 255f, 0x2A / 255f, 0.95f);
        public static readonly Color Accent = new Color32(0x40, 0xD9, 0xFF, 0xFF);
        public static readonly Color Warn = new Color32(0xFF, 0x9E, 0x1F, 0xFF);
        public static readonly Color Danger = new Color32(0xFF, 0x40, 0x40, 0xFF);
        public static readonly Color Text = new Color32(0xDC, 0xE6, 0xEE, 0xFF);
        public static readonly Color TextDim = new Color(0.55f, 0.63f, 0.70f, 1f);
        public static readonly Color HealthRed = new Color32(0xFF, 0x5A, 0x50, 0xFF);
        public static readonly Color BarBg = new Color(0f, 0f, 0f, 0.55f);
        public static readonly Color OutlineDim = new Color(0x40 / 255f, 0xD9 / 255f, 0xFF / 255f, 0.25f);
        public static readonly Color ButtonBg = new Color32(0x1E, 0x2C, 0x3A, 0xFF);
        public static readonly Color ButtonHoverBg = new Color32(0x2A, 0x3E, 0x52, 0xFF);
        public static readonly Color SelectedBg = new Color(0x40 / 255f, 0xD9 / 255f, 0xFF / 255f, 0.18f);
        public static readonly Color Positive = new Color32(0x6B, 0xE6, 0x75, 0xFF);
        public static readonly Color XpGold = new Color32(0xFF, 0xD7, 0x5A, 0xFF);
        public static readonly Color PingYellow = new Color32(0xFF, 0xE2, 0x4A, 0xFF);

        // ---- Layout helpers ----

        public static void AbsoluteFill(VisualElement ve)
        {
            ve.style.position = Position.Absolute;
            ve.style.left = 0f;
            ve.style.top = 0f;
            ve.style.right = 0f;
            ve.style.bottom = 0f;
        }

        /// <summary>Full-screen absolute container that ignores pointer events.</summary>
        public static VisualElement FullScreen()
        {
            var ve = new VisualElement();
            AbsoluteFill(ve);
            ve.pickingMode = PickingMode.Ignore;
            return ve;
        }

        /// <summary>Absolute-position an element by whichever edges are given.</summary>
        public static void Absolute(VisualElement ve, float? left = null, float? top = null,
            float? right = null, float? bottom = null)
        {
            ve.style.position = Position.Absolute;
            if (left.HasValue) ve.style.left = left.Value;
            if (top.HasValue) ve.style.top = top.Value;
            if (right.HasValue) ve.style.right = right.Value;
            if (bottom.HasValue) ve.style.bottom = bottom.Value;
        }

        /// <summary>Absolute at a percentage of the parent, centered on that point.</summary>
        public static void AbsolutePercentCentered(VisualElement ve, float leftPercent, float topPercent)
        {
            ve.style.position = Position.Absolute;
            ve.style.left = Length.Percent(leftPercent);
            ve.style.top = Length.Percent(topPercent);
            ve.style.translate = new Translate(Length.Percent(-50), Length.Percent(-50));
        }

        public static void Border(VisualElement ve, float width, Color color, float radius)
        {
            ve.style.borderLeftWidth = width;
            ve.style.borderRightWidth = width;
            ve.style.borderTopWidth = width;
            ve.style.borderBottomWidth = width;
            ve.style.borderLeftColor = color;
            ve.style.borderRightColor = color;
            ve.style.borderTopColor = color;
            ve.style.borderBottomColor = color;
            ve.style.borderTopLeftRadius = radius;
            ve.style.borderTopRightRadius = radius;
            ve.style.borderBottomLeftRadius = radius;
            ve.style.borderBottomRightRadius = radius;
        }

        public static void Pad(VisualElement ve, float pad)
        {
            ve.style.paddingLeft = pad;
            ve.style.paddingRight = pad;
            ve.style.paddingTop = pad;
            ve.style.paddingBottom = pad;
        }

        public static void NoMargin(VisualElement ve)
        {
            ve.style.marginLeft = 0f;
            ve.style.marginRight = 0f;
            ve.style.marginTop = 0f;
            ve.style.marginBottom = 0f;
        }

        /// <summary>Apply the standard dark panel chrome to an existing element.</summary>
        public static void Panel(VisualElement ve)
        {
            ve.style.backgroundColor = PanelBg;
            Border(ve, 1f, OutlineDim, 5f);
            Pad(ve, 12f);
        }

        public static VisualElement Row()
        {
            var ve = new VisualElement();
            ve.style.flexDirection = FlexDirection.Row;
            return ve;
        }

        public static VisualElement Column()
        {
            var ve = new VisualElement();
            ve.style.flexDirection = FlexDirection.Column;
            return ve;
        }

        // ---- Widgets ----

        public static Label Label(string text, int size)
        {
            return Label(text, size, Text, false);
        }

        public static Label Label(string text, int size, Color color, bool bold = false)
        {
            var l = new Label(text);
            l.pickingMode = PickingMode.Ignore;
            l.style.color = color;
            l.style.fontSize = size;
            l.style.unityTextAlign = TextAnchor.MiddleLeft;
            l.style.unityFontStyleAndWeight = bold ? FontStyle.Bold : FontStyle.Normal;
            l.style.whiteSpace = WhiteSpace.NoWrap;
            NoMargin(l);
            Pad(l, 0f);
            return l;
        }

        /// <summary>Outer shell of a fill bar (dark slot, thin border, clipped fill).</summary>
        public static VisualElement BarContainer(float width = 230f, float height = 13f)
        {
            var ve = new VisualElement();
            ve.pickingMode = PickingMode.Ignore;
            ve.style.width = width;
            ve.style.height = height;
            ve.style.backgroundColor = BarBg;
            Border(ve, 1f, new Color(1f, 1f, 1f, 0.12f), 3f);
            ve.style.overflow = Overflow.Hidden;
            return ve;
        }

        /// <summary>
        /// Thin naked HUD bar (no panel chrome): dark slot, no border box. Pair with BarFill.
        /// </summary>
        public static VisualElement ThinBar(float width = 240f, float height = 6f)
        {
            var ve = new VisualElement();
            ve.pickingMode = PickingMode.Ignore;
            ve.style.width = width;
            ve.style.height = height;
            ve.style.backgroundColor = BarBg;
            Border(ve, 0f, Color.clear, 1f);
            ve.style.overflow = Overflow.Hidden;
            return ve;
        }

        /// <summary>1px dark drop shadow so naked HUD text stays readable over the world.</summary>
        public static void Shadow(VisualElement ve)
        {
            ve.style.textShadow = new TextShadow
            {
                offset = new Vector2(1f, 1f),
                blurRadius = 2f,
                color = new Color(0f, 0f, 0f, 0.9f),
            };
        }

        /// <summary>Naked HUD label: no box, shadowed text.</summary>
        public static Label HudText(string text, int size, Color color, bool bold = false)
        {
            var l = Label(text, size, color, bold);
            Shadow(l);
            return l;
        }

        /// <summary>Fill child for a BarContainer; drive style.width with Length.Percent.</summary>
        public static VisualElement BarFill(Color color)
        {
            var ve = new VisualElement();
            ve.pickingMode = PickingMode.Ignore;
            ve.style.height = Length.Percent(100);
            ve.style.width = Length.Percent(100);
            ve.style.backgroundColor = color;
            return ve;
        }

        /// <summary>
        /// Inline-styled button with hover feedback. Selection state (for radio/toggle lists)
        /// is stored in userData so hover restores the right background.
        /// </summary>
        public static Button Button(string text, Action onClick)
        {
            var b = new Button(onClick) { text = text };
            // Every Styles button clicks through one chokepoint — the whole UI gains
            // audio here, and UiSfx is null-safe when no source exists (tests, servers).
            b.clicked += UiSfx.Click;
            b.userData = false; // selected flag
            NoMargin(b);
            b.style.marginTop = 3f;
            b.style.backgroundColor = ButtonBg;
            b.style.color = Text;
            b.style.fontSize = 13f;
            b.style.unityTextAlign = TextAnchor.MiddleCenter;
            Border(b, 1f, new Color(1f, 1f, 1f, 0.14f), 3f);
            b.style.paddingLeft = 10f;
            b.style.paddingRight = 10f;
            b.style.paddingTop = 5f;
            b.style.paddingBottom = 5f;
            b.RegisterCallback<MouseEnterEvent>(_ => b.style.backgroundColor = ButtonHoverBg);
            b.RegisterCallback<MouseLeaveEvent>(_ =>
                b.style.backgroundColor = (b.userData is bool sel && sel) ? SelectedBg : ButtonBg);
            return b;
        }

        /// <summary>Toggle radio/multi-select visual state on a Styles.Button.</summary>
        public static void SetSelected(Button b, bool selected)
        {
            if (b == null) return;
            b.userData = selected;
            b.style.backgroundColor = selected ? SelectedBg : ButtonBg;
            Color border = selected ? Accent : new Color(1f, 1f, 1f, 0.14f);
            b.style.borderLeftColor = border;
            b.style.borderRightColor = border;
            b.style.borderTopColor = border;
            b.style.borderBottomColor = border;
            b.style.color = selected ? Accent : Text;
        }

        /// <summary>Small section header used inside panels.</summary>
        public static Label Header(string text)
        {
            var l = Label(text, 12, TextDim, true);
            l.style.marginBottom = 6f;
            l.style.letterSpacing = 2f;
            return l;
        }
    }
}
