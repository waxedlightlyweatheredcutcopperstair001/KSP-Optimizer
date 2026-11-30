using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using KSPOptimizer.Core;
using UnityEngine;
using UnityEngine.Rendering;

namespace KSPOptimizer
{
    /// <summary>
    /// Render census (debug button): what the scene asks the GPU to draw. Every enabled renderer that some camera can
    /// see (Renderer.isVisible, which includes shadow passes), grouped by the mod of its part or by its root object,
    /// with material slots (about one draw call each) and shadow casters (drawn again per shadow cascade); the cameras
    /// with their command buffers; the lights; the quality settings; and which loaded assemblies contain code that
    /// changes those quality settings (scanned from their IL). Writes PluginData/Profiles/RenderCensus-*.txt.
    /// Instanced drawing (Parallax scatter, many particle systems) has no Renderer and isn't counted.
    /// </summary>
    internal static class RenderCensus
    {
        static readonly CultureInfo C = CultureInfo.InvariantCulture;
        public static string Status = "";

        static readonly string[] WatchedSetters =
        {
            "set_pixelLightCount", "set_shadowCascades", "set_shadowDistance", "set_shadows", "set_shadowResolution",
            "set_antiAliasing", "set_vSyncCount", "set_lodBias", "set_maximumLODLevel", "set_masterTextureLimit",
        };

        public static void Run()
        {
            try
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var sb = new StringBuilder();
                string scene = HighLogic.LoadedScene.ToString();
                sb.AppendLine($"KSP Optimizer {Optimizer.Version} render census, {scene}, {DateTime.Now:yyyy-MM-dd HH:mm:ss}" +
                              (HighLogic.LoadedSceneIsFlight && FlightGlobals.ActiveVessel != null ? $", active vessel {FlightGlobals.ActiveVessel.parts.Count} parts" : ""));
                sb.AppendLine($"Quality: pixel lights {QualitySettings.pixelLightCount}, shadows {QualitySettings.shadows} {QualitySettings.shadowResolution} " +
                              $"distance {QualitySettings.shadowDistance:0} m cascades {QualitySettings.shadowCascades}, AA {QualitySettings.antiAliasing}, " +
                              $"LOD bias {QualitySettings.lodBias}, texture limit {QualitySettings.masterTextureLimit}, vsync {QualitySettings.vSyncCount}.");
                sb.AppendLine($"Pixel light count history: {Diagnostics.PixelLightHistory}");
                sb.AppendLine($"Shadow distance/cascades history: {Diagnostics.ShadowHistory}");
                sb.AppendLine(Settings.Current.ShadowBudget
                    ? $"Shadow budget ON: distance cap {Settings.Current.ShadowDistanceCap:0} m, cascades cap {Settings.Current.ShadowCascadesCap}, " +
                      $"before the cap: distance {ShadowBudget.ObservedDistance:0} m, cascades {ShadowBudget.ObservedCascades}; " +
                      $"{ShadowBudget.LightsOff} lights' shadows off, suns kept: {ShadowBudget.Brightest}."
                    : "Shadow budget off.");
                sb.AppendLine();

                int cascades = QualitySettings.shadows == ShadowQuality.Disable ? 0 : Math.Max(1, QualitySettings.shadowCascades);
                var groups = new Dictionary<string, CensusRow>();
                int total = 0, hidden = 0;
                foreach (var r in UnityEngine.Object.FindObjectsOfType<Renderer>())
                {
                    total++;
                    if (r == null || !r.enabled || !r.gameObject.activeInHierarchy || !r.isVisible) { hidden++; continue; }
                    string g = GroupOf(r);
                    if (!groups.TryGetValue(g, out var row)) groups[g] = row = new CensusRow { Group = g };
                    row.Renderers++;
                    row.MaterialSlots += r.sharedMaterials.Length;
                    if (r.shadowCastingMode != ShadowCastingMode.Off) row.ShadowCasters++;
                    row.Vertices += Vertices(r);
                }
                sb.AppendLine($"Visible renderers by group ({total} renderers in the scene, {hidden} not visible or disabled). " +
                              $"Draws est. = material slots + shadow casters x {cascades} cascades:");
                sb.Append(RenderReport.Groups(groups.Values.ToList(), cascades));
                sb.AppendLine();

                sb.AppendLine("Cameras (enabled; command buffers by event):");
                foreach (var cam in Camera.allCameras.OrderBy(c => c.depth))
                {
                    var bufs = new List<string>();
                    foreach (CameraEvent ev in Enum.GetValues(typeof(CameraEvent)))
                    {
                        var cb = cam.GetCommandBuffers(ev);
                        if (cb.Length > 0) bufs.Add($"{ev} {cb.Length} ({string.Join(", ", cb.Select(b => b.name).ToArray())})");
                    }
                    sb.AppendLine(string.Format(C, "  '{0}' depth {1} {2} near {3:0.##} far {4:0} HDR {5} target {6} mask 0x{7:X8}",
                        cam.name, cam.depth, cam.actualRenderingPath, cam.nearClipPlane, cam.farClipPlane, cam.allowHDR,
                        cam.targetTexture != null ? cam.targetTexture.width + "x" + cam.targetTexture.height : "screen", cam.cullingMask));
                    if (bufs.Count > 0) sb.AppendLine("      " + string.Join("; ", bufs.ToArray()));
                }
                sb.AppendLine();

                var lights = UnityEngine.Object.FindObjectsOfType<Light>().Where(l => l != null && l.enabled && l.gameObject.activeInHierarchy).ToList();
                var casting = lights.Where(l => l.shadows != LightShadows.None && l.intensity > 0 && l.shadowStrength > 0).ToList();
                sb.AppendLine($"Lights enabled: {lights.Count} (pixel lights allowed per object: {QualitySettings.pixelLightCount}). " +
                              $"Rendering shadows (shadows on, intensity > 0, strength > 0): {casting.Count} = " +
                              string.Join(", ", casting.GroupBy(l => l.type).Select(g => $"{g.Count()} {g.Key}").ToArray()) +
                              ". Each one renders its own shadow map (directional: one per cascade).");
                sb.AppendLine(string.Format(C, "  {0,-11} {1,9} {2,9} {3,-5} {4,8} {5,-10} {6}", "Type", "Intensity", "Range", "Shad.", "Strength", "Mode", "Group / light"));
                foreach (var l in lights.OrderByDescending(l => l.shadows != LightShadows.None && l.intensity > 0).ThenByDescending(l => l.intensity).ThenByDescending(l => l.range).Take(60))
                    sb.AppendLine(string.Format(C, "  {0,-11} {1,9:0.###} {2,9:0} {3,-5} {4,8:0.##} {5,-10} {6} / {7}",
                        l.type, l.intensity, l.range, l.shadows, l.shadowStrength, l.renderMode, GroupOf(l), l.name));
                sb.AppendLine();

                sb.AppendLine("Code that changes quality settings (IL scan of loaded assemblies):");
                foreach (var line in ScanSetters()) sb.AppendLine("  " + line);

                Directory.CreateDirectory(DeepTiming.Folder);
                string path = Path.Combine(DeepTiming.Folder, $"RenderCensus-{scene}-{DateTime.Now:yyyyMMdd-HHmmss}.txt");
                File.WriteAllText(path, sb.ToString());
                Status = "Saved: " + path;
                Log.Info($"Render census written ({sw.ElapsedMilliseconds} ms): {path}");
            }
            catch (Exception e) { Status = "Failed: " + e.Message; Log.Warn("Render census failed: " + e); }
        }

