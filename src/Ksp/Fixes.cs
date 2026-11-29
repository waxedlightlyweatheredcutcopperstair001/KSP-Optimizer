using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using KSP.UI.Screens.Flight;
using KSPOptimizer.Core;
using UnityEngine;
using UnityEngine.Profiling;

namespace KSPOptimizer
{
    /// <summary>
    /// Crew portraits: each one is a camera rendering the kerbal to a 256x256 texture every 0.10-0.15 s
    /// (Kerbal.kerbalAvatarUpdateCycle, which yields Kerbal.updIntervalYield each loop). Swapping that field for a
    /// longer wait slows the redraw; nothing else changes. Hidden portraits are already stopped by KSPCF.
    /// </summary>
    internal static class Portraits
    {
        static readonly FieldInfo YieldField = typeof(Kerbal).GetField("updIntervalYield", BindingFlags.NonPublic | BindingFlags.Instance);
        static readonly Dictionary<Kerbal, float> changed = new Dictionary<Kerbal, float>();
        static WaitForSeconds wait;
        static float waitFor;
        static bool warned;

        public static int Throttled => changed.Count;

        /// <summary>Called about once a second.</summary>
        public static void Tick()
        {
            if (YieldField == null)
            {
                if (!warned) { warned = true; Log.Warn("Kerbal.updIntervalYield not found: portrait throttling is off."); }
                return;
            }
            if (!HighLogic.LoadedSceneIsFlight) { changed.Clear(); return; }
            var gallery = KerbalPortraitGallery.Instance;
            var s = Settings.Current;
            if (!s.PortraitThrottle || gallery == null) { RestoreAll(); return; }

            float interval = 1f / Mathf.Clamp(s.PortraitHz, 1, 10);
            if (wait == null || waitFor != interval) { wait = new WaitForSeconds(interval); waitFor = interval; }

            List<Kerbal> gone = null;
            foreach (var k in changed.Keys) if (k == null) (gone ?? (gone = new List<Kerbal>())).Add(k);
            if (gone != null) foreach (var k in gone) changed.Remove(k);

            foreach (var p in gallery.Portraits)
            {
                var k = p != null ? p.crewMember : null;
                if (k == null) continue;
                if (interval <= k.updateInterval)
                {
                    // Never faster than stock: put stock's wait back if we had slowed it.
                    if (changed.Remove(k)) YieldField.SetValue(k, new WaitForSeconds(k.updateInterval));
                    continue;
                }
                if (changed.TryGetValue(k, out float applied) && applied == interval) continue;
                YieldField.SetValue(k, wait);
                changed[k] = interval;
            }
        }

        public static void RestoreAll()
        {
            if (changed.Count == 0 || YieldField == null) return;
            foreach (var k in changed.Keys)
                if (k != null) YieldField.SetValue(k, new WaitForSeconds(k.updateInterval));
            changed.Clear();
        }
    }

    /// <summary>
    /// Delta-V: stock's VesselDeltaV.CheckDirtyAndRun runs every physics step; in flight it reruns the active stage
    /// every 0.2 s and the whole simulation after every event that marks it dirty (throttle limits, engine modes,
    /// resource flow...). A Harmony prefix holds non-structural reruns to one per interval. Staging, docking and part
    /// changes (stock resets its part caches for those) and the editor are untouched.
    /// </summary>
    internal static class DeltaVCap
    {
        static double last = -1e9;
        public static bool Installed { get; private set; }
        public static int Runs, Held;   // counted since the last reset (the window shows them per second)

        public static void Install()
        {
            if (Installed) return;
            var original = typeof(VesselDeltaV).GetMethod("CheckDirtyAndRun", BindingFlags.NonPublic | BindingFlags.Instance);
            var prefix = typeof(DeltaVCap).GetMethod(nameof(Prefix), BindingFlags.NonPublic | BindingFlags.Static);
            if (original == null) { Log.Warn("VesselDeltaV.CheckDirtyAndRun not found: the delta-V cap is off."); return; }
            Installed = HarmonyBridge.Prefix(original, prefix);
        }

