using UnityEngine;

namespace KSPOptimizer
{
    /// <summary>
    /// KSP Optimizer's IMGUI skin: the plain dark theme shared with BDArmory Lite and VFX Reconfigured (near-black
    /// panels, grey controls, white text, orange accents). Every texture is made here at run time.
    /// </summary>
    internal static class Style
    {
        public static readonly Color Body = Hex(0x1B1C1F, 0.97f), Line = Hex(0x34363B), Panel = Hex(0x232528),
            Button = Hex(0x34373C), ButtonHover = Hex(0x40444A), ButtonDown = Hex(0x2A2C30),
            Accent = Hex(0xF0A33C), AccentHover = Hex(0xF5B65C), OnAccent = Hex(0x1B1C1F),
            Ink = Hex(0xE6E6E6), Soft = Hex(0x9AA0A6), Faint = Hex(0x6B7076), Field = Hex(0x131417), FieldLine = Hex(0x3A3D42),
            Bad = Hex(0xE5484D);

        static GUISkin skin;
        public static GUIStyle Table, TableHead, TableLeft, TableHeadLeft, Link, AxisX, AxisY, AxisLeft, AxisRight;
        public static GUIStyle Title, On, Header, Hint, Small, Tab, TabOn, Close, FieldBad, Value, Section;

        public static GUISkin Skin { get { if (skin == null) Build(); return skin; } }

