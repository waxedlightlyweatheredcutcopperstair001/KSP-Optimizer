using System;
using System.Collections.Generic;
using System.Linq;
using KSPOptimizer.Core;

// Tests for the pure logic (src/Core): frame statistics, the delta-V gate, heap planning, texture sizes and the report.
// Run: DOTNET_ROLL_FORWARD=Major dotnet run --project tests/KSPOptimizer.Tests.csproj -c Release
static class Program
{
    static int passed, failed;

    static void Check(bool ok, string what)
    {
        if (ok) passed++;
        else { failed++; Console.WriteLine("FAIL: " + what); }
    }

    static bool Near(double a, double b, double tol = 1e-9) => Math.Abs(a - b) <= tol * Math.Max(1, Math.Abs(b));

    static double[] P(double physics = 0, double fixedS = 0, double update = 0, double late = 0, double canv = 0, double render = 0, double gpu = 0)
        => new[] { physics, fixedS, update, late, canv, render, gpu, 0 };

    static void FrameStatsTests()
    {
        var s = new FrameStats(4);
        Check(s.Count == 0 && s.AverageFrameMs == 0 && s.SlowestPercentMs == 0, "empty stats are zero");
        s.Add(20, P(physics: 5, update: 3, render: 4));
        Check(Near(s.AveragePhaseMs(Phase.Other), 8), "other = frame - measured");
        s.Add(10, P(physics: 6, update: 6));          // measured 12 > frame 10
        Check(Near(s.AveragePhaseMs(Phase.Other), 4) && Near(s.AverageFrameMs, 16), "overlap: other never negative, frame grows to the sum");
        s.Add(double.NaN, P(physics: -3));
        Check(s.Count == 3 && Near(s.AveragePhaseMs(Phase.Physics), (5 + 6) / 3.0), "NaN and negatives count as 0");
        s.Add(30, P()); s.Add(40, P());               // ring of 4: the first frame (20) drops out
        Check(s.Count == 4 && Near(s.AverageFrameMs, (12 + 0 + 30 + 40) / 4.0), "ring keeps the last frames");
        Check(Near(s.SlowestPercentMs, 40), "slowest 1% of 4 frames = the slowest frame");
        Check(s.SceneFrames == 5 && Near(s.SceneMs, 20 + 12 + 0 + 30 + 40), "scene totals keep every frame");
        s.Add(60, P());
        Check(s.SceneSlowFrames == 1, "frames over 50 ms count as slow");
        s.ResetScene();
        Check(s.SceneFrames == 0 && s.Count == 4, "a new scene resets the totals, not the rolling window");
        var big = new FrameStats(1000);
        for (int i = 1; i <= 1000; i++) big.Add(i, P());
        Check(Near(big.SlowestPercentMs, (991 + 1000) / 2.0), "slowest 1% averages the worst 10 of 1000");
        Check(Near(FrameStats.Fps(20), 50) && FrameStats.Fps(0) == 0, "fps");
    }

    static void RateGateTests()
    {
        double last = -100;
        Check(RateGate.Allow(10, ref last, 1, false, true) && last == 10, "first run allowed");
        Check(!RateGate.Allow(10.5, ref last, 1, false, true) && last == 10, "a rerun inside the interval is held back");
        Check(RateGate.Allow(10.5, ref last, 1, false, false) && last == 10, "nothing due: let stock through, slot kept");
        Check(RateGate.Allow(10.6, ref last, 1, true, true) && last == 10.6, "structural changes always run");
        Check(RateGate.Allow(11.6, ref last, 1, false, true), "after the interval it runs again");
        Check(RateGate.Allow(2, ref last, 1, false, true) && last == 2, "clock went back (new scene): run");
        Check(RateGate.Allow(2.1, ref last, 0, false, true), "interval 0 = stock behaviour");
    }

