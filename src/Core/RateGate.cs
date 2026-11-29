namespace KSPOptimizer.Core
{
    /// <summary>
    /// The delta-V cap's decision: may stock's delta-V simulation start now? Structural changes (staging, parts added
    /// or removed, docking: stock marks them by resetting its part caches) always may; other reruns at most once per
    /// interval. Calls where stock wouldn't run anything anyway are let through without using up the slot.
    /// </summary>
    public static class RateGate
    {
        public static bool Allow(double now, ref double last, double interval, bool structural, bool due)
        {
            if (!due) return true;
            // now < last: the clock went back (a new scene restarts Time.time).
            if (structural || interval <= 0 || now - last >= interval || now < last)
            {
                last = now;
                return true;
            }
            return false;
        }
    }

    /// <summary>How much to allocate once to leave the managed heap a given amount of free room.</summary>
    public static class HeapPlan
    {
        public const int MaxMegabytes = 8192;

        /// <summary>Megabytes to allocate (and drop) so the heap is at least used + headroom.</summary>
        public static int MegabytesToAllocate(long heapBytes, long usedBytes, int headroomMb)
        {
            if (headroomMb <= 0 || heapBytes <= 0 || usedBytes < 0) return 0;
            long want = usedBytes + (long)headroomMb * 1024 * 1024;
            long missing = want - heapBytes;
            if (missing <= 0) return 0;
            long mb = (missing + 1024 * 1024 - 1) / (1024 * 1024);
            return (int)System.Math.Min(mb, MaxMegabytes);
        }
    }
}
