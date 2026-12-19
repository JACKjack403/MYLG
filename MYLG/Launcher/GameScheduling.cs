using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace OCLive
{
    // Only the two children started by this launcher. No process scanning,
    // adapter handles, timers, core pinning or changes to system settings.
    public static class GameScheduling
    {
        [DllImport("gdi32.dll", ExactSpelling=true)]
        static extern int D3DKMTGetProcessSchedulingPriorityClass(IntPtr process, out int priority);
        [DllImport("gdi32.dll", ExactSpelling=true)]
        static extern int D3DKMTSetProcessSchedulingPriorityClass(IntPtr process, int priority);

        public static void Apply(Process child, bool render)
        {
            string mode=Environment.GetEnvironmentVariable("MYLG_GAME_PRIORITY");
            if (mode=="0" || Environment.GetEnvironmentVariable("MYLG_ORIGINAL_RENDER")=="1") return;
            try
            {
                if (mode!="gpu" && child.PriorityClass==ProcessPriorityClass.Normal)
                    child.PriorityClass=ProcessPriorityClass.BelowNormal;
            }
            catch (Win32Exception) { }
            catch (InvalidOperationException) { return; }
            if (!render || mode=="cpu") return;
            try
            {
                const int normal=2, belowNormal=1;
                int current;
                IntPtr handle=child.Handle;
                if (D3DKMTGetProcessSchedulingPriorityClass(handle,out current)==0 && current==normal)
                    D3DKMTSetProcessSchedulingPriorityClass(handle,belowNormal);
            }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
            catch (Win32Exception) { }
            catch (InvalidOperationException) { }
        }
    }
}
