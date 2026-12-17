// Build from OC-Live using .NET Framework csc /target:winexe /codepage:65001
// /win32icon:Launcher\Live.ico /out:"MYLG 收起绿幕.exe" Tools\ParkGreenScreen.cs
using System;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal static class ParkGreenScreen
{
    [StructLayout(LayoutKind.Sequential)]
    struct Rect { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr mode);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr window);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int w, int h, uint flags);
    const uint NoSize = 1, NoActivate = 16;
    const int ShowNormalInactive = 4, RestoreWindow = 9, MaximizeWindow = 3;
    static readonly IntPtr Bottom = new IntPtr(1);

    [STAThread]
    static void Main()
    {
        SetProcessDpiAwarenessContext(new IntPtr(-4));
        bool first;
        using (var restore = new System.Threading.EventWaitHandle(false,
            System.Threading.EventResetMode.AutoReset, @"Local\MYLG.RestoreGreenScreen", out first))
        {
            if (!first) { restore.Set(); return; }
            var players = Process.GetProcessesByName("MYLG").Where(p => p.MainWindowTitle == "MYLG").ToArray();
            if (players.Length != 1)
            {
                MessageBox.Show(players.Length == 0 ? "请先启动角色，等绿幕出现后再收起。" : "请只保留一个 MYLG 角色窗口。",
                    "MYLG 收起绿幕");
                return;
            }
            using (var player = players[0])
            using (var tray = new NotifyIcon())
            using (var timer = new Timer { Interval = 300 })
            using (var icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath))
            {
                IntPtr window = player.MainWindowHandle;
                uint pid;
                if (GetWindowThreadProcessId(window, out pid) == 0 || pid != player.Id) return;
                bool maximized = IsZoomed(window);
                if (maximized || IsIconic(window)) ShowWindow(window, ShowNormalInactive);
                Rect start;
                if (!GetWindowRect(window, out start)) return;
                // Keep the non-client border on the desktop so WGC can keep acquiring frames.
                Func<bool> park = () => SetWindowPos(window, Bottom, SystemInformation.VirtualScreen.Right - 1,
                    SystemInformation.VirtualScreen.Bottom - 1, 0, 0, NoSize | NoActivate);
                tray.Icon = icon;
                tray.Text = "MYLG 绿幕在后台，点击恢复";
                tray.Click += delegate { Application.ExitThread(); };
                timer.Tick += delegate {
                    if (restore.WaitOne(0) || player.HasExited ||
                        GetWindowThreadProcessId(window, out pid) == 0 || pid != player.Id)
                    {
                        Application.ExitThread();
                        return;
                    }
                    if (IsIconic(window)) ShowWindow(window, ShowNormalInactive);
                    Rect current;
                    if (GetWindowRect(window, out current) &&
                        (current.Left != SystemInformation.VirtualScreen.Right - 1 ||
                        current.Top != SystemInformation.VirtualScreen.Bottom - 1)) park();
                };
                try
                {
                    tray.Visible = true;
                    if (!park()) { MessageBox.Show("无法移动绿幕窗口。", "MYLG"); return; }
                    timer.Start();
                    Application.Run();
                }
                finally
                {
                    timer.Stop();
                    tray.Visible = false;
                    if (!player.HasExited && GetWindowThreadProcessId(window, out pid) != 0 && pid == player.Id)
                    {
                        var area = Screen.FromPoint(new Point(start.Left, start.Top)).WorkingArea;
                        int x = Math.Max(area.Left, Math.Min(start.Left, area.Right - (start.Right - start.Left)));
                        int y = Math.Max(area.Top, Math.Min(start.Top, area.Bottom - (start.Bottom - start.Top)));
                        SetWindowPos(window, IntPtr.Zero, x, y, 0, 0, NoSize | NoActivate);
                        ShowWindow(window, maximized ? MaximizeWindow : RestoreWindow);
                    }
                }
            }
        }
    }
}
