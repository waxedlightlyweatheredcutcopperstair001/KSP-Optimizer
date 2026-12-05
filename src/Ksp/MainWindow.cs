using System;
using System.Globalization;
using System.Linq;
using KSPOptimizer.Core;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.Scripting;

namespace KSPOptimizer
{
    /// <summary>The KSP Optimizer window (IMGUI): frame time, memory, the fixes, the texture audit.</summary>
    internal sealed class MainWindow
    {
        const float Width = 440, LabelW = 150, TitleH = 30;
        const float HintW = Width - 32;
        static readonly CultureInfo C = CultureInfo.InvariantCulture;
        static readonly string[] PhaseNames = { "Physics (PhysX)", "Physics scripts", "Update scripts", "LateUpdate scripts", "UI canvases", "Rendering", "Present / GPU wait", "Other" };

        public bool Visible;
        public Rect Rect;
        Vector2 scroll;
        float contentH;
        Texture2D bar;

        public static float Scale => Mathf.Clamp(GameSettings.UI_SCALE, 0.5f, 3f);
        public bool Contains(Vector2 guiPoint) => Visible && Rect.Contains(guiPoint / Scale);

        public MainWindow()
        {
            var s = Settings.Current;
            Rect = new Rect(s.WindowPos.x >= 0 ? s.WindowPos.x : Screen.width / Scale - Width - 60, s.WindowPos.y >= 0 ? s.WindowPos.y : 90, Width, 100);
        }

        public void Draw()
        {
            if (!Visible) return;
            GUI.skin = Style.Skin;
            float sc = Scale;
            var matrix = GUI.matrix;
            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(sc, sc, 1));
            float sw = Screen.width / sc, sh = Screen.height / sc;
            Rect.x = Mathf.Clamp(Rect.x, 0, Mathf.Max(0, sw - Width));
            Rect.y = Mathf.Clamp(Rect.y, 0, Mathf.Max(0, sh - 60));
            if (Event.current.type == EventType.Layout) Rect.height = 0;
            var before = Rect.position;
            Rect = GUILayout.Window(0x4B53504F, Rect, DrawWindow, GUIContent.none, Style.Skin.window, GUILayout.Width(Width));
            if (Rect.position != before && Event.current.type == EventType.MouseUp) SavePos();
            GUI.matrix = matrix;
            GUI.skin = null;
        }

        void SavePos()
        {
            var s = Settings.Current;
            s.WindowPos = Rect.position;
            s.Save();
        }

        void DrawWindow(int id)
        {
            GUI.skin = Style.Skin;
            GUI.Label(new Rect(12, 6, Width - 60, TitleH - 8), "KSP Optimizer " + Optimizer.Version, Style.Title);
            if (GUI.Button(new Rect(Width - 30, 7, 22, 20), "x", Style.Close)) Optimizer.Instance?.SetVisible(false);

            float maxH = Mathf.Clamp(Screen.height / Scale - Rect.y - 80, 150, 720);
            float h = Mathf.Min(contentH > 0 ? contentH : 400, maxH);
            scroll = GUILayout.BeginScrollView(scroll, false, false, GUILayout.Height(h));
            GUILayout.BeginVertical(GUILayout.Width(Width - 40));
            FrameSection();
            MemorySection();
            FixesSection();
            TextureSection();
            DebugSection();
            GUILayout.EndVertical();
            if (Event.current.type == EventType.Repaint) contentH = GUILayoutUtility.GetLastRect().height + 6;
            GUILayout.EndScrollView();
            if (Event.current.type == EventType.MouseUp) SavePos();
            GUI.DragWindow(new Rect(0, 0, Width - 34, TitleH));
        }

        // ---------------- Frame time ----------------

