using System;
using System.IO;
using UnityEngine;
using UnityEngine.Profiling;

namespace KSPOptimizer
{
    /// <summary>
    /// Records a Unity Profiler capture straight to a file (PluginData/Profiles/*.raw), for the Unity Editor's
    /// profiler to open with its Load button. Only in a development player (Unity's development KSP_x64.exe and
    /// UnityPlayer.dll); a normal KSP can't profile. Avoids the live editor connection, which went blank after the
    /// main menu on the user's machine.
    /// </summary>
    internal static class ProfilerCapture
    {
        /// <summary>Whether this KSP looks like Unity's development player (a normal one records nothing).</summary>
        public static bool DevPlayer => Debug.isDebugBuild || Profiler.supported;
        public static string Result = "";
        public static bool Recording { get; private set; }
        public static string Last = "";
        static float until;
        static string lastBase = "";

        public static string Folder => Path.Combine(Settings.Folder, "Profiles");

        public static void Start(float seconds)
        {
            if (Recording) return;
            try
            {
                Directory.CreateDirectory(Folder);
                // Unity appends .raw to the name.
                string path = Path.Combine(Folder, $"{HighLogic.LoadedScene}-{DateTime.Now:yyyyMMdd-HHmmss}");
                Profiler.maxUsedMemory = 512 * 1024 * 1024;
                Profiler.logFile = path;
                Profiler.enableBinaryLog = true;
                Profiler.enabled = true;
                Recording = true;
                until = Time.realtimeSinceStartup + seconds;
                Last = path + ".raw";
                lastBase = path;
                Result = "Recording...";
                Log.Info($"Profiler capture started ({seconds:0} s): {Last}");
            }
            catch (Exception e) { Log.Warn("Profiler capture couldn't start: " + e.Message); Recording = true; Stop(); }
        }

        /// <summary>Called every frame: stops the capture when its time is up.</summary>
        public static void Tick()
        {
            if (Recording && Time.realtimeSinceStartup >= until) Stop();
        }

        public static void Stop()
        {
            if (!Recording) return;   // never touch the profiler unless we started it (it would cut a live session)
            try
            {
                Profiler.enabled = false;
                Profiler.enableBinaryLog = false;
                Profiler.logFile = "";
            }
            catch (Exception e) { Log.Warn("Profiler capture couldn't stop cleanly: " + e.Message); }
            Recording = false;
            // Report what was actually written: a normal (non-development) player writes nothing.
            long size = 0;
            foreach (var f in new[] { Last, lastBase })
                if (!string.IsNullOrEmpty(f) && File.Exists(f)) { size = new FileInfo(f).Length; Last = f; break; }
            Result = size > 0
                ? $"Saved {size / (1024.0 * 1024.0):0.0} MB: {Last}"
                : "No data was written: this KSP isn't running Unity's development player (see Profiling Steps.md).";
            Log.Info($"Profiler capture stopped: {Result} (isDebugBuild {Debug.isDebugBuild}, Profiler.supported {Profiler.supported})");
        }
    }
}
