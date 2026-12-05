using System;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace KSPOptimizer
{
    /// <summary>The player's settings: GameData/KSPOptimizer/PluginData/settings.cfg (node KSP_OPTIMIZER).</summary>
    internal sealed class Settings
    {
        public bool FrameTimer = true;          // player-loop timing readout and the per-scene summary in KSP.log
        public bool PortraitThrottle = true;    // crew portraits redraw less often
        public float PortraitHz = 4;            // stock: 7-10 per second
        public bool DeltaVCap = true;           // stock delta-V reruns at most once per interval in flight
        public float DeltaVInterval = 1;        // seconds
        public int HeapHeadroomMb = 1024;       // free room left in the managed heap at the main menu (0 = off)
        public bool ReuseCollisions;            // Physics.reuseCollisionCallbacks (off by default: the user's choice)
        public bool DistantThrottle = true;     // unloaded space objects/debris far away update every Nth step
        public int DistantEvery = 10;           // 10 = 5 updates a second at 50 physics steps a second
        public bool LoadTiming = true;          // time add-ons, parts and modules during loading
        public bool LazyIcons = true;           // build part icons at the main menu instead of during loading
        public bool ShadowBudget;               // cap shadows in flight/space centre (changes the look: off by default)
        public float ShadowDistanceCap = 10000; // m
        public int ShadowCascadesCap = 2;       // 1, 2 or 4
        // Ported from Hyperdrive (see src/Ksp/Ported/Hyperdrive.cs); the thermal cadence changes behaviour: off by default.
        public bool HdDelegateCache = true;
        public bool HdLoadingBoost = true;
        public bool HdCrashFixes = true;
        public bool HdStockFixes = true;
        public bool HdSaveRetry = true;
        public bool HdHighlightIdle = true;
        public bool HdThermalCadence = false;
        public bool ZFightFix = true;           // fighting surfaces: the part closer to the root (then placed earlier) wins
        public bool HideEnclosed = true;        // parts inside closed bays/fairings not drawn while the camera is outside
        public bool SmallPartShadows;           // small parts cast no shadows (changes the look: off by default)
        public float SmallPartSize = 0.75f;     // m, largest side
        public bool SunShadowsOnly = true;      // within the budget: only the main sun per set of layers casts shadows
        public Vector2 WindowPos = new Vector2(-1, -1);

        // A property, not a static field: KSPUtil.ApplicationRootPath reads Application.dataPath, which a development
        // player refuses during a MonoBehaviour's construction (0.2.0/0.2.1 failed to start there).
        public static string Folder => Path.Combine(KSPUtil.ApplicationRootPath, "GameData", "KSPOptimizer", "PluginData");
        static string FilePath => Path.Combine(Folder, "settings.cfg");

        static Settings current;
        public static Settings Current => current ?? (current = Load());

        static Settings Load()
        {
            var s = new Settings();
            try
            {
                if (!File.Exists(FilePath)) { Log.Info("No settings file yet: using defaults."); return s; }
                var n = ConfigNode.Load(FilePath)?.GetNode("KSP_OPTIMIZER");
                if (n == null) return s;
                s.FrameTimer = Bool(n, "frameTimer", s.FrameTimer);
                s.PortraitThrottle = Bool(n, "portraitThrottle", s.PortraitThrottle);
                s.PortraitHz = (float)Num(n, "portraitHz", s.PortraitHz, 1, 10);
                s.DeltaVCap = Bool(n, "deltaVCap", s.DeltaVCap);
                s.DeltaVInterval = (float)Num(n, "deltaVInterval", s.DeltaVInterval, 0.25, 10);
                s.HeapHeadroomMb = (int)Num(n, "heapHeadroomMb", s.HeapHeadroomMb, 0, Core.HeapPlan.MaxMegabytes);
                s.ReuseCollisions = Bool(n, "reuseCollisions", s.ReuseCollisions);
                s.DistantThrottle = Bool(n, "distantThrottle", s.DistantThrottle);
                s.DistantEvery = (int)Num(n, "distantEvery", s.DistantEvery, 2, 50);
                s.LoadTiming = Bool(n, "loadTiming", s.LoadTiming);
                s.LazyIcons = Bool(n, "lazyIcons", s.LazyIcons);
                s.ShadowBudget = Bool(n, "shadowBudget", s.ShadowBudget);
                s.ShadowDistanceCap = (float)Num(n, "shadowDistanceCap", s.ShadowDistanceCap, 500, 100000);
                s.ShadowCascadesCap = (int)Num(n, "shadowCascadesCap", s.ShadowCascadesCap, 1, 4);
                s.SunShadowsOnly = Bool(n, "sunShadowsOnly", s.SunShadowsOnly);
                s.HideEnclosed = Bool(n, "hideEnclosed", s.HideEnclosed);
                s.ZFightFix = Bool(n, "zFightFix", s.ZFightFix);
                s.SmallPartShadows = Bool(n, "smallPartShadows", s.SmallPartShadows);
                s.SmallPartSize = (float)Num(n, "smallPartSize", s.SmallPartSize, 0.1, 5);
                s.HdDelegateCache = Bool(n, "hdDelegateCache", s.HdDelegateCache);
                s.HdLoadingBoost = Bool(n, "hdLoadingBoost", s.HdLoadingBoost);
                s.HdCrashFixes = Bool(n, "hdCrashFixes", s.HdCrashFixes);
                s.HdStockFixes = Bool(n, "hdStockFixes", s.HdStockFixes);
                s.HdSaveRetry = Bool(n, "hdSaveRetry", s.HdSaveRetry);
                s.HdHighlightIdle = Bool(n, "hdHighlightIdle", s.HdHighlightIdle);
                s.HdThermalCadence = Bool(n, "hdThermalCadence", s.HdThermalCadence);
                s.WindowPos = new Vector2((float)Num(n, "windowX", -1, -1, 100000), (float)Num(n, "windowY", -1, -1, 100000));
            }
            catch (Exception e) { Log.Warn("Couldn't read settings (" + e.Message + "): using defaults."); }
            return s;
        }

        public void Save()
        {
            try
            {
                var n = new ConfigNode("KSP_OPTIMIZER");
                n.AddValue("frameTimer", FrameTimer);
                n.AddValue("portraitThrottle", PortraitThrottle);
                n.AddValue("portraitHz", F(PortraitHz));
                n.AddValue("deltaVCap", DeltaVCap);
                n.AddValue("deltaVInterval", F(DeltaVInterval));
                n.AddValue("heapHeadroomMb", HeapHeadroomMb);
                n.AddValue("reuseCollisions", ReuseCollisions);
                n.AddValue("distantThrottle", DistantThrottle);
                n.AddValue("distantEvery", DistantEvery);
                n.AddValue("loadTiming", LoadTiming);
                n.AddValue("lazyIcons", LazyIcons);
                n.AddValue("shadowBudget", ShadowBudget);
                n.AddValue("shadowDistanceCap", F(ShadowDistanceCap));
                n.AddValue("shadowCascadesCap", ShadowCascadesCap);
                n.AddValue("sunShadowsOnly", SunShadowsOnly);
                n.AddValue("hideEnclosed", HideEnclosed);
                n.AddValue("zFightFix", ZFightFix);
                n.AddValue("smallPartShadows", SmallPartShadows);
                n.AddValue("smallPartSize", F(SmallPartSize));
                n.AddValue("hdDelegateCache", HdDelegateCache);
                n.AddValue("hdLoadingBoost", HdLoadingBoost);
                n.AddValue("hdCrashFixes", HdCrashFixes);
                n.AddValue("hdStockFixes", HdStockFixes);
                n.AddValue("hdSaveRetry", HdSaveRetry);
                n.AddValue("hdHighlightIdle", HdHighlightIdle);
                n.AddValue("hdThermalCadence", HdThermalCadence);
                n.AddValue("windowX", F(WindowPos.x));
                n.AddValue("windowY", F(WindowPos.y));
                var root = new ConfigNode();
                root.AddNode(n);
                Directory.CreateDirectory(Folder);
                root.Save(FilePath);
            }
            catch (Exception e) { Log.Warn("Couldn't save settings: " + e.Message); }
        }

        public override string ToString() =>
            $"frame timer {On(FrameTimer)}, portraits {(PortraitThrottle ? F(PortraitHz) + "/s" : "stock")}, " +
            $"delta-V cap {(DeltaVCap ? F(DeltaVInterval) + " s" : "off")}, heap headroom {HeapHeadroomMb} MB, " +
            $"reuse collisions {On(ReuseCollisions)}, distant objects {(DistantThrottle ? "every " + DistantEvery : "off")}, " +
            $"load timing {On(LoadTiming)}, deferred icons {On(LazyIcons)}, " +
            $"z-fighting fix {On(ZFightFix)}, enclosed parts {On(HideEnclosed)}, small part shadows {(SmallPartShadows ? "< " + F(SmallPartSize) + " m" : "on")}, " +
            $"shadow budget {(ShadowBudget ? $"{F(ShadowDistanceCap)} m/{ShadowCascadesCap} cascades{(SunShadowsOnly ? "/main suns only" : "")}" : "off")}";

        static string On(bool b) => b ? "on" : "off";
        static string F(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

        static bool Bool(ConfigNode n, string key, bool def)
            => n.HasValue(key) && bool.TryParse(n.GetValue(key), out bool b) ? b : def;

        static double Num(ConfigNode n, string key, double def, double min, double max)
        {
            if (!n.HasValue(key) || !double.TryParse(n.GetValue(key), NumberStyles.Float, CultureInfo.InvariantCulture, out double v)
                || double.IsNaN(v) || double.IsInfinity(v)) return def;
            return Math.Max(min, Math.Min(max, v));
        }
    }
}