        static void Build()
        {
            var b = HighLogic.Skin;
            var s = Object.Instantiate(b);
            s.name = "KSPOptimizer";
            Texture2D window = Box(16, 4, Body, Line), panel = Box(12, 3, Panel, Panel),
                button = Box(12, 3, Button, Button), hover = Box(12, 3, ButtonHover, ButtonHover), down = Box(12, 3, ButtonDown, ButtonDown),
                accent = Box(12, 3, Accent, Accent), accentHover = Box(12, 3, AccentHover, AccentHover),
                field = Box(12, 2, Field, FieldLine), fieldFocus = Box(12, 2, Field, Accent), fieldBad = Box(12, 2, Field, Bad),
                clear = Box(4, 0, Color.clear, Color.clear);

            s.window = Make(b.window, window, window, window, Accent);
            s.window.onNormal.background = window;
            // No title text from the style (MainWindow draws it): the top padding leaves room for it.
            s.window.padding = new RectOffset(12, 12, 32, 10); s.window.contentOffset = Vector2.zero;
            s.box = Make(b.box, panel, panel, panel, Ink);
            s.button = Make(b.button, button, hover, down, Ink);
            s.button.padding = new RectOffset(8, 8, 4, 4); s.button.margin = new RectOffset(2, 2, 2, 2);
            s.button.fontSize = 13; s.button.alignment = TextAnchor.MiddleCenter; s.button.wordWrap = false;
            // Explicit sizes: KSP's IMGUI skin is small, and the whole window is scaled by the UI scale anyway.
            s.label = new GUIStyle(b.label) { wordWrap = false, fontSize = 13, padding = new RectOffset(2, 2, 4, 4), margin = new RectOffset(2, 2, 2, 2) };
            Text(s.label, Ink);
            s.textField = Make(b.textField, field, field, fieldFocus, Ink);
            s.textField.focused.background = fieldFocus; Text(s.textField, Ink);
            s.textField.padding = new RectOffset(5, 5, 4, 4); s.textField.fontSize = 13; s.textField.margin = new RectOffset(2, 2, 2, 2);
            s.toggle = new GUIStyle(b.toggle);
            s.toggle.normal.background = s.toggle.hover.background = s.toggle.active.background = Box(14, 3, Button, FieldLine);
            s.toggle.onNormal.background = s.toggle.onHover.background = s.toggle.onActive.background = Box(14, 3, Accent, Accent);
            s.toggle.border = new RectOffset(4, 4, 4, 4); s.toggle.overflow = new RectOffset(0, 0, 0, 0);
            s.toggle.fixedWidth = 14; s.toggle.fixedHeight = 14; s.toggle.margin = new RectOffset(4, 4, 5, 4); s.toggle.padding = new RectOffset(0, 0, 0, 0);
            s.horizontalSlider = new GUIStyle(b.horizontalSlider);
            All(s.horizontalSlider, Box(8, 2, Hex(0x45484E), Hex(0x45484E)));
            s.horizontalSlider.fixedHeight = 4; s.horizontalSlider.margin = new RectOffset(4, 4, 9, 9); s.horizontalSlider.border = new RectOffset(2, 2, 2, 2);
            s.horizontalSliderThumb = new GUIStyle(b.horizontalSliderThumb);
            All(s.horizontalSliderThumb, Box(10, 3, Ink, Ink));
            s.horizontalSliderThumb.hover.background = s.horizontalSliderThumb.active.background = Box(10, 3, Accent, Accent);
            s.horizontalSliderThumb.fixedWidth = 10; s.horizontalSliderThumb.fixedHeight = 14; s.horizontalSliderThumb.margin = new RectOffset(0, 0, -5, 0);
            var track = Box(8, 3, Hex(0x18191C), Hex(0x18191C)); var thumb = Box(8, 3, Hex(0x4A4D53), Hex(0x4A4D53));
            s.verticalScrollbar = new GUIStyle(b.verticalScrollbar); All(s.verticalScrollbar, track);
            s.verticalScrollbarThumb = new GUIStyle(b.verticalScrollbarThumb); All(s.verticalScrollbarThumb, thumb);
            s.horizontalScrollbar = new GUIStyle(b.horizontalScrollbar); All(s.horizontalScrollbar, track);
            s.horizontalScrollbarThumb = new GUIStyle(b.horizontalScrollbarThumb); All(s.horizontalScrollbarThumb, thumb);
            s.scrollView = new GUIStyle(b.scrollView); All(s.scrollView, clear);
            s.settings.selectionColor = new Color(Accent.r, Accent.g, Accent.b, 0.45f);
            s.settings.cursorColor = Color.white;

            Title = new GUIStyle(s.label) { fontStyle = FontStyle.Bold, fontSize = 14, alignment = TextAnchor.MiddleLeft, padding = new RectOffset(0, 0, 0, 0) };
            Text(Title, Accent);
            On = new GUIStyle(s.button);
            On.normal.background = On.focused.background = On.active.background = accent; On.hover.background = accentHover;
            Text(On, OnAccent);
            Header = new GUIStyle(s.label) { fontStyle = FontStyle.Bold, fontSize = 13, margin = new RectOffset(2, 2, 10, 2) };
            Text(Header, Accent);
            Section = new GUIStyle(Header) { fontSize = 14, margin = new RectOffset(2, 2, 8, 2) };
            Hint = new GUIStyle(s.label) { fontSize = 12, wordWrap = true, padding = new RectOffset(2, 2, 1, 4) };
            Text(Hint, Soft);
            Small = new GUIStyle(s.label) { fontSize = 12 };
            Text(Small, Soft);
            Value = new GUIStyle(s.label) { alignment = TextAnchor.MiddleRight };
            Tab = new GUIStyle(s.label) { fontStyle = FontStyle.Bold, fontSize = 13, alignment = TextAnchor.MiddleCenter, padding = new RectOffset(10, 10, 5, 7), margin = new RectOffset(0, 4, 0, 2) };
            Text(Tab, Soft); Tab.hover.textColor = Ink;
            TabOn = new GUIStyle(Tab);
            Text(TabOn, Accent);
            TabOn.normal.background = TabOn.hover.background = TabOn.active.background = Underline();
            TabOn.border = new RectOffset(2, 2, 2, 4);
            Close = new GUIStyle(s.button) { padding = new RectOffset(0, 0, 0, 1), fontSize = 12, alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
            FieldBad = new GUIStyle(s.textField);
            FieldBad.normal.background = FieldBad.focused.background = FieldBad.hover.background = fieldBad;
            Table = new GUIStyle(s.label) { alignment = TextAnchor.MiddleRight, fontSize = 12, padding = new RectOffset(2, 4, 2, 2), margin = new RectOffset(0, 0, 0, 0) };
            TableLeft = new GUIStyle(Table) { alignment = TextAnchor.MiddleLeft };
            TableHead = new GUIStyle(Table) { fontStyle = FontStyle.Bold };
            Text(TableHead, Soft);
            TableHeadLeft = new GUIStyle(TableHead) { alignment = TextAnchor.MiddleLeft };
            Link = new GUIStyle(s.label) { margin = new RectOffset(0, 2, 2, 2) };
            Text(Link, Ink); Link.hover.textColor = Accent;
            AxisY = new GUIStyle(s.label) { fontSize = 10, alignment = TextAnchor.MiddleRight, padding = new RectOffset(0, 2, 0, 0), margin = new RectOffset(0, 0, 0, 0) };
            Text(AxisY, Soft);
            AxisX = new GUIStyle(AxisY) { alignment = TextAnchor.UpperCenter };
            AxisLeft = new GUIStyle(AxisY) { alignment = TextAnchor.UpperLeft };
            AxisRight = new GUIStyle(AxisY) { alignment = TextAnchor.UpperRight };
            skin = s;
        }

        static Color Hex(int rgb, float a = 1f) => new Color(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, a);

        static GUIStyle Make(GUIStyle from, Texture2D normal, Texture2D hover, Texture2D active, Color text)
        {
            var st = new GUIStyle(from);
            st.normal.background = st.focused.background = st.onNormal.background = st.onFocused.background = normal;
            st.hover.background = st.onHover.background = hover;
            st.active.background = st.onActive.background = active;
            int bd = Mathf.Max(3, normal.width / 2 - 1);
            st.border = new RectOffset(bd, bd, bd, bd);
            Text(st, text);
            return st;
        }

        static void All(GUIStyle st, Texture2D t)
        {
            st.normal.background = st.hover.background = st.active.background = st.focused.background = t;
            st.onNormal.background = st.onHover.background = st.onActive.background = st.onFocused.background = t;
        }

        static void Text(GUIStyle st, Color c)
        {
            st.normal.textColor = st.hover.textColor = st.active.textColor = st.focused.textColor = c;
            st.onNormal.textColor = st.onHover.textColor = st.onActive.textColor = st.onFocused.textColor = c;
        }

        static Texture2D New(int w, int h)
            => new Texture2D(w, h, TextureFormat.ARGB32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };

        /// <summary>A rounded box with a 1 px border, anti-aliased.</summary>
        static Texture2D Box(int n, float radius, Color fill, Color border)
        {
            var t = New(n, n);
            var px = new Color[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float qx = Mathf.Abs(x + 0.5f - n / 2f) - (n / 2f - radius), qy = Mathf.Abs(y + 0.5f - n / 2f) - (n / 2f - radius);
                    float d = new Vector2(Mathf.Max(qx, 0), Mathf.Max(qy, 0)).magnitude + Mathf.Min(Mathf.Max(qx, qy), 0) - radius;
                    var c = Color.Lerp(border, fill, Mathf.Clamp01(0.5f - (d + 1f)));
                    c.a *= Mathf.Clamp01(0.5f - d);
                    px[y * n + x] = c;
                }
            t.SetPixels(px); t.Apply();
            return t;
        }

        /// <summary>The selected tab's orange underline.</summary>
        static Texture2D Underline()
        {
            var t = New(4, 8);
            var px = new Color[32];
            for (int y = 0; y < 8; y++) for (int x = 0; x < 4; x++) px[y * 4 + x] = y < 2 ? Accent : Color.clear;
            t.SetPixels(px); t.Apply();
            return t;
        }

        /// <summary>The toolbar icon: an orange gauge with its needle near the top of the scale.</summary>
        public static Texture2D Icon()
        {
            const int n = 38;
            var t = New(n, n);
            var px = new Color[n * n];
            var c0 = new Vector2(19, 15);
            float needle = 0.35f; // radians right of straight up
            var tip = c0 + new Vector2(Mathf.Sin(needle), Mathf.Cos(needle)) * 14f;
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    var p = new Vector2(x + 0.5f, y + 0.5f);
                    var d = p - c0;
                    float r = d.magnitude, ang = Mathf.Atan2(d.x, d.y); // 0 = up
                    Color c = Color.clear;
                    // The scale: an arc from -120 to +120 degrees, ticks every 30.
                    if (Mathf.Abs(ang) <= 2.1f)
                    {
                        float ring = Mathf.Clamp01(1.6f - Mathf.Abs(r - 16f));
                        if (ring > 0) c = new Color(0.85f, 0.85f, 0.85f, ring);
                        float tick = Mathf.Abs(Mathf.Repeat(ang + 2.1f + 0.2618f, 0.5236f) - 0.2618f) * r;
                        if (tick < 0.9f && r > 11.5f && r < 16f) c = new Color(0.85f, 0.85f, 0.85f, 1);
                    }
                    // The needle and its hub.
                    var ab = tip - c0;
                    float u = Mathf.Clamp01(Vector2.Dot(p - c0, ab) / ab.sqrMagnitude);
                    float dn = (p - (c0 + u * ab)).magnitude;
                    float a = Mathf.Clamp01(1.9f - dn * (1.2f - 0.6f * u));
                    if (a > 0) c = Color.Lerp(c, new Color(Accent.r, Accent.g, Accent.b, 1), a);
                    if (r < 3.2f) c = Color.Lerp(c, new Color(Accent.r, Accent.g, Accent.b, 1), Mathf.Clamp01(3.2f - r));
                    px[y * n + x] = c;
                }
            t.SetPixels(px); t.Apply();
            return t;
        }
    }
}