    static void HeapTests()
    {
        const long MB = 1024 * 1024;
        Check(HeapPlan.MegabytesToAllocate(3000 * MB, 1000 * MB, 1024) == 0, "enough free room already");
        Check(HeapPlan.MegabytesToAllocate(1500 * MB, 1000 * MB, 1024) == 524, "allocate what's missing");
        Check(HeapPlan.MegabytesToAllocate(1500 * MB, 1000 * MB + 1, 1024) == 525, "rounds up");
        Check(HeapPlan.MegabytesToAllocate(0, 0, 1024) == 0, "no heap figure (release player without it): nothing");
        Check(HeapPlan.MegabytesToAllocate(1, 0, 100000) == HeapPlan.MaxMegabytes, "capped");
        Check(HeapPlan.MegabytesToAllocate(100 * MB, 50 * MB, 0) == 0, "headroom 0 = off");
    }

    static void TextureMathTests()
    {
        Check(TextureMath.Bytes("RGBA32", 1024, 1024, 1) == 4L * 1024 * 1024, "RGBA32 1k, no mips = 4 MiB");
        Check(TextureMath.Bytes("RGB24", 256, 256, 1) == 4L * 256 * 256, "RGB24 is 32-bit on the GPU");
        Check(TextureMath.Bytes("DXT1", 1024, 1024, 1) == 512L * 1024, "DXT1 = 4 bpp");
        Check(TextureMath.Bytes("DXT5", 1024, 1024, 1) == 1024L * 1024, "DXT5 = 8 bpp");
        long chain = TextureMath.Bytes("RGBA32", 1024, 1024, TextureMath.FullMipCount(1024, 1024));
        Check(TextureMath.FullMipCount(1024, 1024) == 11 && Near(chain / (4.0 * 1024 * 1024), 4.0 / 3, 1e-3), "a full mip chain adds a third");
        Check(TextureMath.Bytes("DXT1", 2, 2, 1) == 8, "block formats: at least one 4x4 block");
        Check(TextureMath.Bytes("DXT5", 1, 1, 5) == 16, "a 1x1 chain stops at 1x1");
        Check(TextureMath.FullMipCount(1024, 256) == 11 && TextureMath.FullMipCount(1, 1) == 1, "mip count from the larger side");
        Check(TextureMath.Bytes("RGBAFloat", 2, 2, 1) == 64 && TextureMath.Bytes("Weird", 2, 2, 1) == 16, "float and unknown formats");
        Check(TextureMath.IsCompressed("BC7") && TextureMath.IsCompressed("DXT5Crunched") && !TextureMath.IsCompressed("ARGB32") && !TextureMath.IsCompressed(null), "compressed formats");
        Check(TextureMath.PowerOfTwo(512) && !TextureMath.PowerOfTwo(600) && !TextureMath.PowerOfTwo(0), "power of two");
        Check(TextureMath.Bytes("RGBA32", 0, 10, 1) == 0, "empty texture");
    }

    static TexEntry T(string name, string format, int w, int h, int mips, bool readable = false, string ext = "png")
        => new TexEntry { Name = name, Format = format, Width = w, Height = h, Mips = mips, Readable = readable, Ext = ext };

