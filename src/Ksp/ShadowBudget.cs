using System.Collections.Generic;
using System.Linq;
using KSPOptimizer.Core;
using UnityEngine;

namespace KSPOptimizer
{
    /// <summary>
    /// Shadow budget (opt-in): in flight and at the space centre, caps QualitySettings.shadowDistance and
    /// shadowCascades, and can leave shadows only on the brightest directional light for each set of layers (the local
    /// sun, the scaled-space sun, the IVA sun), turning them off on other stars and on lamps. Stock (per quality level and in Sun.LateUpdate), Scatterer and Kopernicus
    /// set these every scene or frame, so the caps are applied in Camera.onPreCull, just before each camera renders.
    /// Lights get their own shadow mode back when the budget is turned off, the scene changes or they become the
    /// brightest. Changes how shadows look; off by default.
    /// </summary>
    internal static class ShadowBudget
    {
        static bool hooked;
        static readonly Dictionary<Light, LightShadows> disabled = new Dictionary<Light, LightShadows>();
        static readonly List<Light> scratch = new List<Light>();
        public static float ObservedDistance = -1;   // what others had set before the cap (for the window)
        public static int ObservedCascades = -1;
        public static int LightsOff => disabled.Count;
        public static string Brightest = "";

        static bool InScene => HighLogic.LoadedSceneIsFlight || HighLogic.LoadedScene == GameScenes.SPACECENTER;
        static bool On => Settings.Current.ShadowBudget && InScene;

        public static void Install()
        {
            if (hooked) return;
            Camera.onPreCull += PreCull;
            hooked = true;
        }

        static void PreCull(Camera c)
        {
            if (!On) return;
            var s = Settings.Current;
            float d = QualitySettings.shadowDistance;
            float capD = ShadowRule.CapDistance(d, s.ShadowDistanceCap);
            if (capD != d) { ObservedDistance = d; QualitySettings.shadowDistance = capD; }
            int n = QualitySettings.shadowCascades;
            int capN = ShadowRule.CapCascades(n, s.ShadowCascadesCap);
            if (capN != n) { ObservedCascades = n; QualitySettings.shadowCascades = capN; }
            // Re-assert lights others may have turned back on since the last check.
            foreach (var l in disabled.Keys)
                if (l != null && l.shadows != LightShadows.None) l.shadows = LightShadows.None;
        }

        /// <summary>About once a second: choose which lights keep shadows.</summary>
        public static void Tick()
        {
            if (!On || !Settings.Current.SunShadowsOnly) { RestoreLights(); Brightest = ""; return; }
            scratch.Clear();
            foreach (var l in Object.FindObjectsOfType<Light>())
                if (l != null && l.enabled && l.gameObject.activeInHierarchy) scratch.Add(l);
            // Directional lights that cast (or cast before we turned them off), brightest per set of layers kept.
            var suns = new List<Light>();
            var brightness = new List<float>();
            var masks = new List<int>();
            foreach (var l in scratch)
            {
                if (l.type != LightType.Directional) continue;
                if (l.shadows == LightShadows.None && !disabled.ContainsKey(l)) continue;
                suns.Add(l);
                brightness.Add(ShadowRule.Brightness(l.intensity, l.color.r, l.color.g, l.color.b));
                masks.Add(l.cullingMask);
            }
            var keep = new HashSet<Light>(ShadowRule.KeepByCoverage(brightness, masks).Select(i => suns[i]));
            Brightest = string.Join(", ", keep.Select(l => l.name).ToArray());
            foreach (var l in scratch)
            {
                if (keep.Contains(l))
                {
                    if (disabled.TryGetValue(l, out var mode)) { l.shadows = mode; disabled.Remove(l); }
                    continue;
                }
                if (l.shadows == LightShadows.None || disabled.ContainsKey(l)) continue;
                disabled[l] = l.shadows;
                l.shadows = LightShadows.None;
            }
            // Drop destroyed lights.
            List<Light> gone = null;
            foreach (var l in disabled.Keys) if (l == null) (gone ?? (gone = new List<Light>())).Add(l);
            if (gone != null) foreach (var l in gone) disabled.Remove(l);
        }

        public static void RestoreLights()
        {
            foreach (var kv in disabled)
                if (kv.Key != null) kv.Key.shadows = kv.Value;
            disabled.Clear();
        }

        /// <summary>The player turned the budget off: lights back, and distance/cascades back to what others had set.</summary>
        public static void TurnedOff()
        {
            RestoreLights();
            if (ObservedDistance >= 0) QualitySettings.shadowDistance = ObservedDistance;
            if (ObservedCascades >= 0) QualitySettings.shadowCascades = ObservedCascades;
            ObservedDistance = -1;
            ObservedCascades = -1;
        }

        /// <summary>Scene change or the budget turned off: lights back as they were (distance/cascades are reset by their owners).</summary>
        public static void Reset()
        {
            RestoreLights();
            ObservedDistance = -1;
            ObservedCascades = -1;
        }
    }
}