        void FrameSection()
        {
            GUILayout.Label("Frame time", Style.Section);
            if (!FrameTimer.Installed || FrameTimer.Stats.Count == 0)
            {
                Hint(FrameTimer.Installed ? "Measuring..." : "The frame timer is off (Fixes below).");
                return;
            }
            var st = FrameTimer.Stats;
            double frame = st.AverageFrameMs;
            GUILayout.Label(string.Format(C, "{0:0.0} fps   {1:0.0} ms per frame   slowest 1%: {2:0} ms", FrameStats.Fps(frame), frame, st.SlowestPercentMs));
            if (bar == null) bar = Solid(Style.Accent);
            for (int i = 0; i < FrameStats.Phases; i++)
            {
                double ms = st.AveragePhaseMs((Phase)i);
                GUILayout.BeginHorizontal();
                GUILayout.Label(PhaseNames[i], Style.Small, GUILayout.Width(LabelW));
                GUILayout.Label(ms.ToString("0.0", C) + " ms", Style.Value, GUILayout.Width(62));
                var r = GUILayoutUtility.GetRect(10, 14, GUILayout.ExpandWidth(true));
                if (Event.current.type == EventType.Repaint && frame > 0)
                    GUI.DrawTexture(new Rect(r.x + 4, r.y + 5, Mathf.Max(1, (r.width - 4) * (float)(ms / frame)), 8), bar);
                GUILayout.EndHorizontal();
            }
            if (HighLogic.LoadedSceneIsFlight && FlightGlobals.ActiveVessel != null)
                Hint($"Active vessel: {FlightGlobals.ActiveVessel.parts.Count} parts, {FlightGlobals.VesselsLoaded.Count} vessels loaded. Averages over the last {st.Count} frames; each scene's summary goes to KSP.log.");
        }

        // ---------------- Memory ----------------

        void MemorySection()
        {
            GUILayout.Label("Memory", Style.Section);
            long mb = 1024 * 1024;
            long heap = Profiler.GetMonoHeapSizeLong(), used = Profiler.GetMonoUsedSizeLong();
            GUILayout.Label(heap > 0
                ? string.Format(C, "Managed heap {0:0.00} GB, in use {1:0.00} GB", heap / (double)(1024 * mb), used / (double)(1024 * mb))
                : "Managed heap: not reported by this player");
            GUILayout.Label(string.Format(C, "Garbage collections: {0:0.#} per minute{1}", Optimizer.GcPerMinute,
                GarbageCollector.isIncremental ? " (incremental)" : ""), Style.Small);
        }

        // ---------------- Fixes ----------------

