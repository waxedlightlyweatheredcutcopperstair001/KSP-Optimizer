using System;
using System.Collections.Generic;
using System.Reflection;
using KSPOptimizer.Core;
using UnityEngine;

namespace KSPOptimizer
{
    /// <summary>
    /// Distant objects: KSP updates every vessel every physics step and every frame, loaded or not. For unloaded
    /// space objects, debris and unknown vessels far from the active vessel, Harmony prefixes let
    /// VesselPrecalculate.FixedUpdate (position/velocity from the orbit, physics stats, acceleration, kill check) and
    /// Vessel.Update (load check, mission time, module activation, auto-clean) run only every Nth call, staggered per
    /// vessel, and always after 10 s of game time. The orbit itself (and SOI changes) is still updated every step: on a
    /// skipped step MainPhysics doesn't queue it, so OrbitDriver.FixedUpdate updates it on its own. Never throttled:
    /// loaded vessels, the active vessel, the target, the map/tracking-station focus, anything within 4x its load range
    /// (min 500 km) of the active vessel.
    /// </summary>
    internal static class DistantThrottle
    {
        sealed class State
        {
            public long Fixed, Frame;
            public double LastFixedUT = double.NegativeInfinity, LastFrameUT = double.NegativeInfinity;
            public bool Eligible;
            public float NextCheck;
        }

        static readonly Dictionary<Vessel, State> states = new Dictionary<Vessel, State>();
        public static bool Installed { get; private set; }
        public static long Skipped;          // calls skipped since start (the window shows per second)
        public static int Throttled, Tracked; // eligible now / vessels seen, refreshed each second

        public static void Install()
        {
            if (Installed) return;
            var pre = typeof(DistantThrottle).GetMethod(nameof(PrecalcPrefix), BindingFlags.NonPublic | BindingFlags.Static);
            var upd = typeof(DistantThrottle).GetMethod(nameof(VesselUpdatePrefix), BindingFlags.NonPublic | BindingFlags.Static);
            var fixedUpdate = typeof(VesselPrecalculate).GetMethod("FixedUpdate", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null, Type.EmptyTypes, null);
            var vesselUpdate = typeof(Vessel).GetMethod("Update", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null, Type.EmptyTypes, null);
            if (fixedUpdate == null || vesselUpdate == null) { Log.Warn("Distant objects: VesselPrecalculate.FixedUpdate or Vessel.Update not found: off."); return; }
            bool a = HarmonyBridge.Prefix(fixedUpdate, pre), b = HarmonyBridge.Prefix(vesselUpdate, upd);
            Installed = a && b;
            GameEvents.onVesselDestroy.Add(v => { if (v != null) states.Remove(v); });
        }

        public static void Clear() => states.Clear();

        /// <summary>Once a second: counts for the window, and drop vessels that are gone.</summary>
        public static void Refresh()
        {
            int n = 0;
            List<Vessel> gone = null;
            foreach (var kv in states)
            {
                if (kv.Key == null) { (gone ?? (gone = new List<Vessel>())).Add(kv.Key); continue; }
                if (kv.Value.Eligible) n++;
            }
            if (gone != null) foreach (var v in gone) states.Remove(v);
            Throttled = n;
            Tracked = states.Count;
        }

        static bool PrecalcPrefix(Vessel ___vessel) => Allow(___vessel, true);
        static bool VesselUpdatePrefix(Vessel __instance) => Allow(__instance, false);

        static bool Allow(Vessel v, bool fixedStep)
        {
            try
            {
                var s = Settings.Current;
                if (!s.DistantThrottle || v == null || v.loaded || v.state == Vessel.State.DEAD) return true;
                if (!states.TryGetValue(v, out var st))
                {
                    long start = ThrottleRule.Stagger(v.persistentId, s.DistantEvery);
                    states[v] = st = new State { Fixed = start, Frame = start };
                }
                float now = Time.realtimeSinceStartup;
                if (now >= st.NextCheck)
                {
                    st.Eligible = Eligible(v);
                    st.NextCheck = now + 0.5f + (v.persistentId % 16) * 0.01f;
                }
                if (!st.Eligible) return true;
                double ut = Planetarium.GetUniversalTime();
                bool run = fixedStep
                    ? ThrottleRule.Run(st.Fixed++, s.DistantEvery, ut - st.LastFixedUT)
                    : ThrottleRule.Run(st.Frame++, s.DistantEvery, ut - st.LastFrameUT);
                if (run)
                {
                    if (fixedStep) st.LastFixedUT = ut; else st.LastFrameUT = ut;
                    return true;
                }
                Skipped++;
                return false;
            }
            catch (Exception) { return true; }
        }

        static bool Eligible(Vessel v)
        {
            if (!ThrottleRule.ThrottledType(v.vesselType.ToString())) return false;
            var active = FlightGlobals.ActiveVessel;
            if (v == active) return false;
            var target = FlightGlobals.fetch != null ? FlightGlobals.fetch.VesselTarget : null;
            if (target != null && target.GetVessel() == v) return false;
            var cam = PlanetariumCamera.fetch;
            if (cam != null && cam.target != null && cam.target.vessel == v) return false;
            if (active != null)
            {
                double load = v.vesselRanges != null ? v.vesselRanges.GetSituationRanges(v.situation).load : 0;
                double safe = ThrottleRule.SafeDistance(load);
                if ((v.GetWorldPos3D() - active.GetWorldPos3D()).sqrMagnitude < safe * safe) return false;
            }
            return true;
        }
    }
}
