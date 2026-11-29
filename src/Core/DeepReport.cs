using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace KSPOptimizer.Core
{
    /// <summary>One timed method over a deep-timing session (milliseconds are totals for the whole session).</summary>
    public sealed class SampleRow
    {
        public string Mod = "";      // mod folder (or "KSP (stock)")
        public string Type = "";
        public string Method = "";   // Update, FixedUpdate, LateUpdate, OnGUI, OnUpdate, OnFixedUpdate
        public long Calls;
        public double InclusiveMs, ExclusiveMs;
    }

    public sealed class CameraRow
    {
        public string Name = "";
        public long Renders;
        public double Ms;
    }

    /// <summary>Which frame phase a timed method belongs to (for the coverage line).</summary>
    public static class DeepPhases
    {
        public static Phase? Of(string method)
        {
            switch (method)
            {
                case "FixedUpdate": case "OnFixedUpdate": return Phase.FixedScripts;
                case "Update": case "OnUpdate": return Phase.UpdateScripts;
                case "LateUpdate": return Phase.LateScripts;
                default: return null;   // OnGUI and others
            }
        }
    }

    /// <summary>The deep-timing text report: per mod, per method, per camera, in ms per frame.</summary>
    public static class DeepReport
    {
        static readonly CultureInfo C = CultureInfo.InvariantCulture;

        public sealed class ModLine
        {
            public string Mod = "";
            public double Fixed, Update, Late, Gui, Other;
            public double Total => Fixed + Update + Late + Gui + Other;
        }

        /// <summary>Exclusive time per mod and per kind of call, in ms per frame, biggest first.</summary>
        public static List<ModLine> ByMod(IEnumerable<SampleRow> rows, long frames)
        {
            double f = Math.Max(1, frames);
            var d = new Dictionary<string, ModLine>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in rows)
            {
                if (!d.TryGetValue(r.Mod, out var m)) d[r.Mod] = m = new ModLine { Mod = r.Mod };
                double v = r.ExclusiveMs / f;
                var ph = DeepPhases.Of(r.Method);
                if (ph == Phase.FixedScripts) m.Fixed += v;
                else if (ph == Phase.UpdateScripts) m.Update += v;
                else if (ph == Phase.LateScripts) m.Late += v;
                else if (r.Method == "OnGUI") m.Gui += v;
                else m.Other += v;
            }
            return d.Values.OrderByDescending(m => m.Total).ThenBy(m => m.Mod, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>Share of a frame phase the timed methods explain (exclusive time), 0..1+; NaN if the phase is 0.</summary>
        public static double Coverage(IEnumerable<SampleRow> rows, Phase phase, long frames, double phaseMsPerFrame)
        {
            if (phaseMsPerFrame <= 0 || frames <= 0) return double.NaN;
            double sum = rows.Where(r => DeepPhases.Of(r.Method) == phase).Sum(r => r.ExclusiveMs);
            return sum / frames / phaseMsPerFrame;
        }

        public static string Build(string header, long frames, double seconds, double frameMs, double[] phaseMs,
                                   IList<SampleRow> rows, IList<CameraRow> cameras, int patched, int failed, int maxMethods = 80)
        {
            var sb = new StringBuilder();
            double f = Math.Max(1, frames);
            sb.AppendLine(header);
            sb.AppendLine();
            sb.AppendLine(string.Format(C, "{0} frames in {1:0.0} s: {2:0.0} fps, {3:0.0} ms per frame (timing overhead included).",
                frames, seconds, FrameStats.Fps(frameMs), frameMs));
            if (phaseMs != null && phaseMs.Length >= FrameStats.Phases)
            {
                sb.AppendLine(string.Format(C, "Frame timer, ms per frame: physics {0:0.0}, physics scripts {1:0.0}, update {2:0.0}, late update {3:0.0}, " +
                    "UI canvases {4:0.0}, rendering {5:0.0}, present/GPU {6:0.0}, other {7:0.0}.",
                    phaseMs[0], phaseMs[1], phaseMs[2], phaseMs[3], phaseMs[4], phaseMs[5], phaseMs[6], phaseMs[7]));
                sb.AppendLine("Timed methods explain (exclusive time): " + string.Join(", ", new[]
                {
                    Pct("physics scripts", Coverage(rows, Phase.FixedScripts, frames, phaseMs[1])),
                    Pct("update", Coverage(rows, Phase.UpdateScripts, frames, phaseMs[2])),
                    Pct("late update", Coverage(rows, Phase.LateScripts, frames, phaseMs[3])),
                }) + ". The rest is coroutines, engine callbacks and code called from elsewhere.");
            }
            sb.AppendLine($"Methods timed: {patched} (Update, FixedUpdate, LateUpdate, OnGUI of every live MonoBehaviour type; OnUpdate/OnFixedUpdate of live PartModules)" +
                          (failed > 0 ? $"; {failed} couldn't be patched." : "."));
            sb.AppendLine("Exclusive = the method's own time, without timed methods it calls. Inclusive = with them.");
            sb.AppendLine();

            sb.AppendLine("Per mod, exclusive ms per frame:");
            sb.AppendLine(string.Format(C, "{0,-34} {1,8} {2,8} {3,8} {4,8} {5,8} {6,8}", "Mod", "Total", "Physics", "Update", "Late", "OnGUI", "Other"));
            foreach (var m in ByMod(rows, frames).Where(m => m.Total >= 0.005))
                sb.AppendLine(string.Format(C, "{0,-34} {1,8:0.00} {2,8:0.00} {3,8:0.00} {4,8:0.00} {5,8:0.00} {6,8:0.00}",
                    Trim(m.Mod, 34), m.Total, m.Fixed, m.Update, m.Late, m.Gui, m.Other));
            sb.AppendLine();

            sb.AppendLine($"Top methods by exclusive time (up to {maxMethods}), ms per frame:");
            sb.AppendLine(string.Format(C, "{0,8} {1,8} {2,9}  {3}", "Excl", "Incl", "Calls/fr", "Mod: Type.Method"));
            foreach (var r in rows.OrderByDescending(r => r.ExclusiveMs).ThenBy(r => r.Type, StringComparer.Ordinal).Take(maxMethods))
                sb.AppendLine(string.Format(C, "{0,8:0.000} {1,8:0.000} {2,9:0.#}  {3}: {4}.{5}",
                    r.ExclusiveMs / f, r.InclusiveMs / f, r.Calls / f, r.Mod, r.Type, r.Method));
            sb.AppendLine();

            sb.AppendLine("Cameras (main-thread time from culling to the end of rendering; image effects not included), ms per frame:");
            sb.AppendLine(string.Format(C, "{0,8} {1,9}  {2}", "ms", "Renders/fr", "Camera"));
            foreach (var c in cameras.OrderByDescending(c => c.Ms).ThenBy(c => c.Name, StringComparer.Ordinal))
                sb.AppendLine(string.Format(C, "{0,8:0.00} {1,9:0.##}  {2}", c.Ms / f, c.Renders / f, c.Name));
            return sb.ToString();
        }

        static string Pct(string what, double v) => double.IsNaN(v) ? what + " -" : what + " " + (v * 100).ToString("0", C) + "%";

        static string Trim(string s, int n) => s.Length <= n ? s : s.Substring(0, n - 1) + "~";
    }
}