        void FixesSection()
        {
            var s = Settings.Current;
            GUILayout.Label("Fixes", Style.Section);

            Toggle("Crew portraits", ref s.PortraitThrottle, () =>
            {
                float v = GUILayout.HorizontalSlider(s.PortraitHz, 1, 8, GUILayout.Width(120));
                v = Mathf.Round(v);
                if (v != s.PortraitHz) { s.PortraitHz = v; s.Save(); }
                GUILayout.Label(s.PortraitHz.ToString("0", C) + " per s", Style.Small, GUILayout.Width(60));
            });
            Hint($"Stock redraws each crew portrait 7-10 times a second.{(HighLogic.LoadedSceneIsFlight ? $" Slowed now: {Portraits.Throttled}." : "")}");

            Toggle("Delta-V cap", ref s.DeltaVCap, () =>
            {
                float v = GUILayout.HorizontalSlider(s.DeltaVInterval, 0.25f, 5, GUILayout.Width(120));
                v = Mathf.Round(v * 4) / 4;
                if (v != s.DeltaVInterval) { s.DeltaVInterval = v; s.Save(); }
                GUILayout.Label("every " + s.DeltaVInterval.ToString("0.##", C) + " s", Style.Small, GUILayout.Width(70));
            });
            Hint(!DeltaVCap.Installed
                ? "Needs Harmony (HarmonyKSP): not active."
                : HighLogic.LoadedSceneIsFlight
                    ? string.Format(C, "In flight, non-structural delta-V reruns at most once per interval; staging and part changes update at once. Now: {0:0.#} runs/s, {1:0} calls held/s.", Optimizer.DeltaVRunsPerSecond, Optimizer.DeltaVHeldPerSecond)
                    : "In flight, non-structural delta-V reruns at most once per interval; staging and part changes update at once.");

            GUILayout.BeginHorizontal();
            GUILayout.Label("Heap headroom", GUILayout.Width(LabelW));
            int mbv = Mathf.RoundToInt(GUILayout.HorizontalSlider(s.HeapHeadroomMb, 0, 4096, GUILayout.Width(120)) / 256f) * 256;
            if (mbv != s.HeapHeadroomMb) { s.HeapHeadroomMb = mbv; s.Save(); }
            GUILayout.Label(s.HeapHeadroomMb == 0 ? "off" : s.HeapHeadroomMb + " MB", Style.Small, GUILayout.Width(60));
            if (GUILayout.Button("Apply", GUILayout.Width(56))) HeapReserve.Apply();
            GUILayout.EndHorizontal();
            Hint("Free room kept in the managed heap so garbage collection runs less often. " + HeapReserve.Result);

            Toggle("Distant objects", ref s.DistantThrottle, () =>
            {
                int v = Mathf.RoundToInt(GUILayout.HorizontalSlider(s.DistantEvery, 2, 30, GUILayout.Width(120)));
                if (v != s.DistantEvery) { s.DistantEvery = v; s.Save(); }
                GUILayout.Label("1 in " + s.DistantEvery, Style.Small, GUILayout.Width(60));
            });
            Hint(!DistantThrottle.Installed
                ? "Needs Harmony (HarmonyKSP): not active."
                : string.Format(C, "Unloaded asteroids, unknown objects and debris far from your craft update 1 step in {0} (stock: every step). Now: {1} of {2} vessels throttled, {3:0} updates skipped/s.",
                    s.DistantEvery, DistantThrottle.Throttled, DistantThrottle.Tracked, Optimizer.DistantSkippedPerSecond));

            bool budget = s.ShadowBudget;
            Toggle("Shadow budget", ref s.ShadowBudget, () =>
            {
                float km = Mathf.Round(GUILayout.HorizontalSlider(s.ShadowDistanceCap / 1000f, 1, 50, GUILayout.Width(120)));
                if (Math.Abs(km * 1000f - s.ShadowDistanceCap) > 1) { s.ShadowDistanceCap = km * 1000f; s.Save(); }
                GUILayout.Label(km.ToString("0", C) + " km", Style.Small, GUILayout.Width(60));
            });
            if (budget && !s.ShadowBudget) ShadowBudget.TurnedOff();
            if (budget)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label("", GUILayout.Width(LabelW));
                GUILayout.Label("Cascades", Style.Small, GUILayout.Width(62));
                foreach (int n in new[] { 1, 2, 4 })
                    if (GUILayout.Button(n.ToString(C), s.ShadowCascadesCap == n ? Style.On : GUI.skin.button, GUILayout.Width(32))) { s.ShadowCascadesCap = n; s.Save(); }
                GUILayout.Space(10);
                if (GUILayout.Button("Main suns only", s.SunShadowsOnly ? Style.On : GUI.skin.button, GUILayout.Width(110))) { s.SunShadowsOnly = !s.SunShadowsOnly; s.Save(); if (!s.SunShadowsOnly) ShadowBudget.RestoreLights(); }
                GUILayout.FlexibleSpace();
                GUILayout.EndHorizontal();
            }
            Hint(s.ShadowBudget
                ? string.Format(C, "In flight and at the space centre: shadows reach at most {0:0} km with {1} cascade(s){2}. Others had set: {3}, {4}. Changes how shadows look.",
                    s.ShadowDistanceCap / 1000f, s.ShadowCascadesCap,
                    s.SunShadowsOnly ? $"; only the main suns cast shadows ({ShadowBudget.Brightest}; {ShadowBudget.LightsOff} other lights' shadows off)" : "",
                    ShadowBudget.ObservedDistance >= 0 ? (ShadowBudget.ObservedDistance / 1000f).ToString("0.#", C) + " km" : "-",
                    ShadowBudget.ObservedCascades >= 0 ? ShadowBudget.ObservedCascades + " cascades" : "-")
                : "Off: shadows as stock and your mods set them (now " + (QualitySettings.shadowDistance / 1000f).ToString("0.#", C) + " km, " + QualitySettings.shadowCascades + " cascades). Caps their distance and cascades when on.");

