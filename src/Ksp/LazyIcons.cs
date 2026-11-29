using System;
using System.Collections.Generic;
using System.Diagnostics;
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
            installed = HarmonyBridge.Prefix(create, typeof(LazyIcons).GetMethod(nameof(Prefix), BindingFlags.NonPublic | BindingFlags.Static));
        }

        public static bool Installed => installed;

        // Harmony: __result and the out parameter by ref.
        static bool Prefix(PartLoader __instance, GameObject newPart, ref GameObject __result, ref float iconScale)
        {
            try
            {
                if (building || !Settings.Current.LazyIcons || HighLogic.LoadedScene != GameScenes.LOADING || newPart == null) return true;
                if (HasIconOnly(newPart.transform)) return true;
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
                Log.Info($"Deferred icons: {pending.Count} to build ({deferred} skipped while loading).");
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
                UnityEngine.Object.Destroy(placeholder);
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
