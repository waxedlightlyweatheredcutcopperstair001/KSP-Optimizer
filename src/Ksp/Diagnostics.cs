using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using KSPOptimizer.Core;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.Scripting;

namespace KSPOptimizer
{
    /// <summary>
    /// Lists every texture KSP's GameDatabase holds with its estimated memory, and flags the large ones stored
    /// uncompressed or without mipmaps. Writes PluginData/TextureReport.txt; reads only, changes nothing.
    /// </summary>
    internal static class TextureAuditor
    {
        public static List<ModTotals> Mods = new List<ModTotals>();
        public static int Count;
        public static long Gpu, Cpu, Saving;
        public static bool Done;
        public static string ReportPath => Path.Combine(Settings.Folder, "TextureReport.txt");

        public static void Run()
        {
            try
            {
                var sw = Stopwatch.StartNew();
                var list = new List<TexEntry>();
                foreach (var ti in GameDatabase.Instance.databaseTexture)
                {
                    var t = ti?.texture;
                    if (t == null) continue;
                    list.Add(new TexEntry
                    {
                        Name = ti.name ?? t.name ?? "",
                        Ext = (ti.file?.fileExtension ?? "").TrimStart('.').ToLowerInvariant(),
                        Format = t.format.ToString(),
                        Width = t.width, Height = t.height, Mips = t.mipmapCount,
                        Readable = t.isReadable,
                    });
                }
                Mods = TextureReport.ByMod(list);
                Count = list.Count;
                Gpu = Mods.Sum(m => m.GpuBytes); Cpu = Mods.Sum(m => m.CpuBytes); Saving = Mods.Sum(m => m.Saving);
                Directory.CreateDirectory(Settings.Folder);
                File.WriteAllText(ReportPath, TextureReport.Build(list, $"KSP Optimizer {Optimizer.Version} texture report, {DateTime.Now:yyyy-MM-dd HH:mm}"));
                Done = true;
                Log.Info($"Texture audit: {Count} textures, ~{TextureReport.Size(Gpu)} video memory, {TextureReport.Size(Cpu)} CPU copies, " +
                         $"~{TextureReport.Size(Saving)} saveable by compressing; top: " +
                         string.Join(", ", Mods.Take(5).Select(m => $"{m.Mod} {TextureReport.Size(m.Total)}").ToArray()) +
                         $". Report: {ReportPath} ({sw.ElapsedMilliseconds} ms).");
            }
            catch (Exception e) { Log.Warn("Texture audit failed: " + e.Message); }
        }
    }

    /// <summary>One block in KSP.log at the main menu with the settings that matter for performance.</summary>
    internal static class Diagnostics
    {
        public static bool KspcfPresent, HarmonyPresent;

        /// <summary>QualitySettings.pixelLightCount at start-up and each change since (polled), to see who raises it.</summary>
        public static string PixelLightHistory = "";

        /// <summary>Shadow distance and cascades at start-up and each change (as set by stock/mods; the shadow budget's own caps excluded).</summary>
        static void WatchShadows(string when)
        {
            float d = ShadowBudget.ObservedDistance >= 0 && Settings.Current.ShadowBudget ? ShadowBudget.ObservedDistance : QualitySettings.shadowDistance;
            int n = ShadowBudget.ObservedCascades >= 0 && Settings.Current.ShadowBudget ? ShadowBudget.ObservedCascades : QualitySettings.shadowCascades;
            if (Math.Abs(d - lastShadowDistance) < 0.5f && n == lastShadowCascades) return;
            string entry = $"{when} {d:0} m/{n}";
            ShadowHistory = ShadowHistory.Length == 0 ? entry : ShadowHistory + " -> " + entry;
            if (lastShadowCascades >= 0) Log.Info($"Shadows changed to {d:0} m, {n} cascades ({when}).");
            lastShadowDistance = d; lastShadowCascades = n;
        }
        static int lastPixelLights = -1;

        public static string ShadowHistory = "";
        static float lastShadowDistance = -1;
        static int lastShadowCascades = -1;

        public static void WatchPixelLights(string when)
        {
            WatchShadows(when);
            int v = QualitySettings.pixelLightCount;
            if (v == lastPixelLights) return;
            string entry = $"{when} {v}";
            PixelLightHistory = PixelLightHistory.Length == 0 ? entry : PixelLightHistory + " -> " + entry;
            if (lastPixelLights >= 0) Log.Info($"Pixel light count changed {lastPixelLights} -> {v} ({when}).");
            lastPixelLights = v;
        }

        public static void LogOnce()
        {
            try
            {
                var names = new HashSet<string>(AssemblyLoader.loadedAssemblies.Select(a => a.name));
                KspcfPresent = names.Contains("KSPCommunityFixes");
                HarmonyPresent = names.Contains("0Harmony");
                long mb = 1024 * 1024;
                Log.Info("Diagnostics: " + string.Join("; ", new[]
                {
                    $"Unity {Application.unityVersion}, {SystemInfo.processorType} ({SystemInfo.processorCount} threads), {SystemInfo.systemMemorySize} MB RAM",
                    $"GPU {SystemInfo.graphicsDeviceName} ({SystemInfo.graphicsMemorySize} MB, {SystemInfo.graphicsDeviceType})",
                    $"screen {Screen.width}x{Screen.height}, vsync {QualitySettings.vSyncCount}, frame limit {GameSettings.FRAMERATE_LIMIT}",
                    $"GC incremental {GarbageCollector.isIncremental} (slice {GarbageCollector.incrementalTimeSliceNanoseconds / 1e6:0.#} ms), heap {Profiler.GetMonoHeapSizeLong() / mb} MB, used {Profiler.GetMonoUsedSizeLong() / mb} MB",
                    $"physics dt {Time.fixedDeltaTime * 1000:0.#} ms, max dt per frame {Time.maximumDeltaTime * 1000:0} ms, autoSyncTransforms {Physics.autoSyncTransforms}, reuseCollisionCallbacks {Physics.reuseCollisionCallbacks}",
                    $"pixel lights {QualitySettings.pixelLightCount}, shadows {QualitySettings.shadows} distance {QualitySettings.shadowDistance:0} m cascades {QualitySettings.shadowCascades}, AA {QualitySettings.antiAliasing}",
                    $"highlight FX {GameSettings.HIGHLIGHT_FX}, delta-V on {GameSettings.DELTAV_CALCULATIONS_ENABLED} (stage {GameSettings.DELTAV_ACTIVE_STAGE_UPDATE_SECS} s)",
                    $"KSPCommunityFixes {(KspcfPresent ? "yes" : "no")}, Harmony {(HarmonyPresent ? "yes" : "no")}",
                }));
            }
            catch (Exception e) { Log.Warn("Diagnostics failed: " + e.Message); }
        }
    }
}
