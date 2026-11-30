using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace KSPOptimizer.Core
{
    /// <summary>
    /// The distant-object throttle's rules. A throttled vessel runs its per-step update every <c>every</c>-th call
    /// (counters start staggered), and always once 10 s of game time have passed, so high time warp
    /// behaves as stock.
    /// </summary>
    public static class ThrottleRule
    {
        public const double MaxGameSeconds = 10;   // an SOI change is noticed within 10 s of game time at most
        public const double MinSafeDistance = 500e3;   // m

        public static bool Run(long counter, int every, double gameSecondsSinceLast, double maxGameSeconds = MaxGameSeconds)
        {
            if (every <= 1) return true;
            if (double.IsNaN(gameSecondsSinceLast) || gameSecondsSinceLast < 0 || gameSecondsSinceLast >= maxGameSeconds) return true;
            return counter % every == 0;
        }

        /// <summary>Vessel types that may be throttled: untracked/space objects, debris, unknown.</summary>
        public static bool ThrottledType(string vesselType)
            => vesselType == "SpaceObject" || vesselType == "Debris" || vesselType == "Unknown";

        /// <summary>Closer than this to the active vessel, never throttle: 4x its load range, at least 500 km.</summary>
        public static double SafeDistance(double loadRange)
            => Math.Max(MinSafeDistance, double.IsNaN(loadRange) ? 0 : 4 * loadRange);

        /// <summary>Starting counter, so vessels don't all update on the same step.</summary>
        public static long Stagger(uint id, int every) => every <= 1 ? 0 : id % (uint)every;
    }

    /// <summary>The shadow budget's caps.</summary>
    public static class ShadowRule
    {
        /// <summary>Distance capped at <c>cap</c> metres (cap 0 or less = no cap).</summary>
        public static float CapDistance(float distance, float cap) => cap > 0 && distance > cap ? cap : distance;

        /// <summary>Cascades capped at 1, 2 or 4 (Unity's only values).</summary>
        public static int CapCascades(int cascades, int cap)
        {
            if (cap <= 0 || cascades <= cap) return cascades;
            return cap >= 4 ? 4 : cap >= 2 ? 2 : 1;
        }

        /// <summary>
        /// Which directional lights keep their shadows: brightest first, a light is kept if it lights a layer that no
        /// brighter kept light already covers (so the local sun, the scaled-space sun and the IVA sun each keep theirs,
        /// while extra stars lighting the same layers lose theirs). Returns the indices kept.
        /// </summary>
        public static List<int> KeepByCoverage(IList<float> brightness, IList<int> cullingMask)
        {
            var order = Enumerable.Range(0, brightness.Count).Where(i => brightness[i] > 0)
                .OrderByDescending(i => brightness[i]).ThenBy(i => i).ToList();
            var kept = new List<int>();
            int covered = 0;
            foreach (int i in order)
            {
                if ((cullingMask[i] & ~covered) == 0) continue;
                kept.Add(i);
                covered |= cullingMask[i];
            }
            return kept;
        }

        /// <summary>How bright a light is, to pick the sun that keeps shadows.</summary>
        public static float Brightness(float intensity, float r, float g, float b)
            => intensity <= 0 ? 0 : intensity * System.Math.Max(r, System.Math.Max(g, b));
    }

    /// <summary>Rules for hiding parts inside closed bays and for small parts' shadows (positions in metres, any frame).</summary>
    public static class PartCullRule
    {
        /// <summary>A box (min/max corners) grown by a tolerance on every side.</summary>
        public static void Grow(ref double minX, ref double minY, ref double minZ, ref double maxX, ref double maxY, ref double maxZ, double by)
        {
            minX -= by; minY -= by; minZ -= by; maxX += by; maxY += by; maxZ += by;
        }

        public static bool Inside(double x, double y, double z, double minX, double minY, double minZ, double maxX, double maxY, double maxZ)
            => x >= minX && x <= maxX && y >= minY && y <= maxY && z >= minZ && z <= maxZ;

        /// <summary>Tolerance for "inside the bay": 2% of the bay's largest side, at least 5 cm.</summary>
        public static double Tolerance(double largestSide) => Math.Max(0.05, 0.02 * largestSide);

        /// <summary>Camera margin: the camera must be this far outside the bay's box (1 m, or 10% of its largest side).</summary>
        public static double CameraMargin(double largestSide) => Math.Max(1.0, 0.1 * largestSide);

        /// <summary>A part is "small" when its largest side is under the threshold (threshold 0 = off).</summary>
        public static bool IsSmall(double largestSide, double threshold) => threshold > 0 && largestSide > 0 && largestSide < threshold;
    }

    /// <summary>One timed thing during loading (an add-on, a part, a module type, part icons).</summary>
    public sealed class LoadRow
    {
        public string Kind = "";     // Add-on, Part, Module load, Module add, Part icon
        public string Mod = "";
        public string Name = "";
        public long Calls;
        public double InclusiveMs, ExclusiveMs;
    }

    public static class LoadReport
    {
        static readonly CultureInfo C = CultureInfo.InvariantCulture;

        public static string Build(string header, IList<LoadRow> rows, int top = 30)
        {
            var sb = new StringBuilder();
            sb.AppendLine(header);
            sb.AppendLine("Exclusive = time in that item itself, not counting timed items inside it. Add-on = its Awake when KSP");
            sb.AppendLine("creates it (add-ons created before KSP Optimizer's own, at the very start, aren't seen).");
            sb.AppendLine();
            sb.AppendLine("Totals by kind (exclusive):");
            foreach (var g in rows.GroupBy(r => r.Kind).OrderByDescending(g => g.Sum(r => r.ExclusiveMs)))
                sb.AppendLine(string.Format(C, "  {0,-12} {1,9:0.0} s   {2,7} calls", g.Key, g.Sum(r => r.ExclusiveMs) / 1000, g.Sum(r => r.Calls)));
            sb.AppendLine();
            sb.AppendLine("By mod, exclusive seconds:");
            sb.AppendLine(string.Format(C, "  {0,-34} {1,8} {2,8} {3,8} {4,8} {5,8}", "Mod", "Total", "Add-ons", "Parts", "Modules", "Icons"));
            foreach (var g in rows.GroupBy(r => r.Mod, StringComparer.OrdinalIgnoreCase)
                         .Select(g => new
                         {
                             Mod = g.Key,
                             Total = g.Sum(r => r.ExclusiveMs),
                             Addon = g.Where(r => r.Kind == "Add-on").Sum(r => r.ExclusiveMs),
                             Part = g.Where(r => r.Kind == "Part").Sum(r => r.ExclusiveMs),
                             Module = g.Where(r => r.Kind.StartsWith("Module")).Sum(r => r.ExclusiveMs),
                             Icon = g.Where(r => r.Kind == "Part icon").Sum(r => r.ExclusiveMs),
                         })
                         .Where(x => x.Total >= 50).OrderByDescending(x => x.Total).Take(top))
                sb.AppendLine(string.Format(C, "  {0,-34} {1,8:0.0} {2,8:0.0} {3,8:0.0} {4,8:0.0} {5,8:0.0}",
                    Trim(g.Mod, 34), g.Total / 1000, g.Addon / 1000, g.Part / 1000, g.Module / 1000, g.Icon / 1000));
            Section(sb, "Slowest part-module types (exclusive, all parts together)", rows.Where(r => r.Kind.StartsWith("Module")), top, true);
            Section(sb, "Slowest parts (inclusive: model, modules, icon)", rows.Where(r => r.Kind == "Part"), top, false);
            Section(sb, "Slowest add-ons (Awake)", rows.Where(r => r.Kind == "Add-on"), top, false);
            return sb.ToString();
        }

        static void Section(StringBuilder sb, string title, IEnumerable<LoadRow> rows, int top, bool exclusive)
        {
            sb.AppendLine();
            sb.AppendLine(title + ":");
            sb.AppendLine(string.Format(C, "  {0,9} {1,7} {2,9}  {3}", "Total ms", "Calls", "ms/call", "Mod: name"));
            foreach (var r in rows.OrderByDescending(r => exclusive ? r.ExclusiveMs : r.InclusiveMs).ThenBy(r => r.Name, StringComparer.Ordinal).Take(top))
            {
                double ms = exclusive ? r.ExclusiveMs : r.InclusiveMs;
                sb.AppendLine(string.Format(C, "  {0,9:0} {1,7} {2,9:0.00}  {3}: {4}{5}", ms, r.Calls, r.Calls > 0 ? ms / r.Calls : 0, r.Mod, r.Name,
                    r.Kind.StartsWith("Module") ? " (" + r.Kind.ToLowerInvariant() + ")" : ""));
            }
        }

        static string Trim(string s, int n) => s.Length <= n ? s : s.Substring(0, n - 1) + "~";
    }

    /// <summary>One group of renderers in the render census (a mod's parts, or a scene object's hierarchy).</summary>
    public sealed class CensusRow
    {
        public string Group = "";
        public int Renderers, MaterialSlots, ShadowCasters;
        public long Vertices;
    }

    public static class RenderReport
    {
        static readonly CultureInfo C = CultureInfo.InvariantCulture;

        /// <summary>Draws a renderer costs per frame, roughly: one per material slot, plus one per shadow cascade if it casts shadows.</summary>
        public static long DrawEstimate(CensusRow r, int cascades) => r.MaterialSlots + (long)r.ShadowCasters * Math.Max(0, cascades);

        public static string Groups(IList<CensusRow> rows, int cascades, int top = 40)
        {
            var sb = new StringBuilder();
            sb.AppendLine(string.Format(C, "  {0,-46} {1,9} {2,9} {3,8} {4,10} {5,10}", "Group", "Renderers", "Materials", "Shadows", "Vertices", "Draws est."));
            foreach (var r in rows.OrderByDescending(r => DrawEstimate(r, cascades)).ThenBy(r => r.Group, StringComparer.Ordinal).Take(top))
                sb.AppendLine(string.Format(C, "  {0,-46} {1,9} {2,9} {3,8} {4,10} {5,10}",
                    r.Group.Length <= 46 ? r.Group : r.Group.Substring(0, 45) + "~", r.Renderers, r.MaterialSlots, r.ShadowCasters, r.Vertices, DrawEstimate(r, cascades)));
            var t = new CensusRow
            {
                Renderers = rows.Sum(r => r.Renderers), MaterialSlots = rows.Sum(r => r.MaterialSlots),
                ShadowCasters = rows.Sum(r => r.ShadowCasters), Vertices = rows.Sum(r => r.Vertices),
            };
            sb.AppendLine(string.Format(C, "  {0,-46} {1,9} {2,9} {3,8} {4,10} {5,10}", "TOTAL", t.Renderers, t.MaterialSlots, t.ShadowCasters, t.Vertices, DrawEstimate(t, cascades)));
            return sb.ToString();
        }
    }
}