            if (HarmonyBridge.Present) PortedSection();

            bool zf = s.ZFightFix;
            Toggle("Z-fighting fix", ref s.ZFightFix, null);
            if (!zf && s.ZFightFix) ZFightFix.Request(0f);
            if (zf && !s.ZFightFix) ZFightFix.Clear();
            Hint("Where two parts' surfaces overlap in the same plane and flicker, the part closer to the root wins (then the one placed earlier); " +
                 "the other is drawn a hair behind. " + (HighLogic.LoadedSceneIsFlight || HighLogic.LoadedSceneIsEditor ? ZFightFix.Status : ""));

            bool enclosed = s.HideEnclosed;
            Toggle("Enclosed parts", ref s.HideEnclosed, null);
            if (enclosed && !s.HideEnclosed) EnclosedParts.ShowAll();
            Hint("Parts entirely inside a closed cargo bay, service bay or fairing aren't drawn while the camera is outside it." +
                 (HighLogic.LoadedSceneIsFlight ? $" Hidden now: {EnclosedParts.Hidden}." : ""));

            bool small = s.SmallPartShadows;
            Toggle("Small part shadows off", ref s.SmallPartShadows, () =>
            {
                float v = Mathf.Round(GUILayout.HorizontalSlider(s.SmallPartSize, 0.25f, 2f, GUILayout.Width(120)) * 20f) / 20f;
                if (Math.Abs(v - s.SmallPartSize) > 0.001f) { s.SmallPartSize = v; s.Save(); }
                GUILayout.Label("< " + s.SmallPartSize.ToString("0.##", C) + " m", Style.Small, GUILayout.Width(60));
            });
            if (small && !s.SmallPartShadows) SmallPartShadows.RestoreAll();
            Hint("Parts smaller than this (struts, lights, small antennas, RCS) cast no shadows: fewer draws per shadow cascade. Changes the look a little." +
                 (s.SmallPartShadows && HighLogic.LoadedSceneIsFlight ? $" Parts now: {SmallPartShadows.Parts}." : ""));

            Toggle("Deferred icons", ref s.LazyIcons, null);
            Hint("Builds part icons at the main menu instead of during loading (~7 s); any left are finished when you leave the main menu. " +
                 "Takes effect from the next launch. " + (LazyIcons.Pending > 0 ? $"Building: {LazyIcons.Pending} left. " : "") + LazyIcons.Status);


            bool reuse = s.ReuseCollisions;
            Toggle("Reuse collisions", ref s.ReuseCollisions, null);
            if (reuse != s.ReuseCollisions) CollisionReuse.Apply();
            Hint("Experimental: less garbage per physics step. A mod that keeps collision data after the event could misbehave.");

