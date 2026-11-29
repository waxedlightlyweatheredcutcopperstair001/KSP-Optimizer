using UnityEngine;

namespace KSPOptimizer
{
    /// <summary>KSP.log lines tagged [KSPO], so what the mod detected and did can be read from a player's log.</summary>
    internal static class Log
    {
        const string Tag = "[KSPO] ";
        public static void Info(string msg) => Debug.Log(Tag + msg);
        public static void Warn(string msg) => Debug.LogWarning(Tag + msg);
        public static void Error(string msg) => Debug.LogError(Tag + msg);
    }
}
