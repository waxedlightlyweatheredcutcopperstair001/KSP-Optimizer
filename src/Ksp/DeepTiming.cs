using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using KSPOptimizer.Core;
using UnityEngine;

namespace KSPOptimizer
{
    /// <summary>
    /// A built-in profiler for a few seconds at a time. On start it puts a Harmony prefix + finalizer (its own Harmony
    /// ID, "KSPOptimizer.DeepTiming") on Update, FixedUpdate, LateUpdate and OnGUI of every MonoBehaviour type that
    /// has a live instance, and OnUpdate/OnFixedUpdate overrides of live PartModules, and times every camera from
    /// pre-cull to post-render. A call stack splits each method's own (exclusive) time from what it calls. At the end
    /// it removes exactly its own patches and writes PluginData/Profiles/DeepTiming-*.txt. Main thread only.
    /// </summary>
    internal static class DeepTiming
    {
        const string HarmonyId = "KSPOptimizer.DeepTiming";
        static readonly string[] Messages = { "Update", "FixedUpdate", "LateUpdate", "OnGUI" };
        static readonly string[] ModuleMessages = { "OnUpdate", "OnFixedUpdate" };

        public static bool Recording { get; private set; }
        public static string Status = "";
        public static string LastReport = "";

        static object harmony;
        static bool active, ended;
        static float until;

        // Methods and their totals (Stopwatch ticks).
        static readonly Dictionary<MethodBase, int> ids = new Dictionary<MethodBase, int>();
        static readonly List<MethodBase> methods = new List<MethodBase>();
        static long[] calls = new long[0], incl = new long[0], excl = new long[0];

        // Call stack.
        const int MaxDepth = 512;
        static int depth;
        static readonly int[] stackId = new int[MaxDepth];
        static readonly long[] stackStart = new long[MaxDepth], stackChild = new long[MaxDepth];

        // Cameras.
        static readonly Dictionary<int, long> cameraStart = new Dictionary<int, long>();
        static readonly Dictionary<string, CameraRow> cameraRows = new Dictionary<string, CameraRow>();

        // Session snapshot (frame timer totals at start and end).
        static long startFrames, endFrames;
        static double startMs, endMs, startReal, endReal;
        static readonly double[] startPhase = new double[FrameStats.Phases], endPhase = new double[FrameStats.Phases];
        static int patched, failed;
        static string scene = "";

        static readonly double TickMs = 1000.0 / Stopwatch.Frequency;
        public static string Folder => Path.Combine(Settings.Folder, "Profiles");

        public static void Start(float seconds)
        {
            if (Recording) return;
            if (!FrameTimer.Installed) { Status = "Turn the frame timer on first."; return; }
            harmony = HarmonyBridge.NewInstance(HarmonyId);
            if (harmony == null) { Status = "Needs Harmony (HarmonyKSP)."; return; }

            var sw = Stopwatch.StartNew();
            ids.Clear(); methods.Clear(); cameraStart.Clear(); cameraRows.Clear();
            foreach (var m in Targets())
            {
                ids[m] = methods.Count;
                methods.Add(m);
            }
            calls = new long[methods.Count]; incl = new long[methods.Count]; excl = new long[methods.Count];
            depth = 0;
            var prefix = typeof(DeepTiming).GetMethod(nameof(Prefix), BindingFlags.NonPublic | BindingFlags.Static);
            var finalizer = typeof(DeepTiming).GetMethod(nameof(Finalizer), BindingFlags.NonPublic | BindingFlags.Static);
            patched = failed = 0;
            var errors = new Dictionary<string, int>();
            foreach (var m in methods)
            {
                if (HarmonyBridge.PatchQuiet(harmony, m, prefix, finalizer, out string error)) patched++;
                else { failed++; errors[error ?? "?"] = errors.TryGetValue(error ?? "?", out int n) ? n + 1 : 1; }
            }
            if (patched == 0)
            {
                HarmonyBridge.UnpatchAll(harmony, HarmonyId);
                Status = "Couldn't patch anything: " + string.Join("; ", errors.Keys.Take(3).ToArray());
                Log.Warn("Deep timing: " + Status);
                return;
            }
            Camera.onPreCull += PreCull;
            Camera.onPostRender += PostRender;

            var st = FrameTimer.Stats;
            startFrames = st.SceneFrames; startMs = st.SceneMs;
            for (int i = 0; i < FrameStats.Phases; i++) startPhase[i] = st.ScenePhaseTotalMs((Phase)i);
            startReal = Time.realtimeSinceStartup;
            scene = HighLogic.LoadedScene.ToString();
            until = Time.realtimeSinceStartup + seconds;
            ended = false;
            active = true;
            Recording = true;
            Status = $"Recording {seconds:0} s ({patched} methods)...";
            Log.Info($"Deep timing started in {scene}: {patched} methods patched, {failed} failed ({sw.ElapsedMilliseconds} ms)" +
                     (errors.Count > 0 ? ". Errors: " + string.Join("; ", errors.Select(kv => $"{kv.Value}x {kv.Key}").Take(5).ToArray()) : "."));
        }