    static void TextureReportTests()
    {
        var big = T("KSS2/EVE/clouds", "RGBA32", 4096, 2048, 1);
        Check(big.Mod == "KSS2", "mod = first folder");
        Check(big.Flags == (TexFlag.Uncompressed | TexFlag.NoMips), "large RGBA32 without mips is flagged");
        Check(T("Squad/icon", "RGBA32", 64, 64, 1).Flags == TexFlag.None, "small UI textures aren't flagged");
        Check(T("A/b", "DXT5", 1000, 1000, 10).Flags == TexFlag.NonPowerOfTwo, "non-power-of-two noted");
        var r = T("A/r", "DXT1", 512, 512, 10, readable: true);
        Check(r.CpuBytes == r.GpuBytes && (r.Flags & TexFlag.Readable) != 0, "readable keeps a CPU copy of the same size");
        long dxt = TextureMath.Bytes("DXT5", 4096, 2048, TextureMath.FullMipCount(4096, 2048));
        Check(big.SavingIfCompressed == big.GpuBytes - dxt && big.SavingIfCompressed > 0, "saving = current minus DXT5 with mips");
        Check(T("A/c", "DXT5", 2048, 2048, 12).SavingIfCompressed == 0, "already compressed: no saving");
        Check(T("noslash", "DXT1", 4, 4, 1).Mod == "noslash", "a name without folders is its own mod");

        var list = new List<TexEntry> { big, T("Squad/a", "DXT1", 1024, 1024, 11, ext: "dds"), T("kss2/x", "DXT1", 64, 64, 1), r };
        var mods = TextureReport.ByMod(list);
        Check(mods.Count == 3 && mods[0].Mod == "KSS2" && mods[0].Count == 2, "grouped by mod (case-insensitive), biggest first");
        Check(mods[0].Uncompressed == 1 && mods[0].NoMips == 1 && mods.First(m => m.Mod == "A").Readable == 1, "per-mod counts");
        Check(mods.Sum(m => m.GpuBytes) == list.Sum(e => e.GpuBytes), "totals add up");
        string text = TextureReport.Build(list, "header", 1);
        Check(text.StartsWith("header") && text.Contains("KSS2/EVE/clouds") && text.Contains("uncompressed, no mipmaps"), "report lists the flagged texture");
        Check(!text.Contains("Squad/a  ["), "unflagged textures aren't in the list");
        Check(TextureReport.Size(1536L * 1024 * 1024) == "1.50 GiB" && TextureReport.Size(3 * 1024 * 1024) == "3.0 MiB" && TextureReport.Size(2048) == "2 KiB", "sizes");
        Check(TextureReport.Build(new List<TexEntry>(), "h").Contains("Textures loaded by GameDatabase: 0"), "empty report");
    }

    static SampleRow R(string mod, string type, string method, long calls, double incl, double excl)
        => new SampleRow { Mod = mod, Type = type, Method = method, Calls = calls, InclusiveMs = incl, ExclusiveMs = excl };

    static void DeepReportTests()
    {
        var rows = new List<SampleRow>
        {
            R("Waterfall", "Waterfall.ModuleWaterfallFX", "LateUpdate", 200, 120, 100),
            R("Waterfall", "Waterfall.ModuleWaterfallFX", "Update", 100, 40, 40),
            R("KSP (stock)", "Part", "FixedUpdate", 2200, 500, 200),
            R("BDArmory", "BDArmory.MissileFire", "OnFixedUpdate", 100, 60, 60),
            R("BDArmory", "BDArmory.UI", "OnGUI", 300, 30, 30),
            R("Tiny", "T", "Update", 1, 0.001, 0.001),
        };
        var mods = DeepReport.ByMod(rows, 100);
        Check(mods[0].Mod == "KSP (stock)" && Near(mods[0].Total, 2), "per mod: exclusive ms per frame, biggest first");
        var wf = mods.First(m => m.Mod == "Waterfall");
        Check(Near(wf.Late, 1) && Near(wf.Update, 0.4) && Near(wf.Total, 1.4), "split by kind of call");
        var bd = mods.First(m => m.Mod == "BDArmory");
        Check(Near(bd.Fixed, 0.6) && Near(bd.Gui, 0.3), "OnFixedUpdate counts as physics, OnGUI separately");
        Check(Near(DeepReport.Coverage(rows, Phase.FixedScripts, 100, 4), (200 + 60) / 100.0 / 4), "coverage = timed exclusive / measured phase");
        Check(double.IsNaN(DeepReport.Coverage(rows, Phase.LateScripts, 100, 0)), "no phase time: coverage unknown");
        Check(DeepPhases.Of("OnGUI") == null && DeepPhases.Of("OnUpdate") == Phase.UpdateScripts, "phase of each message");
        var cams = new List<CameraRow> { new CameraRow { Name = "Camera 00", Renders = 100, Ms = 900 }, new CameraRow { Name = "kerbalCam", Renders = 40, Ms = 20 } };
        var phases = new double[] { 2, 4, 5, 3, 0.5, 30, 0, 2 };
        string text = DeepReport.Build("hdr", 100, 8.5, 75, phases, rows, cams, 1234, 2, 3);
        Check(text.StartsWith("hdr") && text.Contains("100 frames in 8.5 s: 13.3 fps"), "header and fps");
        Check(text.Contains("Methods timed: 1234") && text.Contains("2 couldn't be patched"), "patch counts");
        Check(text.Contains("physics scripts 65%"), "coverage line");
        int iCam = text.IndexOf("Camera 00", StringComparison.Ordinal), iKerbal = text.IndexOf("kerbalCam", StringComparison.Ordinal);
        Check(iCam > 0 && iKerbal > iCam && text.Contains("9.00"), "cameras in ms per frame, biggest first");
        Check(!text.Contains("Tiny  "), "mods under 0.005 ms per frame are left out of the mod table");
        int top = text.IndexOf("Top methods", StringComparison.Ordinal);
        Check(top > 0 && text.IndexOf("Part.FixedUpdate", top, StringComparison.Ordinal) < text.IndexOf("ModuleWaterfallFX.LateUpdate", top, StringComparison.Ordinal), "methods by exclusive time");
        Check(DeepReport.Build("h", 0, 0, 0, null, new List<SampleRow>(), new List<CameraRow>(), 0, 0).Contains("0 frames"), "empty session");
    }