        // Harmony injects the instance and the private fields by name (___field).
        static bool Prefix(VesselDeltaV __instance, bool ___calcsDirty, bool ___resetPartCaches, double ___vesselEventDelayTime,
                           double ___flightLastStageUpdateTime, double ___flightLastFullUpdateTime)
        {
            try
            {
                var s = Settings.Current;
                if (!s.DeltaVCap || !HighLogic.LoadedSceneIsFlight) return true;
                // Stock is waiting out its own delay after docking/undocking, or a run is in progress: leave it alone.
                if (___vesselEventDelayTime > 0 || __instance.SimulationRunning) return true;
                var v = __instance.Vessel;
                if (v == null || v != FlightGlobals.ActiveVessel) return true;   // stock does nothing for other vessels
                double now = Time.time;
                bool due = ___calcsDirty
                    || now - ___flightLastStageUpdateTime > GameSettings.DELTAV_ACTIVE_STAGE_UPDATE_SECS
                    || (GameSettings.DELTAV_USE_TIMED_VESSELCALCS && now - ___flightLastFullUpdateTime > GameSettings.DELTAV_ALL_STAGES_UPDATE_SECS);
                bool structural = ___calcsDirty && ___resetPartCaches;
                if (!due) return true;
                if (RateGate.Allow(now, ref last, s.DeltaVInterval, structural, true)) { Runs++; return true; }
                Held++;
                return false;   // calcsDirty stays set: it runs at the next slot
            }
            catch (Exception) { return true; }
        }
    }

    /// <summary>
    /// Part.OnCollisionStay (and other OnCollision* handlers) make Unity allocate a Collision object per contact per
    /// physics step. Physics.reuseCollisionCallbacks reuses one instead. Off by default: a mod that keeps a Collision
    /// after its callback would then see it change.
    /// </summary>
    internal static class CollisionReuse
    {
        static bool captured, original;

        public static void Apply()
        {
            if (!captured) { original = Physics.reuseCollisionCallbacks; captured = true; }
            bool want = Settings.Current.ReuseCollisions || original;
            if (Physics.reuseCollisionCallbacks != want)
            {
                Physics.reuseCollisionCallbacks = want;
                Log.Info($"Physics.reuseCollisionCallbacks = {want}.");
            }
        }
    }

    /// <summary>
    /// Heap headroom: allocates (and drops) enough memory once that the managed heap has the chosen free room, so
    /// the garbage collector runs less often when it would otherwise collect to make room. The heap doesn't shrink
    /// back on Unity's Mono; whether it helps shows as GC per minute in the window and the scene summaries.
    /// </summary>
    internal static class HeapReserve
    {
        public static string Result = "Not applied yet (done at the main menu).";

        public static void Apply()
        {
            int headroom = Settings.Current.HeapHeadroomMb;
            long heap = Profiler.GetMonoHeapSizeLong(), used = Profiler.GetMonoUsedSizeLong();
            if (headroom <= 0) { Result = "Off."; return; }
            if (heap <= 0) { Result = "The runtime doesn't report its heap size here: nothing done."; Log.Info("Heap headroom: " + Result); return; }
            int mb = HeapPlan.MegabytesToAllocate(heap, used, headroom);
            if (mb == 0) { Result = $"Already {Mb(heap - used)} MB free of {Mb(heap)} MB."; Log.Info("Heap headroom: " + Result); return; }
            var sw = Stopwatch.StartNew();
            try
            {
                var hold = new byte[mb][];
                for (int i = 0; i < mb; i++) hold[i] = new byte[1024 * 1024];
                hold = null;
                GC.Collect();
            }
            catch (OutOfMemoryException) { Result = $"Ran out of memory reserving {mb} MB: lower the headroom."; Log.Warn("Heap headroom: " + Result); return; }
            long after = Profiler.GetMonoHeapSizeLong(), usedAfter = Profiler.GetMonoUsedSizeLong();
            Result = after > heap
                ? $"Heap {Mb(heap)} -> {Mb(after)} MB, {Mb(after - usedAfter)} MB free ({sw.ElapsedMilliseconds} ms)."
                : $"Allocated {mb} MB but the heap stayed at {Mb(after)} MB: no effect here.";
            Log.Info("Heap headroom: " + Result);
        }

        static long Mb(long bytes) => bytes / (1024 * 1024);
    }
}
