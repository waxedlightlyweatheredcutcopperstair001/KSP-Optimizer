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
        public static bool Available => Debug.isDebugBuild;
        public static bool Recording { get; private set; }
        public static string Last = "";
        static float until;

        public static string Folder => Path.Combine(Settings.Folder, "Profiles");

        public static void Start(float seconds)
        {
            if (!Available || Recording) return;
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
            Log.Info("Profiler capture saved: " + Last);
            Recording = false;
        }
    }
}
