using System;
using System.Linq;
using System.Reflection;

namespace KSPOptimizer
{
    /// <summary>
    /// Harmony (the HarmonyKSP mod, assembly 0Harmony), bound by reflection so the plugin builds without it. Used to put
    /// a prefix on stock methods (the delta-V cap). Missing: those features
    /// say so in the log and do without.
    /// </summary>
    internal static class HarmonyBridge
    {
        static bool initialised;
        static object harmony;
        static Type methodType;
        static MethodInfo patch, unpatchAll;
        static Type harmonyType;

        public static bool Present { get; private set; }

        public static void Init()
        {
            if (initialised) return;
            initialised = true;
            Assembly h = null;
            foreach (var la in AssemblyLoader.loadedAssemblies)
                if (la.name == "0Harmony") { h = la.assembly; break; }
            harmonyType = h?.GetType("HarmonyLib.Harmony");
            methodType = h?.GetType("HarmonyLib.HarmonyMethod");
            if (harmonyType == null || methodType == null)
            {
                Log.Warn("Harmony (HarmonyKSP) is not installed: the delta-V cap is off.");
                return;
            }
            try
            {
                harmony = Activator.CreateInstance(harmonyType, "KSPOptimizer");
                patch = harmonyType.GetMethods().FirstOrDefault(m => m.Name == "Patch" && m.GetParameters().Length >= 2 &&
                                                                    m.GetParameters()[0].ParameterType == typeof(MethodBase));
                unpatchAll = harmonyType.GetMethods().FirstOrDefault(m => m.Name == "UnpatchAll" && !m.IsStatic &&
                                                                         m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == typeof(string));
                Present = patch != null;
                Log.Info($"Harmony {h.GetName().Version} found.");
            }
            catch (Exception e) { Log.Warn("Harmony couldn't be set up: " + e.Message); }
        }

        /// <summary>Put a static prefix (in this assembly) on a method; false if it couldn't.</summary>
        public static bool Prefix(MethodBase original, MethodInfo prefix) => Patch(original, prefix, null);

        /// <summary>Put a static prefix and/or postfix (in this assembly) on a method; false if it couldn't.</summary>
        public static bool Patch(MethodBase original, MethodInfo prefix, MethodInfo postfix)
        {
            Init();
            if (!Present || original == null || (prefix == null && postfix == null)) return false;
            try
            {
                var args = new object[patch.GetParameters().Length];
                args[0] = original;
                if (prefix != null) args[1] = Activator.CreateInstance(methodType, prefix);
                if (postfix != null && args.Length > 2) args[2] = Activator.CreateInstance(methodType, postfix);
                patch.Invoke(harmony, args);
                Log.Info($"Patched {original.DeclaringType?.Name}.{original.Name}.");
                return true;
            }
            catch (Exception e)
            {
                Log.Warn($"Couldn't patch {original.DeclaringType?.Name}.{original.Name}: {(e.InnerException ?? e).Message}");
                return false;
            }
        }

        /// <summary>A Harmony instance with its own ID, so its patches can all be removed without touching anyone else's.</summary>
        public static object NewInstance(string id)
        {
            Init();
            if (!Present || string.IsNullOrEmpty(id)) return null;
            try { return Activator.CreateInstance(harmonyType, id); }
            catch (Exception e) { Log.Warn("Couldn't create Harmony instance " + id + ": " + e.Message); return null; }
        }

        /// <summary>Prefix + finalizer on a method with the given instance, without logging (used for hundreds of methods).</summary>
        public static bool PatchQuiet(object instance, MethodBase original, MethodInfo prefix, MethodInfo finalizer, out string error)
        {
            error = null;
            if (instance == null || original == null || patch == null) { error = "Harmony not available"; return false; }
            try
            {
                var ps = patch.GetParameters();
                if (ps.Length < 5) { error = "this Harmony has no finalizers"; return false; }
                var args = new object[ps.Length];
                args[0] = original;
                if (prefix != null) args[1] = Activator.CreateInstance(methodType, prefix);
                if (finalizer != null) args[4] = Activator.CreateInstance(methodType, finalizer);
                patch.Invoke(instance, args);
                return true;
            }
            catch (Exception e) { error = (e.InnerException ?? e).Message; return false; }
        }

        /// <summary>Removes every patch made with this ID (never called with an empty ID: that would remove all mods' patches).</summary>
        public static bool UnpatchAll(object instance, string id)
        {
            if (instance == null || unpatchAll == null || string.IsNullOrEmpty(id)) return false;
            try { unpatchAll.Invoke(instance, new object[] { id }); return true; }
            catch (Exception e) { Log.Warn($"Couldn't remove the {id} patches: {(e.InnerException ?? e).Message}"); return false; }
        }
    }
}
