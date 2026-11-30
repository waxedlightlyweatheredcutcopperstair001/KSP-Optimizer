using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace KSPOptimizer
{
    /// <summary>Marks a part icon that hasn't been built yet (kept by copies, so a database reload's copies are found too).</summary>
    public sealed class IconPlaceholder : MonoBehaviour { }

    /// <summary>
    /// Deferred part icons: while KSP loads, PartLoader.CreatePartIcon (an instantiated, stripped copy of every part,
    /// ~7 s for ~2,500 parts) is skipped and an empty placeholder is stored instead. At the main menu the real icons are
    /// built in the background within a per-frame time budget, and whatever is left is built at once when the main
    /// menu is left, before the editor, R&D or the craft browser can show an icon. Parts with "Icon_Only" geometry
    /// (removed from the part right after the icon is made) are built normally. Each real icon replaces the placeholder
    /// in AvailablePart.iconPrefab/iconScale and in PartLoader's icon lookup, and the part's cached icon renderers are
    /// cleared. KSPCF's faster icon builder (a transpiler on the same method) still builds them.
    /// </summary>
    internal static class LazyIcons
    {
        static bool installed, building;
        static MethodInfo create;
        static FieldInfo finderByIcon, iconRenderers;
        static int deferred;
        static List<AvailablePart> pending;
        static readonly Stopwatch work = new Stopwatch();
        public static int Built, Failed;
        public static string Status = "";

        public static int Pending => pending?.Count ?? (deferred > 0 ? deferred : 0);

        /// <summary>At start-up, before parts are compiled.</summary>
        public static void Install()
        {
            if (installed || !Settings.Current.LazyIcons) return;
            create = typeof(PartLoader).GetMethod("CreatePartIcon", BindingFlags.NonPublic | BindingFlags.Instance);
            finderByIcon = typeof(PartLoader).GetField("APFinderByIcon", BindingFlags.NonPublic | BindingFlags.Instance);
            iconRenderers = typeof(AvailablePart).GetField("_iconRenderers", BindingFlags.NonPublic | BindingFlags.Instance);
            if (create == null || finderByIcon == null) { Log.Warn("Deferred icons: PartLoader members not found: off."); return; }
            ScanForIconReaders();
            installed = HarmonyBridge.Prefix(create, typeof(LazyIcons).GetMethod(nameof(Prefix), BindingFlags.NonPublic | BindingFlags.Static));
        }

        // Code that reads or writes AvailablePart.iconPrefab (Procedural Parts edits the icon while parts compile:
        // 0.6.0 crashed loading with a placeholder there). Parts with a module from such code keep a stock icon.
        static readonly HashSet<Assembly> touchingAssemblies = new HashSet<Assembly>();
        static readonly HashSet<Type> touchingTypes = new HashSet<Type>();
        public static int KeptForMods;

        static void ScanForIconReaders()
        {
            var sw = Stopwatch.StartNew();
            var field = typeof(AvailablePart).GetField("iconPrefab");
            var stock = typeof(Part).Assembly;
            var own = typeof(LazyIcons).Assembly;
            var assemblies = AssemblyLoader.loadedAssemblies.Select(a => a.assembly).Where(a => a != null && a != own).Distinct().ToList();
            if (!assemblies.Contains(stock)) assemblies.Add(stock);
            foreach (var asm in assemblies)
            {
                if (asm.GetName().Name == "0Harmony") continue;
                // KSPCF reads iconPrefab only when its loader copies the built-in parts, before any part is compiled.
                if (asm.GetName().Name == "KSPCommunityFixes") continue;
                foreach (var t in ReadersIn(asm, field))
                {
                    if (asm != stock) { touchingAssemblies.Add(asm); break; }
                    var outer = t;
                    while (outer.DeclaringType != null) outer = outer.DeclaringType;   // compiler-made nested types
                    touchingTypes.Add(outer);
                }
            }
            // A module may call a helper library that touches the icon: flag assemblies that reference a flagged one.
            bool grew = true;
            while (grew)
            {
                grew = false;
                foreach (var asm in assemblies)
                {
                    if (asm == stock || touchingAssemblies.Contains(asm)) continue;
                    AssemblyName[] refs;
                    try { refs = asm.GetReferencedAssemblies(); } catch { continue; }
                    if (refs.Any(r => touchingAssemblies.Any(f => f.GetName().Name == r.Name))) { touchingAssemblies.Add(asm); grew = true; }
                }
            }
            Log.Info($"Deferred icons: icon-touching code found in {touchingAssemblies.Count} mod assemblies " +
                     $"({string.Join(", ", touchingAssemblies.Select(a => a.GetName().Name).OrderBy(n => n).ToArray())}) and " +
                     $"{touchingTypes.Count} stock types ({sw.ElapsedMilliseconds} ms); their parts keep stock icons.");
        }

        static IEnumerable<Type> ReadersIn(Assembly asm, FieldInfo field)
        {
            Type[] types;
            try { types = asm.GetTypes(); } catch (ReflectionTypeLoadException e) { types = e.Types.Where(t => t != null).ToArray(); } catch { yield break; }
            const BindingFlags F = BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            foreach (var t in types)
            {
                MethodBase[] methods;
                try { methods = t.GetMethods(F).Cast<MethodBase>().Concat(t.GetConstructors(F)).ToArray(); } catch { continue; }
                bool hit = false;
                foreach (var m in methods)
                {
                    byte[] il;
                    try { il = m.GetMethodBody()?.GetILAsByteArray(); } catch { continue; }
                    if (il == null) continue;
                    for (int i = 0; i + 4 < il.Length && !hit; i++)
                    {
                        if (il[i] < 0x7B || il[i] > 0x7D) continue;   // ldfld, ldflda, stfld
                        int token = BitConverter.ToInt32(il, i + 1);
                        int table = token >> 24;
                        if (table != 0x04 && table != 0x0A) continue;  // FieldDef, MemberRef
                        FieldInfo f;
                        try { f = m.Module.ResolveField(token); } catch { continue; }
                        if (f == field) hit = true;
                    }
                    if (hit) break;
                }
                if (hit) yield return t;
            }
        }

        static bool TouchedByMods(GameObject part)
        {
            foreach (var c in part.GetComponents<MonoBehaviour>())
            {
                if (c == null) continue;
                var t = c.GetType();
                if (touchingAssemblies.Contains(t.Assembly)) return true;
                for (var b = t; b != null && b != typeof(MonoBehaviour); b = b.BaseType)
                    if (touchingTypes.Contains(b)) return true;
            }
            return false;
        }

        public static bool Installed => installed;

        // Harmony: __result and the out parameter by ref.
        static bool Prefix(PartLoader __instance, GameObject newPart, ref GameObject __result, ref float iconScale)
        {
            try
            {
                if (building || !Settings.Current.LazyIcons || HighLogic.LoadedScene != GameScenes.LOADING || newPart == null) return true;
                if (HasIconOnly(newPart.transform)) return true;
                if (TouchedByMods(newPart)) { KeptForMods++; return true; }
                var holder = new GameObject(newPart.name + " icon");
                holder.AddComponent<IconPlaceholder>();
                holder.transform.parent = __instance.transform;
                holder.SetActive(false);
                __result = holder;
                iconScale = 1f;
                deferred++;
                return false;
            }
            catch (Exception) { return true; }
        }

        static bool HasIconOnly(Transform t)
        {
            foreach (var c in t.GetComponentsInChildren<Transform>(true))
                if (c.CompareTag("Icon_Only")) return true;
            return false;
        }

        /// <summary>Every frame outside loading: build icons for up to <paramref name="budgetMs"/> (or all if 0).</summary>
        public static void Work(double budgetMs)
        {
            if (!installed || deferred == 0 && pending == null) return;
            if (HighLogic.LoadedScene == GameScenes.LOADING || PartLoader.Instance == null || !PartLoader.Instance.IsReady()) return;
            if (pending == null)
            {
                pending = new List<AvailablePart>();
                foreach (var ap in PartLoader.LoadedPartsList)
                    if (ap?.iconPrefab != null && ap.iconPrefab.GetComponent<IconPlaceholder>() != null && ap.partPrefab != null)
                        pending.Add(ap);
                Log.Info($"Deferred icons: {pending.Count} to build ({deferred} skipped while loading, {KeptForMods} built normally for mods that use icons).");
                deferred = 0;
            }
            work.Reset(); work.Start();
            var finder = finderByIcon.GetValue(PartLoader.Instance) as Dictionary<GameObject, AvailablePart>;
            while (pending.Count > 0 && (budgetMs <= 0 || work.Elapsed.TotalMilliseconds < budgetMs))
            {
                var ap = pending[pending.Count - 1];
                pending.RemoveAt(pending.Count - 1);
                BuildOne(ap, finder);
            }
            totalMs += work.Elapsed.TotalMilliseconds;
            if (pending.Count == 0)
            {
                pending = null;
                Status = $"{Built} icons built after loading ({totalMs / 1000:0.0} s spread over the main menu){(Failed > 0 ? $", {Failed} failed" : "")}.";
                Log.Info("Deferred icons: " + Status);
            }
        }

        static double totalMs;

        static void BuildOne(AvailablePart ap, Dictionary<GameObject, AvailablePart> finder)
        {
            var placeholder = ap.iconPrefab;
            if (placeholder == null || placeholder.GetComponent<IconPlaceholder>() == null) return;
            try
            {
                building = true;
                var args = new object[] { ap.partPrefab.gameObject, 0f };
                var icon = create.Invoke(PartLoader.Instance, args) as GameObject;
                if (icon == null) { Failed++; return; }
                icon.name = placeholder.name;
                ap.iconPrefab = icon;
                ap.iconScale = (float)args[1];
                if (finder != null)
                {
                    if (finder.TryGetValue(placeholder, out var owner) && owner == ap) finder.Remove(placeholder);
                    if (!finder.ContainsKey(icon)) finder[icon] = ap;
                }
                iconRenderers?.SetValue(ap, null);
                // Not destroyed: a mod that kept a reference to it (at the main menu, say) gets an empty object, not an
                // exception. It's an empty, inactive GameObject.
                Built++;
            }
            catch (Exception e)
            {
                Failed++;
                if (Failed <= 5) Log.Warn($"Deferred icons: {ap.name} failed: {(e.InnerException ?? e).Message}");
            }
            finally { building = false; }
        }
    }
}