    static void Phase2Tests()
    {
        // Throttle: 1 in N, staggered, game-time cap, never on bad input.
        int runs = 0;
        for (long c = 0; c < 100; c++) if (ThrottleRule.Run(c, 10, 0.1)) runs++;
        Check(runs == 10, "1 in 10 steps run");
        Check(ThrottleRule.Run(7, 10, 10) && ThrottleRule.Run(7, 10, 1e9) && !ThrottleRule.Run(7, 10, 9.9), "10 s of game time since the last run: always run (high warp is stock)");
        Check(ThrottleRule.Run(3, 1, 0) && ThrottleRule.Run(3, 0, 0), "every <= 1: always run");
        Check(ThrottleRule.Run(3, 10, double.PositiveInfinity) && ThrottleRule.Run(3, 10, double.NaN) && ThrottleRule.Run(3, 10, -5), "first run, NaN, clock went back: run");
        Check(!ThrottleRule.Run(3, 10, 0.5), "otherwise skipped");
        var starts = new HashSet<long>();
        for (uint id = 1000; id < 1010; id++) starts.Add(ThrottleRule.Stagger(id, 10));
        Check(starts.Count == 10 && ThrottleRule.Stagger(5, 1) == 0, "consecutive ids start on different steps");
        Check(ThrottleRule.ThrottledType("SpaceObject") && ThrottleRule.ThrottledType("Debris") && ThrottleRule.ThrottledType("Unknown"), "throttled types");
        Check(!ThrottleRule.ThrottledType("Ship") && !ThrottleRule.ThrottledType("Station") && !ThrottleRule.ThrottledType("EVA") && !ThrottleRule.ThrottledType("Flag"), "craft, kerbals, flags never");
        Check(ThrottleRule.SafeDistance(2500) == 500e3 && ThrottleRule.SafeDistance(250e3) == 1e6 && ThrottleRule.SafeDistance(double.NaN) == 500e3, "safe distance: 4x load range, at least 500 km");

        // Load report.
        var rows = new List<LoadRow>
        {
            new LoadRow { Kind = "Part", Mod = "Squad", Name = "Squad/Parts/a", Calls = 1, InclusiveMs = 300, ExclusiveMs = 100 },
            new LoadRow { Kind = "Module load", Mod = "Losket", Name = "ModuleLosketBurn", Calls = 2000, InclusiveMs = 9000, ExclusiveMs = 9000 },
            new LoadRow { Kind = "Module add", Mod = "Losket", Name = "ModuleLosketBurn", Calls = 2000, InclusiveMs = 1000, ExclusiveMs = 1000 },
            new LoadRow { Kind = "Add-on", Mod = "Kopernicus", Name = "Kopernicus.Injector [Instantly]", Calls = 1, InclusiveMs = 4000, ExclusiveMs = 4000 },
            new LoadRow { Kind = "Part icon", Mod = "KSP (stock)", Name = "part icons", Calls = 2500, InclusiveMs = 8000, ExclusiveMs = 8000 },
            new LoadRow { Kind = "Part", Mod = "Tiny", Name = "Tiny/x", Calls = 1, InclusiveMs = 10, ExclusiveMs = 10 },
        };
        string lr = LoadReport.Build("hdr", rows);
        int byMod = lr.IndexOf("By mod", StringComparison.Ordinal);
        Check(lr.StartsWith("hdr") && byMod > 0, "load report header");
        Check(lr.IndexOf("Losket", byMod, StringComparison.Ordinal) < lr.IndexOf("Kopernicus", byMod, StringComparison.Ordinal), "mods ordered by total (Losket 10 s before Kopernicus 4 s)");
        Check(lr.Contains("    10.0      0.0      0.0     10.0"), "module time counted in the Modules column");
        Check(!lr.Substring(byMod, lr.IndexOf("Slowest part-module", StringComparison.Ordinal) - byMod).Contains("Tiny"), "mods under 50 ms left out of the mod table");
        Check(lr.Contains("ModuleLosketBurn (module load)") && lr.Contains("4.50"), "module types with ms per call");

        // Render report.
        var cr = new CensusRow { Group = "Parts: Squad", Renderers = 100, MaterialSlots = 150, ShadowCasters = 80, Vertices = 1000 };
        Check(RenderReport.DrawEstimate(cr, 4) == 150 + 320 && RenderReport.DrawEstimate(cr, 0) == 150, "draw estimate: materials + shadow casters x cascades");
        string rr = RenderReport.Groups(new List<CensusRow> { cr, new CensusRow { Group = "Object: Kerbin", Renderers = 10, MaterialSlots = 10 } }, 4);
        Check(rr.IndexOf("Parts: Squad", StringComparison.Ordinal) < rr.IndexOf("Object: Kerbin", StringComparison.Ordinal) && rr.Contains("TOTAL") && rr.Contains("480"), "groups by draws, with a total");
    }

