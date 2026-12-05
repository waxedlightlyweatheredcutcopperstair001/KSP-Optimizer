using System;
using System.Globalization;
using System.Linq;
using KSP.UI.Screens;
using KSPOptimizer.Core;
using UnityEngine;
using UnityEngine.Profiling;

namespace KSPOptimizer
{
    /// <summary>
    /// The one KSP Optimizer object: lives for the whole session. At the first main menu it logs the diagnostics,
    /// installs the frame timer and the delta-V cap, applies the collision and heap settings and audits the textures
    /// (nothing runs during loading). Each scene's frame-time summary goes to KSP.log when the scene ends.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class Optimizer : MonoBehaviour
    {
        public static readonly string Version = typeof(Optimizer).Assembly
            .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .Cast<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion ?? "?";

        internal static Optimizer Instance;
        internal static double GcPerMinute, DeltaVRunsPerSecond, DeltaVHeldPerSecond;

        const string LockId = "KSPOptimizerWindow";
        static readonly CultureInfo C = CultureInfo.InvariantCulture;
        static readonly string[] Short = { "physics", "physics scripts", "update", "late update", "UI canvases", "rendering", "present/GPU", "other" };

        MainWindow window;   // made in Awake: Unity forbids Application.dataPath (settings path) in a constructor
        ApplicationLauncherButton button;
        Texture2D icon;
        bool started, locked, buttonLogged;
        float nextTick;
        int gcLast = -1, gcSceneStart;
        float gcLastTime, sceneStart;
        int dvRuns, dvHeld;
        long distantSkipped;
        internal static double DistantSkippedPerSecond;

        void Awake()
        {
            if (Instance != null) { Destroy(gameObject); return; }
            Instance = this;
            DontDestroyOnLoad(gameObject);
            window = new MainWindow();
            Log.Info($"KSP Optimizer {Version}. Settings: {Settings.Current}.");
            // Loading-time work has to start here, before parts are compiled.
            Diagnostics.WatchPixelLights("start-up");
            Step("old part cache backup", PartCacheCleanup.Run);
            HarmonyBridge.Init();
            if (HarmonyBridge.Present) Step("Hyperdrive features", EnablePorted);
            Step("deferred icons", LazyIcons.Install);
            Step("load timing", LoadTiming.Start);
            GameEvents.onLevelWasLoadedGUIReady.Add(OnSceneReady);
            GameEvents.onGameSceneLoadRequested.Add(OnSceneLeaving);
            GameEvents.onGUIApplicationLauncherReady.Add(AddButton);
            GameEvents.onGUIApplicationLauncherDestroyed.Add(RemoveButton);
        }

        void OnDestroy()
        {
            if (Instance != this) return;
            GameEvents.onLevelWasLoadedGUIReady.Remove(OnSceneReady);
            GameEvents.onGameSceneLoadRequested.Remove(OnSceneLeaving);
            GameEvents.onGUIApplicationLauncherReady.Remove(AddButton);
            GameEvents.onGUIApplicationLauncherDestroyed.Remove(RemoveButton);
            Unlock();
            Instance = null;
        }

        void OnSceneReady(GameScenes scene)
        {
            if (scene == GameScenes.MAINMENU) StartUp();
            if (HarmonyBridge.Present) Step("Hyperdrive features (scene)", () => PortedSceneReady(scene));
            Diagnostics.WatchPixelLights(scene.ToString());
            // The summary covers the scene from when it's ready, not the load before it.
            FrameTimer.Stats.ResetScene();
            gcSceneStart = GC.CollectionCount(0);
            sceneStart = Time.realtimeSinceStartup;
        }

        void StartUp()
        {
            if (started) return;
            started = true;
            Step("load timing report", LoadTiming.Finish);
            Step("diagnostics", Diagnostics.LogOnce);
            if (Settings.Current.FrameTimer) Step("frame timer", FrameTimer.Install);
            Step("delta-V cap", DeltaVCap.Install);
            Step("distant objects", DistantThrottle.Install);
            Step("shadow budget", ShadowBudget.Install);
            Step("z-fighting fix", ZFightFix.Install);
            Step("collision reuse", CollisionReuse.Apply);
            Step("heap headroom", HeapReserve.Apply);
            Step("texture audit", TextureAuditor.Run);
            Log.Info($"Started (development player: isDebugBuild {Debug.isDebugBuild}, Profiler.supported {UnityEngine.Profiling.Profiler.supported}).");
        }

        // Kept out of line: these touch HarmonyLib types, which can't load without HarmonyKSP.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static void EnablePorted() => Ported.HyperdriveFeatures.EnableAll();

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static void PortedSceneReady(GameScenes scene) => Ported.HyperdriveFeatures.SceneReady(scene);

        /// <summary>One start-up step; a failure is logged and the others still run.</summary>
        static void Step(string what, Action a)
        {
            try { a(); }
            catch (Exception e) { Log.Error($"Start-up step '{what}' failed: {e}"); }
        }

        void OnSceneLeaving(GameScenes next)
        {
            Unlock();
            DeepTiming.EndNow();
            DistantThrottle.Clear();
            ShadowBudget.Reset();
            EnclosedParts.Clear();
            SmallPartShadows.RestoreAll();
            // Icons must be complete before any scene that shows them.
            Step("deferred icons (finish)", () => LazyIcons.Work(0));
            if (!started || !FrameTimer.Installed) return;
            var st = FrameTimer.Stats;
            float secs = Time.realtimeSinceStartup - sceneStart;
            if (st.SceneFrames < 60 || secs < 5) return;
            var parts = string.Join(", ", Enumerable.Range(0, FrameStats.Phases)
                .Select(i => $"{Short[i]} {st.SceneAveragePhaseMs((Phase)i).ToString("0.0", C)}").ToArray());
            int gcs = GC.CollectionCount(0) - gcSceneStart;
            string vessel = (HighLogic.LoadedSceneIsFlight && FlightGlobals.ActiveVessel != null
                ? $"; active vessel {FlightGlobals.ActiveVessel.parts.Count} parts, {FlightGlobals.VesselsLoaded.Count} loaded" : "")
                + (FlightGlobals.Vessels != null ? $"; {FlightGlobals.Vessels.Count} vessels, {DistantThrottle.Throttled} distant objects throttled" : "");
            Log.Info(string.Format(C, "Scene {0}: {1:0} s, {2:0.0} fps ({3:0.0} ms), {4} frames over {5:0} ms; ms per frame: {6}; GC {7:0.#}/min{8}.",
                HighLogic.LoadedScene, secs, FrameStats.Fps(st.SceneAverageFrameMs), st.SceneAverageFrameMs, st.SceneSlowFrames,
                FrameStats.SlowFrameMs, parts, gcs / Math.Max(secs / 60f, 1e-3f), vessel));
        }

        void Update()
        {
            if (!started)
            {
                // Fallback if the GUI-ready event for the first main menu was missed.
                if (HighLogic.LoadedScene != GameScenes.MAINMENU || Time.timeSinceLevelLoad < 2f) return;
                StartUp();
                FrameTimer.Stats.ResetScene();
                gcSceneStart = GC.CollectionCount(0);
                sceneStart = Time.realtimeSinceStartup;
            }
            DeepTiming.Tick();
            LazyIcons.Work(8);
            EnclosedParts.Tick();
            ZFightFix.Tick();
            float now = Time.realtimeSinceStartup;
            if (now < nextTick) return;
            float dt = nextTick > 0 ? now - (nextTick - 1f) : 1f;
            nextTick = now + 1f;

            Portraits.Tick();
            DistantThrottle.Refresh();
            ShadowBudget.Tick();
            SmallPartShadows.Tick();
            Diagnostics.WatchPixelLights(HighLogic.LoadedScene.ToString());
            DistantSkippedPerSecond = (DistantThrottle.Skipped - distantSkipped) / Math.Max(dt, 0.1f);
            distantSkipped = DistantThrottle.Skipped;

            int gc = GC.CollectionCount(0);
            if (gcLast >= 0 && now > gcLastTime)
                GcPerMinute = 0.7 * GcPerMinute + 0.3 * ((gc - gcLast) * 60.0 / (now - gcLastTime));
            gcLast = gc; gcLastTime = now;

            int runs = DeltaVCap.Runs, held = DeltaVCap.Held;
            DeltaVRunsPerSecond = (runs - dvRuns) / Math.Max(dt, 0.1f);
            DeltaVHeldPerSecond = (held - dvHeld) / Math.Max(dt, 0.1f);
            dvRuns = runs; dvHeld = held;
        }

        void OnGUI()
        {
            if (window == null || !window.Visible) { Unlock(); return; }
            window.Draw();
            // Keep clicks and scrolling on the window from reaching the game.
            var mouse = new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y);
            if (window.Contains(mouse)) Lock(); else Unlock();
        }