            bool timer = s.FrameTimer;
            Toggle("Frame timer", ref s.FrameTimer, null);
            if (timer != s.FrameTimer) { if (s.FrameTimer) FrameTimer.Install(); else FrameTimer.Uninstall(); }
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        void PortedSection()
        {
            GUILayout.Label("From Hyperdrive", Style.Header);
            foreach (var f in Ported.HyperdriveFeatures.All)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label(f.Label, GUILayout.Width(LabelW));
                bool on = f.Setting;
                if (GUILayout.Button(on ? "On" : "Off", on ? Style.On : GUI.skin.button, GUILayout.Width(48)))
                {
                    f.Setting = !on;
                    Settings.Current.Save();
                    if (f.Live) { if (f.Setting) f.Enable(); else f.Disable(); }
                }
                GUILayout.Label(f.Live || f.Setting == f.Active ? f.State : "from next launch", Style.Small);
                GUILayout.FlexibleSpace();
                GUILayout.EndHorizontal();
                Hint(f.Hint);
            }
        }

        void Toggle(string label, ref bool value, System.Action extra)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, GUILayout.Width(LabelW));
            // Extra controls follow the state before this click: adding controls in the middle of an event's pass makes
            // IMGUI's layout throw (the Layout pass counted fewer controls). They appear on the next pass.
            bool shown = value;
            if (GUILayout.Button(value ? "On" : "Off", value ? Style.On : GUI.skin.button, GUILayout.Width(48)))
            {
                value = !value;
                Settings.Current.Save();
            }
            if (shown) extra?.Invoke();
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
        }

        // ---------------- Profiler capture (development player only) ----------------

        // ---------------- Textures ----------------

        void TextureSection()
        {
            GUILayout.Label("Textures", Style.Section);
            if (!TextureAuditor.Done) { Hint("Audited at the main menu."); return; }
            GUILayout.Label($"{TextureAuditor.Count:N0} textures: ~{TextureReport.Size(TextureAuditor.Gpu)} video memory, {TextureReport.Size(TextureAuditor.Cpu)} CPU copies");
            GUILayout.Label($"Compressing the large uncompressed ones would save ~{TextureReport.Size(TextureAuditor.Saving)}", Style.Small);
            foreach (var m in TextureAuditor.Mods.Take(6))
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label(m.Mod, Style.Small, GUILayout.Width(LabelW + 40));
                GUILayout.Label(TextureReport.Size(m.Total), Style.Value, GUILayout.Width(80));
                GUILayout.Label(m.Uncompressed > 0 ? $"{m.Uncompressed} uncompressed" : "", Style.Small);
                GUILayout.EndHorizontal();
            }
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Scan again", GUILayout.Width(100))) TextureAuditor.Run();
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            Hint("Full list: GameData/KSPOptimizer/PluginData/TextureReport.txt");
        }

        // ---------------- Debug (collapsed) ----------------

        bool debugOpen;

        void DebugSection()
        {
            GUILayout.Space(6);
            bool open = debugOpen || DeepTiming.Recording;   // as before the click (see Toggle)
            if (GUILayout.Button(debugOpen ? "Hide debug" : "Show debug", Style.Link)) debugOpen = !debugOpen;
            if (!open) return;
            GUILayout.BeginHorizontal();
            GUILayout.Label("Deep timing", GUILayout.Width(LabelW));
            if (DeepTiming.Recording) GUILayout.Label("Recording...", Style.Small);
            else if (GUILayout.Button("Record 10 s", GUILayout.Width(100))) DeepTiming.Start(10);
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            Hint("Times every running script and camera for 10 s and writes a text report. The game pauses a few " +
                 "seconds when it starts and ends. " + (DeepTiming.Status.Length > 0 ? DeepTiming.Status : "Reports go to GameData/KSPOptimizer/PluginData/Profiles."));

            GUILayout.BeginHorizontal();
            GUILayout.Label("Render census", GUILayout.Width(LabelW));
            if (GUILayout.Button("Write report", GUILayout.Width(100))) RenderCensus.Run();
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            Hint("What the cameras draw now, by mod: renderers, materials, shadow casters, lights, and which mods change quality settings. " +
                 "Takes a few seconds. " + RenderCensus.Status);

            Toggle("Load timing", ref Settings.Current.LoadTiming, null);
            Hint("Times each mod's start-up, parts and part modules while KSP loads (from the next launch); report: PluginData/LoadTiming.txt. " +
                 LoadTiming.Summary);
        }

        static void Hint(string text) => GUILayout.Label(text, Style.Hint, GUILayout.Width(HintW));

        static Texture2D Solid(Color c)
        {
            var t = new Texture2D(1, 1, TextureFormat.ARGB32, false) { hideFlags = HideFlags.HideAndDontSave };
            t.SetPixel(0, 0, c); t.Apply();
            return t;
        }
    }
}
