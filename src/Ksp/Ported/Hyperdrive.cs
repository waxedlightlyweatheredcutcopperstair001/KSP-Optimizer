// Ported from Hyperdrive (https://github.com/warnix91/HYPERDRIVE, 1.0.1), MIT License, Copyright (c) 2026 Warnix.
// See LICENSE (third-party notices). Adapted to KSP Optimizer: own settings and log, no subsystem host, the parts of
// each feature that KSPCommunityFixes already covers left out.
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Threading;
using HarmonyLib;
using Highlighting;
using UnityEngine;
using UnityEngine.Rendering;

namespace KSPOptimizer.Ported
{
    /// <summary>A feature ported from Hyperdrive, with its own Harmony ID (only its own patches are ever removed).</summary>
    internal abstract class PortedFeature
    {
        public abstract string Name { get; }
        public abstract string Label { get; }
        public abstract string Hint { get; }
        public abstract bool Setting { get; set; }
        /// <summary>Can be switched on and off in game; otherwise from the next launch.</summary>
        public virtual bool Live => false;
        public bool Active { get; private set; }
        public string State = "";
        Harmony harmony;

        public void Enable()
        {
            if (Active) return;
            if (!Setting) { State = "off"; return; }
            try
            {
                harmony = new Harmony("KSPOptimizer." + Name);
                OnEnable();
                Active = true;
                State = "on";
            }
            catch (Exception e)
            {
                try { harmony?.UnpatchAll(harmony.Id); } catch { }   // the ID, never null: null would remove every mod's patches
                State = "not available: " + e.Message;
                Log.Warn($"{Name}: {State}");
            }
        }

        public void Disable()
        {
            if (!Active) return;
            try { OnDisable(); } catch (Exception e) { Log.Warn($"{Name}: {e.Message}"); }
            try { harmony.UnpatchAll(harmony.Id); } catch (Exception e) { Log.Warn($"{Name}: couldn't remove its patches: {e.Message}"); }
            Active = false;
            State = "off";
        }

        protected abstract void OnEnable();
        protected virtual void OnDisable() { }
        public virtual void OnSceneReady(GameScenes scene) { }

        protected void Patch(MethodBase original, string prefix = null, string postfix = null, string transpiler = null, string finalizer = null)
        {
            if (original == null) throw new MissingMethodException("target method not found (game version?)");
            harmony.Patch(original, M(prefix), M(postfix), M(transpiler), M(finalizer));
        }

        HarmonyMethod M(string name)
        {
            if (name == null) return null;
            var m = AccessTools.Method(GetType(), name);
            if (m == null || !m.IsStatic) throw new MissingMethodException("patch method " + name + " missing");
            return new HarmonyMethod(m);
        }
    }

    /// <summary>All ported features. Only touched when Harmony is present (the types below need it).</summary>
    internal static class HyperdriveFeatures
    {
        public static readonly PortedFeature[] All =
        {
            new DelegateCache(), new LoadingBoost(), new CrashFixes(), new StockFixes(), new SaveRetry(), new HighlightIdle(), new ThermalCadence(),
        };

        public static void EnableAll()
        {
            foreach (var f in All) f.Enable();
            Log.Info("Ported from Hyperdrive: " + string.Join(", ", Array.ConvertAll(All, f => $"{f.Name} {f.State}")) + ".");
        }

        public static void SceneReady(GameScenes scene)
        {
            foreach (var f in All)
                if (f.Active) { try { f.OnSceneReady(scene); } catch (Exception e) { Log.Warn($"{f.Name}: {e.Message}"); } }
        }
    }

    /// <summary>
    /// Every Part and PartModule builds its KSPEvent/KSPAction delegates in Awake with
    /// Delegate.CreateDelegate(type, target, name, false), which looks the method up by name every time. The method found
    /// by the first call per (delegate type, target type, name) is reused: the same method stock would find. During
    /// loading and every time a vessel is loaded.
    /// </summary>
    internal sealed class DelegateCache : PortedFeature
    {
        static readonly MethodInfo ByName = AccessTools.Method(typeof(Delegate), nameof(Delegate.CreateDelegate),
            new[] { typeof(Type), typeof(object), typeof(string), typeof(bool) });
        static readonly Dictionary<Type, Dictionary<Type, Dictionary<string, MethodInfo>>> cache =
            new Dictionary<Type, Dictionary<Type, Dictionary<string, MethodInfo>>>();
        static readonly object gate = new object();
        static int replaced;
        static long hits, misses;

