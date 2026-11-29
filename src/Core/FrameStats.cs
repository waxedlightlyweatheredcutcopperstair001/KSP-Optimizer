using System;

namespace KSPOptimizer.Core
{
    /// <summary>Where a frame's time goes, measured between Unity's player-loop steps (FrameTimer).</summary>
    public enum Phase
    {
        Physics,        // FixedUpdate.PhysicsFixedUpdate: PhysX stepping, every fixed step of the frame
        FixedScripts,   // FixedUpdate scripts and WaitForFixedUpdate coroutines (parts, modules, mods)
        UpdateScripts,  // Update scripts and `yield return null` coroutines
        LateScripts,    // LateUpdate scripts
        Canvases,       // uGUI canvas rebuilds (stock UI)
        Rendering,      // FinishFrameRendering: cameras, image effects, command buffers
        GpuWait,        // presenting the frame: mostly waiting for the GPU
        Other,          // the rest of the frame (everything not measured above)
    }

    /// <summary>
    /// Rolling frame statistics (the last <see cref="Capacity"/> frames) plus totals since the scene began, for the
    /// window and the per-scene summary in KSP.log.
    /// </summary>
    public sealed class FrameStats
    {
        public const int Phases = 8;
        public readonly int Capacity;
        readonly double[] frames;
        readonly double[,] phases;
        int count, head;

        public long SceneFrames { get; private set; }
        public double SceneMs { get; private set; }
        public long SceneSlowFrames { get; private set; }   // frames over SlowFrameMs
        readonly double[] scenePhase = new double[Phases];
        public const double SlowFrameMs = 50;

        public FrameStats(int capacity = 120)
        {
            Capacity = Math.Max(1, capacity);
            frames = new double[Capacity];
            phases = new double[Capacity, Phases];
        }

        /// <summary>
        /// Add a frame: its length and the measured phases (Other is ignored and computed as what's left).
        /// Negative or NaN values count as 0.
        /// </summary>
        public void Add(double frameMs, double[] phaseMs)
        {
            frameMs = Clean(frameMs);
            double sum = 0;
            for (int i = 0; i < Phases; i++)
            {
                double v = i == (int)Phase.Other || phaseMs == null || i >= phaseMs.Length ? 0 : Clean(phaseMs[i]);
                phases[head, i] = v;
                sum += v;
            }
            // Measurements can overlap the frame boundary by a hair; never let "other" go negative.
            phases[head, (int)Phase.Other] = Math.Max(0, frameMs - sum);
            frames[head] = Math.Max(frameMs, sum);
            for (int i = 0; i < Phases; i++) scenePhase[i] += phases[head, i];
            SceneFrames++;
            SceneMs += frames[head];
            if (frames[head] > SlowFrameMs) SceneSlowFrames++;
            head = (head + 1) % Capacity;
            if (count < Capacity) count++;
        }

        static double Clean(double v) => double.IsNaN(v) || v < 0 ? 0 : v;

        public int Count => count;

        public double AverageFrameMs
        {
            get
            {
                if (count == 0) return 0;
                double s = 0;
                for (int i = 0; i < count; i++) s += frames[i];
                return s / count;
            }
        }

        public double AveragePhaseMs(Phase p)
        {
            if (count == 0) return 0;
            double s = 0;
            for (int i = 0; i < count; i++) s += phases[i, (int)p];
            return s / count;
        }

        /// <summary>The average of the slowest 1% of the frames held (at least one frame).</summary>
        public double SlowestPercentMs
        {
            get
            {
                if (count == 0) return 0;
                var copy = new double[count];
                Array.Copy(frames, copy, count);
                Array.Sort(copy);
                int k = Math.Max(1, count / 100);
                double s = 0;
                for (int i = count - k; i < count; i++) s += copy[i];
                return s / k;
            }
        }

        public double SceneAveragePhaseMs(Phase p) => SceneFrames == 0 ? 0 : scenePhase[(int)p] / SceneFrames;
        /// <summary>Total ms in a phase since the scene began (deep timing diffs these over its session).</summary>
        public double ScenePhaseTotalMs(Phase p) => scenePhase[(int)p];
        public double SceneAverageFrameMs => SceneFrames == 0 ? 0 : SceneMs / SceneFrames;

        public void ResetScene()
        {
            SceneFrames = 0; SceneMs = 0; SceneSlowFrames = 0;
            Array.Clear(scenePhase, 0, Phases);
        }

        public void Clear()
        {
            count = 0; head = 0;
            ResetScene();
        }

        public static double Fps(double frameMs) => frameMs > 0 ? 1000.0 / frameMs : 0;
    }
}
