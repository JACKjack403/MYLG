using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace OCLive
{
    // OBS needs a visible, non-minimized Unity window. Leave only the outside
    // border at the desktop edge and keep the client area at its original size.
    sealed class GreenScreen : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        struct Bounds { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr w, out Bounds rect);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr w);
        [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr w);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr w);
        [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr w, int command);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr w, out uint pid);
        [DllImport("user32.dll", CharSet=CharSet.Unicode)]
        static extern int GetClassName(IntPtr w, StringBuilder name, int capacity);
        [DllImport("user32.dll")]
        static extern bool SetWindowPos(IntPtr w, IntPtr after, int x, int y, int width, int height, uint flags);
        delegate void WindowEvent(IntPtr hook, uint kind, IntPtr w, int obj, int child, uint thread, uint time);
        [DllImport("user32.dll")]
        static extern IntPtr SetWinEventHook(uint first, uint last, IntPtr module, WindowEvent callback,
                                             uint process, uint thread, uint flags);
        [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr hook);
        const uint MinimizeStart=0x16, MinimizeEnd=0x17, Destroy=0x8001, Show=0x8002, Location=0x800B;
        const uint NoSize=1, NoActivate=16, AsyncPosition=0x4000;
        const int ShowNormalInactive=4;
        static readonly IntPtr Bottom = new IntPtr(1);

        readonly Process player;
        // Keep the callback alive for the lifetime of the out-of-context hooks.
        readonly WindowEvent callback;
        readonly IntPtr minimizeHook, lifeHook, moveHook;
        readonly Action changed;
        IntPtr window;
        bool scheduled;
        Point? origin;
        public bool Parked { get; private set; }
        public bool Ready { get { return window!=IntPtr.Zero; } }

        public bool Watching { get { return minimizeHook!=IntPtr.Zero && lifeHook!=IntPtr.Zero && moveHook!=IntPtr.Zero; } }

        public GreenScreen(Process process, Action onChange)
        {
            player=process;
            Parked=true;
            changed=onChange;
            callback=OnEvent;
            uint pid=(uint)process.Id;
            minimizeHook=SetWinEventHook(MinimizeStart,MinimizeEnd,IntPtr.Zero,callback,pid,0,0);
            lifeHook=SetWinEventHook(Destroy,Show,IntPtr.Zero,callback,pid,0,0);
            moveHook=SetWinEventHook(Location,Location,IntPtr.Zero,callback,pid,0,0);
        }

        void OnEvent(IntPtr hook, uint kind, IntPtr w, int obj, int child, uint thread, uint time)
        {
            if (obj!=0 || child!=0 || w==IntPtr.Zero || (Ready && window!=w)) return;
            if (kind==Destroy) window=IntPtr.Zero;
            changed();
        }

        public void Dispose()
        {
            if (minimizeHook!=IntPtr.Zero) UnhookWinEvent(minimizeHook);
            if (lifeHook!=IntPtr.Zero) UnhookWinEvent(lifeHook);
            if (moveHook!=IntPtr.Zero) UnhookWinEvent(moveHook);
            GC.KeepAlive(callback);
        }

        bool FindWindow()
        {
            uint pid;
            if (Ready && GetWindowThreadProcessId(window,out pid)!=0 && pid==player.Id && IsWindowVisible(window))
                return true;
            IntPtr handle;
            try { player.Refresh(); handle=player.MainWindowHandle; }
            catch (InvalidOperationException)
            {
                if (!player.HasExited) throw;
                window=IntPtr.Zero;
                return false;
            }
            if (handle==IntPtr.Zero || GetWindowThreadProcessId(handle,out pid)==0 || pid!=player.Id)
            {
                window=IntPtr.Zero;
                return false;
            }
            if (window!=handle)
            {
                window=IntPtr.Zero;
                var name=new StringBuilder(64);
                GetClassName(handle,name,name.Capacity);
                if (name.ToString()!="UnityWndClass") return false;
                window=handle;
                if (!scheduled)
                {
                    scheduled=true;
                    GameScheduling.Apply(player,true);
                }
            }
            return true;
        }

        public bool Update(bool toggle)
        {
            if (!FindWindow()) return false;
            bool park=toggle ? !Parked : Parked;
            bool minimized=IsIconic(window);
            if (!toggle && !park && !minimized) return true;
            // A minimize request should never leave OBS with a minimized source.
            if (minimized || (park && IsZoomed(window)))
            {
                if (!ShowWindowAsync(window,ShowNormalInactive)) return false;
                if (!toggle || park) { Parked=true; return true; }
            }
            Bounds rect;
            if (!GetWindowRect(window,out rect)) return false;
            var desktop=SystemInformation.VirtualScreen;
            int x=desktop.Right-1, y=desktop.Bottom-1;
            if (park)
            {
                if (rect.Left==x && rect.Top==y) { Parked=true; return true; }
                if (!origin.HasValue || !Parked) origin=new Point(rect.Left,rect.Top);
                if (!SetWindowPos(window,Bottom,x,y,0,0,NoSize|NoActivate|AsyncPosition)) return false;
            }
            else
            {
                Point point=origin ?? Point.Empty;
                var area=Screen.FromPoint(point).WorkingArea;
                int width=rect.Right-rect.Left, height=rect.Bottom-rect.Top;
                x=Math.Max(area.Left,Math.Min(point.X,area.Right-width));
                y=Math.Max(area.Top,Math.Min(point.Y,area.Bottom-height));
                if (!SetWindowPos(window,IntPtr.Zero,x,y,0,0,NoSize|AsyncPosition)) return false;
            }
            Parked=park;
            return true;
        }
    }
}