        static long Vertices(Renderer r)
        {
            try
            {
                if (r is SkinnedMeshRenderer smr) return smr.sharedMesh != null ? smr.sharedMesh.vertexCount : 0;
                var mf = r.GetComponent<MeshFilter>();
                return mf != null && mf.sharedMesh != null ? mf.sharedMesh.vertexCount : 0;
            }
            catch { return 0; }
        }

        static string GroupOf(Component c)
        {
            var part = c.GetComponentInParent<Part>();
            if (part != null)
            {
                string url = part.partInfo?.partUrl ?? "";
                string mod = url.Contains("/") ? url.Substring(0, url.IndexOf('/')) : (part.partInfo?.name ?? "?");
                return "Parts: " + mod;
            }
            return "Object: " + c.transform.root.name;
        }

        /// <summary>Methods in loaded assemblies whose IL calls a QualitySettings setter (a call/callvirt token check).</summary>
        static IEnumerable<string> ScanSetters()
        {
            var hits = new SortedSet<string>(StringComparer.Ordinal);
            const BindingFlags F = BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            var assemblies = AssemblyLoader.loadedAssemblies.Select(a => a.assembly).Where(a => a != null).Distinct().ToList();
            assemblies.Add(typeof(Part).Assembly);
            foreach (var asm in assemblies)
            {
                Type[] types;
                try { types = asm.GetTypes(); } catch (ReflectionTypeLoadException e) { types = e.Types.Where(t => t != null).ToArray(); } catch { continue; }
                foreach (var t in types)
                {
                    MethodBase[] methods;
                    try { methods = t.GetMethods(F).Cast<MethodBase>().Concat(t.GetConstructors(F)).ToArray(); } catch { continue; }
                    foreach (var m in methods)
                    {
                        byte[] il;
                        try { il = m.GetMethodBody()?.GetILAsByteArray(); } catch { continue; }
                        if (il == null) continue;
                        for (int i = 0; i + 4 < il.Length; i++)
                        {
                            if (il[i] != 0x28 && il[i] != 0x6F) continue;   // call, callvirt
                            int token = BitConverter.ToInt32(il, i + 1);
                            if ((token >> 24) != 0x0A && (token >> 24) != 0x06) continue;   // MemberRef or MethodDef
                            MethodBase target;
                            try { target = m.Module.ResolveMethod(token); } catch { continue; }
                            if (target?.DeclaringType != typeof(QualitySettings) || !WatchedSetters.Contains(target.Name)) continue;
                            hits.Add($"{target.Name.Substring(4)} <- {asm.GetName().Name}: {t.FullName}.{m.Name}");
                        }
                    }
                }
            }
            return hits.Count > 0 ? hits : (IEnumerable<string>)new[] { "(none found)" };
        }
    }
}