        /// <summary>Called every frame by the add-on.</summary>
        public static void Tick()
        {
            if (Recording && (ended || Time.realtimeSinceStartup >= until)) Finish();
        }

        /// <summary>Scene change: stop measuring now (the scene's frame totals are about to reset); finish next frame.</summary>
        public static void EndNow()
        {
            if (!Recording || ended) return;
            Snapshot();
        }

        static void Snapshot()
        {
            active = false;
            ended = true;
            var st = FrameTimer.Stats;
            endFrames = st.SceneFrames; endMs = st.SceneMs;
            for (int i = 0; i < FrameStats.Phases; i++) endPhase[i] = st.ScenePhaseTotalMs((Phase)i);
            endReal = Time.realtimeSinceStartup;
        }

        static void Finish()
        {
            if (!ended) Snapshot();
            Camera.onPreCull -= PreCull;
            Camera.onPostRender -= PostRender;
            var sw = Stopwatch.StartNew();
            HarmonyBridge.UnpatchAll(harmony, HarmonyId);
            long unpatchMs = sw.ElapsedMilliseconds;
            Recording = false;
            try
            {
                long frames = Math.Max(0, endFrames - startFrames);
                double frameMs = frames > 0 ? (endMs - startMs) / frames : 0;
                var phase = new double[FrameStats.Phases];
                for (int i = 0; i < FrameStats.Phases; i++) phase[i] = frames > 0 ? (endPhase[i] - startPhase[i]) / frames : 0;
                var modOf = ModNames();
                var rows = new List<SampleRow>();
                for (int i = 0; i < methods.Count; i++)
                {
                    if (calls[i] == 0) continue;
                    var m = methods[i];
                    rows.Add(new SampleRow
                    {
                        Mod = ModOf(m.DeclaringType, modOf),
                        Type = m.DeclaringType?.FullName ?? "?",
                        Method = m.Name,
                        Calls = calls[i],
                        InclusiveMs = incl[i] * TickMs,
                        ExclusiveMs = excl[i] * TickMs,
                    });
                }
                var cams = cameraRows.Values.ToList();
                string header = $"KSP Optimizer {Optimizer.Version} deep timing, {scene}, {DateTime.Now:yyyy-MM-dd HH:mm:ss}" +
                    (HighLogic.LoadedSceneIsFlight && FlightGlobals.ActiveVessel != null ? $", active vessel {FlightGlobals.ActiveVessel.parts.Count} parts" : "");
                string text = DeepReport.Build(header, frames, endReal - startReal, frameMs, phase, rows, cams, patched, failed);
                Directory.CreateDirectory(Folder);
                LastReport = Path.Combine(Folder, $"DeepTiming-{scene}-{DateTime.Now:yyyyMMdd-HHmmss}.txt");
                File.WriteAllText(LastReport, text);
                var top = DeepReport.ByMod(rows, frames).Take(6).Select(x => $"{x.Mod} {x.Total:0.0}").ToArray();
                Status = $"Saved: {LastReport}";
                Log.Info($"Deep timing done: {frames} frames, {frameMs:0.0} ms/frame; ms per frame by mod: {string.Join(", ", top)}. " +
                         $"Patches removed ({unpatchMs} ms). Report: {LastReport}");
            }
            catch (Exception e)
            {
                Status = "Report failed: " + e.Message;
                Log.Warn("Deep timing report failed: " + e);
            }
            methods.Clear(); ids.Clear();
        }