    static void ShadowTests()
    {
        Check(ShadowRule.CapDistance(50000, 10000) == 10000 && ShadowRule.CapDistance(5000, 10000) == 5000, "distance capped, never raised");
        Check(ShadowRule.CapDistance(50000, 0) == 50000, "cap 0 = no cap");
        Check(ShadowRule.CapCascades(4, 2) == 2 && ShadowRule.CapCascades(4, 1) == 1 && ShadowRule.CapCascades(2, 4) == 2, "cascades capped, never raised");
        Check(ShadowRule.CapCascades(4, 3) == 2 && ShadowRule.CapCascades(4, 0) == 4, "only Unity's 1, 2, 4; cap 0 = none");
        Check(ShadowRule.Brightness(1.2f, 1f, 0.9f, 0.8f) > ShadowRule.Brightness(1f, 1f, 1f, 1f), "brightness = intensity x strongest colour channel");
        Check(ShadowRule.Brightness(0f, 1, 1, 1) == 0 && ShadowRule.Brightness(-1f, 1, 1, 1) == 0, "dark lights are 0");

        // The user's scene (0.6.1 census): scaled-space sun (layers 9,10), local SunLight (layers 0, 15...), IVA sun (layer 16):
        // all three keep shadows; a second star on the local layers and a lamp-like duplicate lose theirs.
        int scaled = (1 << 9) | (1 << 10), local = 1 | (1 << 15), iva = 1 << 16;
        var keep = ShadowRule.KeepByCoverage(new[] { 1f, 1f, 0.9f, 0.4f, 0.8f }, new[] { scaled, local, iva, local, scaled });
        Check(keep.Count == 3 && keep.Contains(0) && keep.Contains(1) && keep.Contains(2), "one sun kept per set of layers (scaled, local, IVA)");
        Check(!keep.Contains(3) && !keep.Contains(4), "dimmer stars on already-lit layers lose shadows");
        var brightFirst = ShadowRule.KeepByCoverage(new[] { 0.3f, 1.2f }, new[] { local, local });
        Check(brightFirst.Count == 1 && brightFirst[0] == 1, "the brighter of two stars on the same layers is kept");
        Check(ShadowRule.KeepByCoverage(new[] { 0f, 0f }, new[] { local, scaled }).Count == 0, "dark lights are never kept");
        var partial = ShadowRule.KeepByCoverage(new[] { 1f, 0.5f }, new[] { local, local | scaled });
        Check(partial.Count == 2, "a light that adds layers nobody else lights is kept");
    }

