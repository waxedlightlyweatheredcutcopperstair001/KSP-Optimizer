using System;
using System.Collections.Generic;
using System.Diagnostics;
using KSPOptimizer.Core;
using UnityEngine.LowLevel;
using PL = UnityEngine.PlayerLoop;

namespace KSPOptimizer
{
    /// <summary>
    /// Times the frame's main steps by adding a begin and an end marker round some of Unity's player-loop systems
    /// (physics, the script callbacks, canvases, rendering, present) and a frame marker at the start of the loop.
    /// Works on the current loop (other mods' additions are kept) and removes only its own markers.
    /// Cost: about 25 stopwatch reads per frame.
    /// </summary>
    internal static class FrameTimer
    {
        public static readonly FrameStats Stats = new FrameStats(240);
        public static bool Installed { get; private set; }

        static readonly Stopwatch clock = Stopwatch.StartNew();
        static readonly double tickMs = 1000.0 / Stopwatch.Frequency;
        static readonly long[] begin = new long[FrameStats.Phases];
        static readonly double[] acc = new double[FrameStats.Phases];
        static long frameStart = -1;

        /// <summary>The type every marker carries, so they can be found and removed.</summary>
        struct Marker { }

        sealed class Target
        {
            public Type Type; public Phase Phase;
            public Target(Type t, Phase p) { Type = t; Phase = p; }
        }

        static readonly Target[] Targets =
        {
            new Target(typeof(PL.FixedUpdate.PhysicsFixedUpdate), Phase.Physics),
            new Target(typeof(PL.FixedUpdate.ScriptRunBehaviourFixedUpdate), Phase.FixedScripts),
            new Target(typeof(PL.FixedUpdate.ScriptRunDelayedFixedFrameRate), Phase.FixedScripts),
            new Target(typeof(PL.Update.ScriptRunBehaviourUpdate), Phase.UpdateScripts),
            new Target(typeof(PL.Update.ScriptRunDelayedDynamicFrameRate), Phase.UpdateScripts),
            new Target(typeof(PL.PreLateUpdate.ScriptRunBehaviourLateUpdate), Phase.LateScripts),
            new Target(typeof(PL.PostLateUpdate.PlayerUpdateCanvases), Phase.Canvases),
            new Target(typeof(PL.PostLateUpdate.PlayerEmitCanvasGeometry), Phase.Canvases),
            new Target(typeof(PL.PostLateUpdate.FinishFrameRendering), Phase.Rendering),
            new Target(typeof(PL.EarlyUpdate.PresentBeforeUpdate), Phase.GpuWait),
            new Target(typeof(PL.PostLateUpdate.PresentAfterDraw), Phase.GpuWait),
        };

        static readonly PlayerLoopSystem.UpdateFunction[] begins = new PlayerLoopSystem.UpdateFunction[FrameStats.Phases];
        static readonly PlayerLoopSystem.UpdateFunction[] ends = new PlayerLoopSystem.UpdateFunction[FrameStats.Phases];

        static FrameTimer()
        {
            for (int i = 0; i < FrameStats.Phases; i++)
            {
                int p = i;
                begins[p] = () => begin[p] = clock.ElapsedTicks;
                ends[p] = () => acc[p] += (clock.ElapsedTicks - begin[p]) * tickMs;
            }
        }

        static void FrameBegin()
        {
            long now = clock.ElapsedTicks;
            if (frameStart >= 0) Stats.Add((now - frameStart) * tickMs, acc);
            Array.Clear(acc, 0, acc.Length);
            frameStart = now;
        }

        public static void Install()
        {
            if (Installed) return;
            try
            {
                var loop = PlayerLoop.GetCurrentPlayerLoop();
                if (Contains(loop)) loop = Strip(loop);
                var found = new HashSet<Type>();
                loop = Add(loop, found);
                PlayerLoop.SetPlayerLoop(loop);
                Installed = true;
                frameStart = -1;
                Stats.Clear();
                var missing = new List<string>();
                foreach (var t in Targets) if (!found.Contains(t.Type)) missing.Add(t.Type.Name);
                Log.Info($"Frame timer on: {found.Count} of {Targets.Length} player-loop steps timed" +
                         (missing.Count > 0 ? " (not found: " + string.Join(", ", missing.ToArray()) + ")" : "") + ".");
            }
            catch (Exception e) { Log.Warn("Frame timer couldn't be installed: " + e.Message); }
        }

        public static void Uninstall()
        {
            if (!Installed) return;
            try
            {
                PlayerLoop.SetPlayerLoop(Strip(PlayerLoop.GetCurrentPlayerLoop()));
                Log.Info("Frame timer off.");
            }
            catch (Exception e) { Log.Warn("Frame timer couldn't be removed: " + e.Message); }
            Installed = false;
            Stats.Clear();
        }

        static PlayerLoopSystem Mark(PlayerLoopSystem.UpdateFunction f) => new PlayerLoopSystem { type = typeof(Marker), updateDelegate = f };

        static PlayerLoopSystem Add(PlayerLoopSystem sys, HashSet<Type> found)
        {
            if (sys.subSystemList == null) return sys;
            var list = new List<PlayerLoopSystem>();
            if (sys.type == typeof(PL.Initialization)) list.Add(Mark(FrameBegin));
            foreach (var child in sys.subSystemList)
            {
                Target target = null;
                foreach (var t in Targets) if (t.Type == child.type) { target = t; break; }
                if (target != null) { list.Add(Mark(begins[(int)target.Phase])); found.Add(target.Type); }
                list.Add(Add(child, found));
                if (target != null) list.Add(Mark(ends[(int)target.Phase]));
            }
            sys.subSystemList = list.ToArray();
            return sys;
        }

        static PlayerLoopSystem Strip(PlayerLoopSystem sys)
        {
            if (sys.subSystemList == null) return sys;
            var list = new List<PlayerLoopSystem>();
            foreach (var child in sys.subSystemList)
                if (child.type != typeof(Marker)) list.Add(Strip(child));
            sys.subSystemList = list.ToArray();
            return sys;
        }

        static bool Contains(PlayerLoopSystem sys)
        {
            if (sys.type == typeof(Marker)) return true;
            if (sys.subSystemList != null)
                foreach (var c in sys.subSystemList) if (Contains(c)) return true;
            return false;
        }
    }
}
