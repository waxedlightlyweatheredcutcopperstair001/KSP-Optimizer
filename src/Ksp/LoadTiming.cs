using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using KSPOptimizer.Core;

namespace KSPOptimizer
{
    /// <summary>
    /// Part cache guard: stock keeps every part's drag cubes in KSP's PartDatabase.cfg; when the file is missing, all
    /// drag cubes are re-rendered (~45 s here). After a good load a copy goes to PluginData; if the file is missing at
    /// the next start, the copy is put back before parts are compiled. Stock still checks every entry against the
    /// part's file timestamps, so a stale copy costs nothing: changed parts are redone, the rest are reused.
    /// </summary>
    internal static class PartDatabaseGuard
    {
        static string Live => Path.Combine(KSPUtil.ApplicationRootPath, "PartDatabase.cfg");
        static string Backup => Path.Combine(Settings.Folder, "PartDatabase.backup.cfg");
        public static string Result = "";

        /// <summary>At start-up (before parts are compiled).</summary>
        public static void RestoreIfMissing()
        {
            try
            {
                if (File.Exists(Live))
                {
                    var fi = new FileInfo(Live);
                    Result = $"PartDatabase.cfg present ({fi.Length / 1024} KB, {fi.LastWriteTime:yyyy-MM-dd HH:mm}).";
                }
                else if (File.Exists(Backup))
                {
                    File.Copy(Backup, Live);
                    Result = "PartDatabase.cfg was missing: restored from the backup (drag cubes needn't be redone).";
                    Log.Warn("Part cache: " + Result);
                    return;
                }
                else Result = "PartDatabase.cfg missing and no backup yet: KSP will rebuild it.";
                Log.Info("Part cache: " + Result);
            }
            catch (Exception e) { Log.Warn("Part cache check failed: " + e.Message); }
        }

        /// <summary>At the main menu, after a load that finished.</summary>
        public static void BackUp()
        {
            try
            {
                if (!File.Exists(Live)) { Log.Warn("Part cache: PartDatabase.cfg missing after loading: no backup made."); return; }
                var fi = new FileInfo(Live);
                if (fi.Length < 1024) { Log.Warn($"Part cache: PartDatabase.cfg is only {fi.Length} bytes: not backed up."); return; }
                Directory.CreateDirectory(Settings.Folder);
                File.Copy(Live, Backup, true);
                Log.Info($"Part cache: PartDatabase.cfg ({fi.Length / 1024} KB) backed up.");
            }
            catch (Exception e) { Log.Warn("Part cache backup failed: " + e.Message); }
        }
    }

    /// <summary>
    /// Load timing: from KSP Optimizer's start (early in loading) to the main menu, times every add-on KSP creates
    /// (AddonLoader.StartAddon), every part compiled (PartLoader.ParsePart), every part module added and loaded
    /// (Part.AddModule, PartModule.Load) and every part icon (PartLoader.CreatePartIcon), with its own Harmony ID; at
    /// the main menu it removes its patches and writes PluginData/LoadTiming.txt.
    /// </summary>
    internal static class LoadTiming
    {
        const string HarmonyId = "KSPOptimizer.LoadTiming";
        static object harmony;
        public static bool Active { get; private set; }
        public static string ReportPath => Path.Combine(Settings.Folder, "LoadTiming.txt");
        public static string Summary = "";

        sealed class Acc { public string Kind, Mod, Name; public long Calls, Incl, Excl; }
        static readonly Dictionary<string, Acc> acc = new Dictionary<string, Acc>();
        static Dictionary<Assembly, string> modOf;

        const int MaxDepth = 256;
        static int depth;
        static readonly Acc[] stackAcc = new Acc[MaxDepth];
        static readonly long[] stackStart = new long[MaxDepth], stackChild = new long[MaxDepth];
        static readonly double TickMs = 1000.0 / Stopwatch.Frequency;

        public static void Start()
        {
            if (Active || !Settings.Current.LoadTiming) return;
            harmony = HarmonyBridge.NewInstance(HarmonyId);
            if (harmony == null) { Summary = "Needs Harmony."; return; }
            modOf = ModNames();
            var fin = M(nameof(Finalizer));
            int ok = 0;
            const BindingFlags F = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            ok += Patch(typeof(AddonLoader).GetMethod("StartAddon", F), M(nameof(AddonPrefix)), fin);
            ok += Patch(typeof(PartLoader).GetMethod("ParsePart", F), M(nameof(PartPrefix)), fin);
            // With deferred icons on, the icon method is skipped during loading (a second prefix there would unbalance the timer).
            if (!Settings.Current.LazyIcons) ok += Patch(typeof(PartLoader).GetMethod("CreatePartIcon", F), M(nameof(IconPrefix)), fin);
            ok += Patch(typeof(Part).GetMethod("AddModule", F, null, new[] { typeof(ConfigNode), typeof(bool) }, null), M(nameof(AddModulePrefix)), fin);
            ok += Patch(typeof(PartModule).GetMethod("Load", F, null, new[] { typeof(ConfigNode) }, null), M(nameof(ModuleLoadPrefix)), fin);
            Active = ok > 0;
            Log.Info($"Load timing on: {ok} of {(Settings.Current.LazyIcons ? 4 : 5)} loading steps timed.");
        }