    static void CullTests()
    {
        Check(PartCullRule.Inside(0, 0, 0, -1, -1, -1, 1, 1, 1) && PartCullRule.Inside(1, 1, 1, -1, -1, -1, 1, 1, 1), "inside, edges included");
        Check(!PartCullRule.Inside(1.01, 0, 0, -1, -1, -1, 1, 1, 1), "a corner sticking out by 1 cm is outside");
        double a = -1, b = -2, c = -3, d = 1, e = 2, f = 3;
        PartCullRule.Grow(ref a, ref b, ref c, ref d, ref e, ref f, 0.5);
        Check(a == -1.5 && b == -2.5 && c == -3.5 && d == 1.5 && e == 2.5 && f == 3.5, "box grown on every side");
        Check(PartCullRule.Tolerance(1) == 0.05 && PartCullRule.Tolerance(10) == 0.2, "tolerance: 2% of the bay, at least 5 cm");
        Check(PartCullRule.CameraMargin(4) == 1 && PartCullRule.CameraMargin(30) == 3, "camera margin: 1 m or 10% of the bay");
        Check(PartCullRule.IsSmall(0.5, 0.75) && !PartCullRule.IsSmall(0.75, 0.75) && !PartCullRule.IsSmall(2, 0.75), "small = under the threshold");
        Check(!PartCullRule.IsSmall(0.5, 0) && !PartCullRule.IsSmall(0, 0.75), "threshold 0 = off; no mesh = not small");
    }

    static V3 V(double x, double y, double z) => new V3(x, y, z);

    // A square (two triangles) in the plane z = h, facing +z (or -z when flipped), from (x0,y0) to (x1,y1).
    static double[] Square(double x0, double y0, double x1, double y1, double h, bool flip = false)
    {
        var t = new List<double>();
        void Tri(V3 a, V3 b, V3 c) { foreach (var p in flip ? new[] { a, c, b } : new[] { a, b, c }) { t.Add(p.X); t.Add(p.Y); t.Add(p.Z); } }
        Tri(V(x0, y0, h), V(x1, y0, h), V(x1, y1, h));
        Tri(V(x0, y0, h), V(x1, y1, h), V(x0, y1, h));
        return t.ToArray();
    }

    // A grid of small squares (many triangles, to exercise the grid search).
    static double[] Tiles(int n, double size, double h)
    {
        var t = new List<double>();
        for (int i = 0; i < n; i++) for (int j = 0; j < n; j++) t.AddRange(Square(i * size, j * size, (i + 1) * size, (j + 1) * size, h));
        return t.ToArray();
    }