        // ---------------- What gets timed ----------------

        static IEnumerable<MethodBase> Targets()
        {
            var own = typeof(DeepTiming).Assembly;
            var live = new HashSet<Type>();
            foreach (var mb in UnityEngine.Object.FindObjectsOfType<MonoBehaviour>())
                if (mb != null) live.Add(mb.GetType());
            var found = new HashSet<MethodBase>();
            const BindingFlags F = BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            foreach (var type in live)
            {
                bool module = typeof(PartModule).IsAssignableFrom(type);
                for (var t = type; t != null && t != typeof(MonoBehaviour) && t != typeof(Behaviour); t = t.BaseType)
                {
                    if (t.Assembly == own || t.ContainsGenericParameters || t.Assembly.GetName().Name == "0Harmony") continue;
                    foreach (var name in Messages) Add(t.GetMethod(name, F, null, Type.EmptyTypes, null), found);
                    if (module && t != typeof(PartModule))
                        foreach (var name in ModuleMessages) Add(t.GetMethod(name, F, null, Type.EmptyTypes, null), found);
                }
            }
            return found;
        }

        static void Add(MethodInfo m, HashSet<MethodBase> found)
        {
            if (m == null || m.IsAbstract || m.ContainsGenericParameters) return;
            try { if (m.GetMethodBody() == null) return; } catch { return; }
            found.Add(m);
        }

        static Dictionary<Assembly, string> ModNames()
        {
            var d = new Dictionary<Assembly, string>();
            foreach (var la in AssemblyLoader.loadedAssemblies)
            {
                if (la?.assembly == null || d.ContainsKey(la.assembly)) continue;
                string url = la.url ?? "";
                string folder = url.Contains("/") ? url.Substring(0, url.IndexOf('/')) : url;
                d[la.assembly] = string.IsNullOrEmpty(folder) ? la.name : folder;
            }
            return d;
        }

        static string ModOf(Type t, Dictionary<Assembly, string> modOf)
        {
            if (t == null) return "?";
            var a = t.Assembly;
            if (modOf.TryGetValue(a, out string mod)) return mod;
            string n = a.GetName().Name;
            if (n == "Assembly-CSharp" || n == "Assembly-CSharp-firstpass") return "KSP (stock)";
            if (n.StartsWith("UnityEngine") || n.StartsWith("Unity.")) return "Unity";
            return n;
        }

        // ---------------- Harmony patches (main thread) ----------------

        static void Prefix(MethodBase __originalMethod)
        {
            int d = depth++;
            if (d >= MaxDepth) return;
            stackId[d] = active && __originalMethod != null && ids.TryGetValue(__originalMethod, out int id) ? id : -1;
            stackChild[d] = 0;
            stackStart[d] = Stopwatch.GetTimestamp();
        }

        static void Finalizer()
        {
            if (depth == 0) return;
            int d = --depth;
            if (d >= MaxDepth) return;
            long elapsed = Stopwatch.GetTimestamp() - stackStart[d];
            if (d > 0 && d - 1 < MaxDepth) stackChild[d - 1] += elapsed;
            int id = stackId[d];
            if (!active || id < 0 || id >= calls.Length) return;
            calls[id]++;
            incl[id] += elapsed;
            excl[id] += elapsed - stackChild[d];
        }

        // ---------------- Cameras ----------------

        static void PreCull(Camera c)
        {
            if (active && c != null) cameraStart[c.GetInstanceID()] = Stopwatch.GetTimestamp();
        }

        static void PostRender(Camera c)
        {
            if (!active || c == null || !cameraStart.TryGetValue(c.GetInstanceID(), out long start)) return;
            cameraStart.Remove(c.GetInstanceID());
            string name = string.IsNullOrEmpty(c.name) ? "(unnamed)" : c.name;
            if (!cameraRows.TryGetValue(name, out var row)) cameraRows[name] = row = new CameraRow { Name = name };
            row.Renders++;
            row.Ms += (Stopwatch.GetTimestamp() - start) * TickMs;
        }
    }
}