        public override string Name => "DelegateCache";
        public override string Label => "Part event lookups";
        public override string Hint => "Part and module events/actions bound once per type instead of looked up by name for every part (loading, vessel loads).";
        public override bool Setting { get => Settings.Current.HdDelegateCache; set => Settings.Current.HdDelegateCache = value; }

        protected override void OnEnable()
        {
            if (ByName == null) throw new MissingMethodException("Delegate.CreateDelegate(Type, object, string, bool)");
            replaced = 0;
            Patch(AccessTools.Method(typeof(BaseEventList), "CreateDelegates"), transpiler: nameof(Transpiler));
            Patch(AccessTools.Method(typeof(BaseActionList), "ReflectActions"), transpiler: nameof(Transpiler));
            if (replaced != 3) throw new InvalidOperationException(replaced + " CreateDelegate calls found, 3 expected");
        }

        public override void OnSceneReady(GameScenes scene)
        {
            if (scene == GameScenes.MAINMENU && hits + misses > 0)
                Log.Info($"DelegateCache: {hits} delegates from the cache, {misses} looked up by name.");
        }

        static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var create = AccessTools.Method(typeof(DelegateCache), nameof(Create));
            foreach (var i in instructions)
            {
                if (i.opcode == OpCodes.Call && i.operand is MethodInfo m && m == ByName) { i.operand = create; replaced++; }
                yield return i;
            }
        }