    static void ZFightTests()
    {
        Check(ZFight.Fight(V(0, 0, 0), V(1, 0, 0), V(0, 1, 0), V(0.2, 0.2, 0.0005), V(1.2, 0.2, 0.0005), V(0.2, 1.2, 0.0005)), "coplanar, same facing, overlapping: fight");
        Check(!ZFight.Fight(V(0, 0, 0), V(1, 0, 0), V(0, 1, 0), V(0.2, 0.2, 0.002), V(1.2, 0.2, 0.002), V(0.2, 1.2, 0.002)), "2 mm apart: no fight");
        Check(!ZFight.Fight(V(0, 0, 0), V(1, 0, 0), V(0, 1, 0), V(0.2, 0.2, 0), V(0.2, 1.2, 0), V(1.2, 0.2, 0)), "facing opposite ways: no fight");
        Check(!ZFight.Fight(V(0, 0, 0), V(1, 0, 0), V(0, 1, 0), V(1, 0, 0), V(2, 0, 0), V(1, 1, 0)), "touching at a corner: no fight");
        Check(!ZFight.Fight(V(0, 0, 0), V(1, 0, 0), V(0, 1, 0), V(1, 0, 0), V(0, 1, 0), V(1, 1, 0)), "sharing an edge: no fight");
        Check(!ZFight.Fight(V(0, 0, 0), V(1, 0, 0), V(0, 1, 0), V(0, 0, 0), V(1, 0, 0.09), V(0, 1, 0)), "tilted 5 degrees: no fight");
        Check(!ZFight.Fight(V(0, 0, 0), V(1, 0, 0), V(0, 1, 0), V(3, 3, 0), V(4, 3, 0), V(3, 4, 0)), "same plane, apart: no fight");
        Check(!ZFight.Fight(V(0, 0, 0), V(0, 0, 0), V(0, 1, 0), V(0, 0, 0), V(1, 0, 0), V(0, 1, 0)), "degenerate triangle: no fight");

        var box = new[] { -1.0, -1, -1, 5, 5, 1 };
        Check(ZFight.AnyFight(Square(0, 0, 1, 1, 0), Square(0.5, 0.5, 1.5, 1.5, 0.0004), box), "overlapping squares fight (brute force)");
        Check(!ZFight.AnyFight(Square(0, 0, 1, 1, 0), Square(1, 0, 2, 1, 0), box), "squares side by side don't");
        Check(!ZFight.AnyFight(Square(0, 0, 1, 1, 0), Square(0.5, 0.5, 1.5, 1.5, 0, flip: true), box), "back to back don't");
        var a = Tiles(40, 0.05, 0); var b = Tiles(40, 0.05, 0.0003);
        Check(a.Length / 9 * (b.Length / 9) > 20000 && ZFight.AnyFight(a, b, new[] { 0.0, 0, -0.01, 2, 2, 0.01 }), "many triangles: found through the grid");
        Check(!ZFight.AnyFight(a, Tiles(40, 0.05, 0.01), new[] { 0.0, 0, -0.02, 2, 2, 0.02 }), "many triangles 1 cm apart: none");
        Check(!ZFight.AnyFight(Square(0, 0, 1, 1, 0), Square(0, 0, 1, 1, 0), new[] { 3.0, 3, 3, 4, 4, 4 }), "outside the overlap box: not looked at");

        Check(ZOrder.Key(1, 5) < ZOrder.Key(2, 0) && ZOrder.Key(2, 3) < ZOrder.Key(2, 4), "closer to the root first, then placed earlier");
        // Root(0) - A(1) fight; A(1) - B(2) fight; root - B fight: B behind both, A behind root.
        var lv = ZOrder.Levels(new[] { ZOrder.Key(0, 0), ZOrder.Key(1, 1), ZOrder.Key(2, 2), ZOrder.Key(1, 3) },
                               new List<int[]> { new[] { 0, 1 }, new[] { 1, 2 }, new[] { 0, 2 } });
        Check(lv[0] == 0 && lv[1] == 1 && lv[2] == 2 && lv[3] == 0, "levels: loser behind every winner; non-fighting part untouched");
        Check(ZOrder.Levels(new[] { 5L, 3L }, new List<int[]> { new[] { 0, 1 } })[1] == 0, "an edge against the key order is ignored");
        Check(ZOrder.Nudge(0, 10, 0.2) == 0 && Near(ZOrder.Nudge(1, 10, 0.2), 0.0002), "level 0 not moved; near: 0.2 mm floor");
        Check(Near(ZOrder.Nudge(2, 1000, 0.2), 2 * 4 * 1e6 / (0.2 * 16777216.0)), "far: 4 depth steps per level");
    }

    static int Main()
    {
        FrameStatsTests();
        RateGateTests();
        HeapTests();
        TextureMathTests();
        TextureReportTests();
        DeepReportTests();
        Phase2Tests();
        ShadowTests();
        CullTests();
        ZFightTests();
        Console.WriteLine($"{passed} passed, {failed} failed");
        return failed == 0 ? 0 : 1;
    }
}