        static MethodInfo M(string n) => typeof(LoadTiming).GetMethod(n, BindingFlags.NonPublic | BindingFlags.Static);

        static int Patch(MethodBase original, MethodInfo prefix, MethodInfo fin)
        {
            if (original == null) return 0;
            if (HarmonyBridge.PatchQuiet(harmony, original, prefix, fin, out string err)) return 1;
            Log.Warn($"Load timing: couldn't time {original.DeclaringType?.Name}.{original.Name}: {err}");
            return 0;
        }

        /// <summary>At the main menu: remove the patches and write the report.</summary>
        public static void Finish()
        {
            if (!Active) return;
            Active = false;
            HarmonyBridge.UnpatchAll(harmony, HarmonyId);
            try
            {
                foreach (var a in acc.Values)
                    if (a.Mod == "")
                    {
                        Type t = null;
                        try { t = AssemblyLoader.GetClassByName(typeof(PartModule), a.Name); } catch { }
                        a.Mod = t != null ? ModOf(t) : "?";
                    }
                var rows = acc.Values.Select(a => new LoadRow
                {
                    Kind = a.Kind, Mod = a.Mod, Name = a.Name, Calls = a.Calls, InclusiveMs = a.Incl * TickMs, ExclusiveMs = a.Excl * TickMs,
                }).ToList();
                Directory.CreateDirectory(Settings.Folder);
                File.WriteAllText(ReportPath, LoadReport.Build($"KSP Optimizer {Optimizer.Version} load timing, {DateTime.Now:yyyy-MM-dd HH:mm}", rows));
                var top = rows.GroupBy(r => r.Mod).Select(g => new { g.Key, S = g.Sum(r => r.ExclusiveMs) / 1000 })
                    .OrderByDescending(x => x.S).Take(8).Select(x => $"{x.Key} {x.S:0.0} s").ToArray();
                Summary = "Biggest: " + string.Join(", ", top);
                Log.Info($"Load timing: {Summary}. Report: {ReportPath}");
            }
            catch (Exception e) { Log.Warn("Load timing report failed: " + e.Message); }
            acc.Clear();
        }

        // ---------------- Patches ----------------

        static void AddonPrefix(Type type, KSPAddon.Startup level) => Push("Add-on", type, (type?.FullName ?? "?") + " [" + level + "]");
        static void PartPrefix(UrlDir.UrlConfig urlConfig)
        {
            string url = urlConfig?.url ?? "?";
            Push("Part", url.Contains("/") ? url.Substring(0, url.IndexOf('/')) : url, url);
        }
        static void IconPrefix() => Push("Part icon", "KSP (stock)", "part icons");
        static void AddModulePrefix(ConfigNode node)
        {
            // The module's mod is looked up once per name in Finish, not on every call.
            Push("Module add", "", node?.GetValue("name") ?? "?");
        }
        static void ModuleLoadPrefix(PartModule __instance)
        {
            var t = __instance != null ? __instance.GetType() : null;
            Push("Module load", t, t?.Name ?? "?");
        }

        static void Push(string kind, Type t, string name) => Push(kind, ModOf(t), name);

        static void Push(string kind, string mod, string name)
        {
            int d = depth++;
            if (d >= MaxDepth) return;
            Acc a = null;
            if (Active)
            {
                string key = kind + "|" + mod + "|" + name;
                if (!acc.TryGetValue(key, out a)) acc[key] = a = new Acc { Kind = kind, Mod = mod, Name = name };
            }
            stackAcc[d] = a;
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
            var a = stackAcc[d];
            stackAcc[d] = null;
            if (a == null) return;
            a.Calls++;
            a.Incl += elapsed;
            a.Excl += elapsed - stackChild[d];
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

        static string ModOf(Type t)
        {
            if (t == null) return "?";
            if (modOf != null && modOf.TryGetValue(t.Assembly, out string m)) return m;
            string n = t.Assembly.GetName().Name;
            return n == "Assembly-CSharp" || n == "Assembly-CSharp-firstpass" ? "KSP (stock)" : n;
        }
    }
}