        static Delegate Create(Type type, object target, string method, bool ignoreCase)
        {
            if (type == null || target == null || method == null || ignoreCase) return Delegate.CreateDelegate(type, target, method, ignoreCase);
            var targetType = target.GetType();
            MethodInfo bound;
            Dictionary<string, MethodInfo> names;
            lock (gate)
            {
                if (!cache.TryGetValue(type, out var types)) cache[type] = types = new Dictionary<Type, Dictionary<string, MethodInfo>>();
                if (!types.TryGetValue(targetType, out names)) types[targetType] = names = new Dictionary<string, MethodInfo>(StringComparer.Ordinal);
                names.TryGetValue(method, out bound);
            }
            if (bound != null) { hits++; return Delegate.CreateDelegate(type, target, bound); }
            misses++;
            var result = Delegate.CreateDelegate(type, target, method, false);
            if (result != null && ReferenceEquals(result.Target, target) && result.Method != null)
                lock (gate) names[method] = result.Method;
            return result;
        }
    }

    /// <summary>
    /// First load only, restored at the main menu: asynchronous loads get High background priority, texture uploads a
    /// larger time slice and buffer, and vsync/the frame cap are lifted so loaders that do one item per frame aren't
    /// held to the display's rate. (Hyperdrive's FlightGlobals.fetch half is left to KSPCF MinorPerfTweaks.)
    /// </summary>
    internal sealed class LoadingBoost : PortedFeature
    {
        bool applied;
        UnityEngine.ThreadPriority priority;
        int slice, buffer, vsync, fps;

        public override string Name => "LoadingBoost";
        public override string Label => "Loading boost";
        public override string Hint => "While KSP loads: higher priority for background loading and texture uploads, no vsync or frame cap. Restored at the main menu.";
        public override bool Setting { get => Settings.Current.HdLoadingBoost; set => Settings.Current.HdLoadingBoost = value; }

        protected override void OnEnable()
        {
            if (HighLogic.LoadedScene != GameScenes.LOADING) return;
            priority = Application.backgroundLoadingPriority;
            slice = QualitySettings.asyncUploadTimeSlice; buffer = QualitySettings.asyncUploadBufferSize;
            vsync = QualitySettings.vSyncCount; fps = Application.targetFrameRate;
            Application.backgroundLoadingPriority = UnityEngine.ThreadPriority.High;
            QualitySettings.asyncUploadTimeSlice = Math.Max(slice, 8);
            QualitySettings.asyncUploadBufferSize = Math.Max(buffer, 64);
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            applied = true;
        }

        protected override void OnDisable() => Restore();

        public override void OnSceneReady(GameScenes scene) { if (scene == GameScenes.MAINMENU) Restore(); }

        void Restore()
        {
            if (!applied) return;
            applied = false;
            Application.backgroundLoadingPriority = priority;
            QualitySettings.asyncUploadTimeSlice = slice; QualitySettings.asyncUploadBufferSize = buffer;
            QualitySettings.vSyncCount = vsync; Application.targetFrameRate = fps;
        }
    }

    /// <summary>
    /// Crash freezes: when a part dies, each detached child becomes a vessel and the parent vessel rebuilds its
    /// resource sets once per piece (622 rebuilds, 534 ms for a 310-part crash in Hyperdrive's test). As KSP does when
    /// staging, the vessel's resource updates are held for the outermost Part.Die and done once at the end.
    /// </summary>
    internal sealed class CrashFixes : PortedFeature
    {
        static int depth;
        static Vessel vessel;
        static bool deferred;

        public override string Name => "CrashFixes";
        public override string Label => "Crash freezes";
        public override string Hint => "When parts break off, the vessel rebuilds its resource sets once at the end instead of once per piece (as KSP does when staging).";
        public override bool Setting { get => Settings.Current.HdCrashFixes; set => Settings.Current.HdCrashFixes = value; }
        public override bool Live => true;

        protected override void OnEnable() =>
            Patch(AccessTools.Method(typeof(Part), nameof(Part.Die), Type.EmptyTypes), prefix: nameof(DiePrefix), finalizer: nameof(DieFinalizer));

        protected override void OnDisable() { depth = 0; Restore(); }

        static void DiePrefix(Part __instance)
        {
            if (depth++ > 0) return;
            var v = __instance != null ? __instance.vessel : null;
            if (v == null || !v.updateResourcesOnEvent) return;
            vessel = v; deferred = true;
            v.updateResourcesOnEvent = false;
        }

        static Exception DieFinalizer(Exception __exception)
        {
            if (--depth <= 0) { depth = 0; Restore(); }
            return __exception;
        }

        static void Restore()
        {
            if (!deferred) return;
            var v = vessel;
            deferred = false; vessel = null;
            if (v == null) return;
            v.updateResourcesOnEvent = true;
            v.UpdateResourceSetsIfDirty();
        }
    }

    /// <summary>
    /// Two stock exception floods: an engine's sound fade (FXGroup.VolumeFade) reading its destroyed AudioSource after
    /// the part exploded, and KSC building colliders without a building throwing on every frame the mouse is over them.
    /// </summary>
    internal sealed class StockFixes : PortedFeature
    {
        static FieldInfo audioField;

        public override string Name => "StockFixes";
        public override string Label => "Stock error fixes";
        public override string Hint => "Stops two stock error floods: engine sound fades after the engine exploded, and KSC buildings under the mouse.";
        public override bool Setting { get => Settings.Current.HdStockFixes; set => Settings.Current.HdStockFixes = value; }
        public override bool Live => true;

        protected override void OnEnable()
        {
            var iterator = AccessTools.FirstInner(typeof(FXGroup), t => t.Name.Contains("VolumeFade"));
            var moveNext = iterator != null ? AccessTools.Method(iterator, "MoveNext") : null;
            audioField = iterator != null ? AccessTools.Field(iterator, "audioSource") : null;
            if (moveNext == null || audioField == null || audioField.FieldType != typeof(AudioSource)) throw new MissingMethodException("FXGroup.VolumeFade");
            Patch(moveNext, finalizer: nameof(VolumeFadeFinalizer));
            var over = AccessTools.Method(typeof(SpaceCenterBuildingCollider), "OnMouseOver");
            var exit = AccessTools.Method(typeof(SpaceCenterBuildingCollider), "OnMouseExit");
            if (over != null && exit != null) { Patch(over, prefix: nameof(HoverPrefix)); Patch(exit, prefix: nameof(HoverPrefix)); }
        }

        static bool HoverPrefix(SpaceCenterBuildingCollider __instance) => (object)__instance.building != null;

        static Exception VolumeFadeFinalizer(object __instance, Exception __exception, ref bool __result)
        {
            if (__exception == null) return null;
            if (!(__exception is NullReferenceException) && !(__exception is MissingReferenceException)) return __exception;
            if (audioField.GetValue(__instance) as AudioSource != null) return __exception;   // not the known bug
            __result = false;   // end the coroutine
            return null;
        }
    }

    /// <summary>
    /// A config write (saves, PartDatabase.cfg, mods' settings) that fails only because another program holds the file
    /// for a moment (antivirus, indexing: Windows errors 32, 33, 1175-1177) is tried again up to 5 times, 40-200 ms apart.
    /// </summary>
    internal sealed class SaveRetry : PortedFeature
    {
        [ThreadStatic] static int depth;

        public override string Name => "SaveRetry";
        public override string Label => "Save retry";
        public override string Hint => "A save or config write blocked for a moment by an antivirus or indexer is tried again instead of failing.";
        public override bool Setting { get => Settings.Current.HdSaveRetry; set => Settings.Current.HdSaveRetry = value; }
        public override bool Live => true;

        protected override void OnEnable() =>
            Patch(AccessTools.Method(typeof(ConfigNode), nameof(ConfigNode.Save), new[] { typeof(string), typeof(string) }), finalizer: nameof(SaveFinalizer));

        static bool Held(IOException e)
        {
            int code = e.HResult & 0xFFFF;
            if (code == 32 || code == 33 || code == 1175 || code == 1176 || code == 1177) return true;
            string m = e.Message ?? "";
            return m.IndexOf("Sharing violation", StringComparison.OrdinalIgnoreCase) >= 0 || m.IndexOf("returned 1175", StringComparison.Ordinal) >= 0
                   || m.IndexOf("returned 1176", StringComparison.Ordinal) >= 0 || m.IndexOf("returned 32.", StringComparison.Ordinal) >= 0;
        }

        static Exception SaveFinalizer(ConfigNode __instance, string fileFullName, string header, Exception __exception, ref bool __result)
        {
            if (!(__exception is IOException io) || depth > 0 || __instance == null || !Held(io)) return __exception;
            for (int attempt = 1; attempt <= 5; attempt++)
            {
                Thread.Sleep(40 * attempt);
                depth++;
                try
                {
                    __result = __instance.Save(fileFullName, header);   // Save returns bool: callers see the retry's result
                    Log.Info($"SaveRetry: {Path.GetFileName(fileFullName)} written at attempt {attempt + 1} (held by another program: {io.Message}).");
                    return null;
                }
                catch (IOException again) when (Held(again)) { io = again; }
                catch (Exception other) { return other; }
                finally { depth--; }
            }
            Log.Warn($"SaveRetry: {Path.GetFileName(fileFullName)} still held by another program after 6 attempts: {io.Message}");
            return io;
        }
    }

    /// <summary>
    /// The part highlighting effect renders every frame, even with nothing highlighted: a full-screen buffer cleared,
    /// downsampled and blurred, then composited over the image. On frames where no highlighter is highlighted its
    /// command buffer is emptied and OnRenderImage copies the image instead. The frame something is highlighted, stock
    /// rebuilds the buffer before the camera renders. Same image, same highlights.
    /// </summary>
    internal sealed class HighlightIdle : PortedFeature
    {
        static AccessTools.FieldRef<HighlightingSystem, CommandBuffer> bufferOf;
        static FieldInfo highlightersField, dirtyField;
        static HashSet<Highlighter> highlighters;
        static readonly Dictionary<HighlightingSystem, int> idleFrame = new Dictionary<HighlightingSystem, int>();

        public override string Name => "HighlightIdle";
        public override string Label => "Idle highlighting";
        public override string Hint => "Skips the part-highlight passes (a full-screen blur and composite) on frames where nothing is highlighted.";
        public override bool Setting { get => Settings.Current.HdHighlightIdle; set => Settings.Current.HdHighlightIdle = value; }
        public override bool Live => true;

        protected override void OnEnable()
        {
            var preRender = AccessTools.Method(typeof(HighlightingSystem), "OnPreRender");
            var renderImage = AccessTools.Method(typeof(HighlightingSystem), "OnRenderImage");
            highlightersField = AccessTools.Field(typeof(Highlighter), "highlighters");
            dirtyField = AccessTools.Field(typeof(HighlightingSystem), "isDirty");
            if (preRender == null || renderImage == null || highlightersField == null || !highlightersField.IsStatic
                || highlightersField.FieldType != typeof(HashSet<Highlighter>) || dirtyField == null) throw new MissingMethodException("HighlightingSystem members");
            bufferOf = AccessTools.FieldRefAccess<HighlightingSystem, CommandBuffer>("renderBuffer");
            Patch(preRender, postfix: nameof(PreRenderPostfix));
            Patch(renderImage, prefix: nameof(RenderImagePrefix));
        }

        // Stock rebuilds what was emptied when told it's dirty.
        protected override void OnDisable()
        {
            foreach (var s in idleFrame.Keys) if (s != null) dirtyField.SetValue(s, true);
            idleFrame.Clear();
        }

        public override void OnSceneReady(GameScenes scene)
        {
            var gone = new List<HighlightingSystem>();
            foreach (var s in idleFrame.Keys) if (s == null) gone.Add(s);
            foreach (var s in gone) idleFrame.Remove(s);
        }

        static bool AnyHighlighted()
        {
            if (highlighters == null) highlighters = highlightersField.GetValue(null) as HashSet<Highlighter>;
            if (highlighters == null) return true;   // unknown: stock rendering
            foreach (var h in highlighters) if ((object)h != null && h.highlighted) return true;
            return false;
        }

        static void PreRenderPostfix(HighlightingSystem __instance)
        {
            if (__instance.GetType() != typeof(HighlightingSystem)) return;   // a subclass may render its own way
            var buffer = bufferOf(__instance);
            if (buffer == null || AnyHighlighted()) return;
            idleFrame[__instance] = Time.frameCount;
            if (buffer.sizeInBytes > 0) buffer.Clear();
        }

        static bool RenderImagePrefix(HighlightingSystem __instance, RenderTexture src, RenderTexture dst)
        {
            if (!idleFrame.TryGetValue(__instance, out int f) || f != Time.frameCount) return true;
            Graphics.Blit(src, dst);
            return false;
        }
    }

    /// <summary>
    /// Opt-in (changes when heat is integrated, not the model): a thermally calm vessel (no time warp, below Mach 0.8,
    /// every part under half its temperature limits) integrates heat every 3rd physics step instead of every step,
    /// through the stock model's own time accumulation (fTimeSinceThermo), phase-shifted per vessel.
    /// </summary>
    internal sealed class ThermalCadence : PortedFeature
    {
        const int Interval = 3;
        const double MachLimit = 0.8, MaxRatio = 0.5;
        public static long Calls, Skipped;

        public override string Name => "ThermalCadence";
        public override string Label => "Calm heat cadence";
        public override string Hint => "Experimental: a vessel with nothing heating up (subsonic, parts under half their limits) updates heat every 3rd physics step.";
        public override bool Setting { get => Settings.Current.HdThermalCadence; set => Settings.Current.HdThermalCadence = value; }
        public override bool Live => true;

        protected override void OnEnable()
        {
            foreach (var la in AssemblyLoader.loadedAssemblies)
                if (la.name == "ksp_plugin_adapter") throw new InvalidOperationException("Principia installed");
            Patch(AccessTools.Method(typeof(FlightIntegrator), "UpdateThermodynamics"), prefix: nameof(Prefix));
        }

        static bool Prefix(FlightIntegrator __instance, ref double ___fTimeSinceThermo, double ___fDeltaTime, bool ___isAnalytical)
        {
            Calls++;
            if (TimeWarp.CurrentRate != 1f || ___isAnalytical || __instance.mach > MachLimit) return true;
            double fixedDt = TimeWarp.fixedDeltaTime;
            if (___fTimeSinceThermo + ___fDeltaTime > fixedDt * (Interval - 0.5)) return true;
            var vessel = __instance.Vessel;
            if ((object)vessel == null) return true;
            double sinceLast = Planetarium.GetUniversalTime() - vessel.lastUT;
            if (vessel.lastUT < 0.0 || sinceLast < 0.0 || sinceLast > fixedDt * (Interval + 1)) return true;
            int step = (int)(Time.fixedTime / Time.fixedDeltaTime + 0.5f);
            int phase = vessel.GetInstanceID() & 0x7fffffff;
            if ((step + phase) % Interval == 0 || !BelowLimits(vessel.parts)) return true;
            ___fTimeSinceThermo += ___fDeltaTime;
            Skipped++;
            return false;
        }

        static bool BelowLimits(List<Part> parts)
        {
            for (int i = parts.Count; i-- > 0;)
            {
                var p = parts[i];
                if ((object)p == null) continue;
                if (p.temperature > p.maxTemp * MaxRatio || p.skinTemperature > p.skinMaxTemp * MaxRatio) return false;
            }
            return true;
        }
    }
}
