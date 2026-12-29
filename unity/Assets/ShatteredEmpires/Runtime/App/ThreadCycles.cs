using System;
using System.Runtime.InteropServices;

namespace SE.Runtime.App
{
    /// <summary>
    /// fb/farfps (2026-12-29): the calling thread's CPU cycles (Windows QueryThreadCycleTime), for telling a phase that
    /// computes from one that waits (on a job, the render thread or a lock) in the stress report. A wall-clock timer counts
    /// both; cycles only count the time the thread ran. Zero where the call is not available. Diagnostics only.
    /// </summary>
    public static class ThreadCycles
    {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        [DllImport("kernel32.dll")] static extern bool QueryThreadCycleTime(IntPtr thread, out ulong cycles);
        [DllImport("kernel32.dll")] static extern IntPtr GetCurrentThread();
        static bool broken;
        public static ulong Now()
        {
            if (broken) return 0;
            try { return QueryThreadCycleTime(GetCurrentThread(), out ulong c) ? c : 0; }
            catch (Exception) { broken = true; return 0; }
        }
#else
        public static ulong Now() => 0;
#endif
    }
}