        void Lock()
        {
            if (locked) return;
            InputLockManager.SetControlLock(ControlTypes.ALLBUTCAMERAS, LockId);
            locked = true;
        }

        void Unlock()
        {
            if (!locked) return;
            InputLockManager.RemoveControlLock(LockId);
            locked = false;
        }

        internal void SetVisible(bool on)
        {
            if (window == null) return;
            window.Visible = on;
            if (!on) Unlock();
            if (button != null)
            {
                if (on) button.SetTrue(false); else button.SetFalse(false);
            }
        }

        void AddButton()
        {
            if (button != null || ApplicationLauncher.Instance == null) return;
            try
            {
                if (icon == null) icon = Style.Icon();
                button = ApplicationLauncher.Instance.AddModApplication(() => SetVisible(true), () => SetVisible(false), null, null, null, null,
                    ApplicationLauncher.AppScenes.SPACECENTER | ApplicationLauncher.AppScenes.FLIGHT | ApplicationLauncher.AppScenes.MAPVIEW |
                    ApplicationLauncher.AppScenes.VAB | ApplicationLauncher.AppScenes.SPH | ApplicationLauncher.AppScenes.TRACKSTATION, icon);
                if (window != null && window.Visible) button.SetTrue(false);
                if (!buttonLogged) { buttonLogged = true; Log.Info($"Toolbar button added ({HighLogic.LoadedScene})."); }
            }
            catch (Exception e) { Log.Error("Couldn't add the toolbar button: " + e); }
        }

        void RemoveButton()
        {
            if (button != null && ApplicationLauncher.Instance != null) ApplicationLauncher.Instance.RemoveModApplication(button);
            button = null;
        }
    }
}
