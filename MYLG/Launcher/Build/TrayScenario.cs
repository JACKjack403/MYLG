// Test-only main, compiled by Test-LauncherTray.ps1 outside the working tree.
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Forms=System.Windows.Forms;

namespace OCLive
{
    static class TrayScenario
    {
        [STAThread] public static int Main(string[] args)
        {
            try
            {
                string name=Process.GetCurrentProcess().ProcessName;
                if (name=="MYLG") return DummyPlayer.Run();
                if (name=="python") return Capture(args);
                if (args.Length==0 || args[0]=="--runtime") return Check(args.Length>0);
                if (args[0]=="--panel") return Panel();
                if (args[0]=="--bench")
                {
                    using (var done=EventWaitHandle.OpenExisting(args[1]))
                        return TrayHost.Benchmark("--test","-u --video dummy.avi",done);
                }
                return LauncherEntry.Run(new string[0],Environment.GetEnvironmentVariable("TEST_MUTEX"));
            }
            catch (Exception ex)
            {
                File.WriteAllText(Process.GetCurrentProcess().Id+".error",ex.ToString());
                return 1;
            }
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static int Panel()
        {
            return Environment.GetEnvironmentVariable("TEST_BENCH")=="1"
                ? Program.RunWindow(true,null,true) : Program.TestPanel();
        }

        static int Capture(string[] args)
        {
            if (args.Count(a=>a=="--watch-pid")!=2 || !args.Contains("--stop-on-eof") || args.Contains("--camera"))
                throw new Exception("Incorrect camera safety flags");
            string id=Process.GetCurrentProcess().Id.ToString();
            var path=id+".keys";
            File.WriteAllText("tracking",id);
            using (var output=new StreamWriter(Console.OpenStandardOutput()) { AutoFlush=true })
            using (var input=Console.OpenStandardInput())
            {
                output.WriteLine("CAL loaded 1 1 1 -1 0 0 0 0 0 0 0 0");
                output.WriteLine("INPUT 30 1");
                int key;
                while ((key=input.ReadByte())>=0)
                {
                    File.AppendAllText(path,((char)key).ToString());
                    if (key=='C') output.WriteLine("CAL started 1 1 1 0 2 5 0 0 0 0 0 0");
                }
                File.AppendAllText(path,"!");
            }
            return 0;
        }

        static void Log(string value) { File.AppendAllText("result.log",value+Environment.NewLine); }

        static Process Start(string args)
        {
            return Process.Start(new ProcessStartInfo(Forms.Application.ExecutablePath,args) {UseShellExecute=false});
        }

        static void Wait(Func<bool> ready,string what)
        {
            var watch=Stopwatch.StartNew();
            while (!ready())
            {
                if (watch.Elapsed.TotalSeconds>20) throw new Exception("Timeout "+what);
                Thread.Sleep(50);
            }
        }

        static void CheckNoWpf(Process owner)
        {
            owner.Refresh();
            string[] forbidden={"PresentationFramework","PresentationCore","wpfgfx","WindowsBase"};
            var loaded=owner.Modules.Cast<ProcessModule>().Select(m=>m.ModuleName).Where(
                name=>forbidden.Any(p=>name.StartsWith(p,StringComparison.OrdinalIgnoreCase))).ToArray();
            if (loaded.Length!=0) throw new Exception("WPF loaded in owner: "+String.Join(" ",loaded));
            Log("PASS no WPF modules in owner. Working set MiB "+(owner.WorkingSet64/1048576.0).ToString("F2"));
        }

        static bool Gone(int pid)
        {
            try { using (var child=Process.GetProcessById(pid)) return child.HasExited; }
            catch (ArgumentException) { return true; }
        }

        static int Check(bool runtime)
        {
            string id=@"Local\MYLGTrayTest"+Guid.NewGuid().ToString("N");
            Environment.SetEnvironmentVariable("TEST_MUTEX",id);
            Environment.SetEnvironmentVariable("MYLG_NO_TRAY",null);
            Environment.SetEnvironmentVariable("OC_LIVE_CALIBRATION_TEST",runtime ? "1" : null);
            Log("Isolated session "+id);
            var owner=Start("--owner");
            int player=0,tracker=0;
            for (int n=1;n<=3;n++)
            {
                if (n>1)
                {
                    var second=Start("--owner");
                    if (!second.WaitForExit(2500) || second.ExitCode!=0) throw new Exception("Duplicate owner");
                }
                string file="panel"+n;
                Wait(()=>File.Exists(file) && new FileInfo(file).Length>0,file);
                int ui=int.Parse(File.ReadAllText(file));
                Wait(()=>Gone(ui),"hide "+file);
                if (n==3) break;
                if (n==1)
                {
                    Wait(()=>File.Exists("tracking"),"tracker");
                    player=int.Parse(File.ReadAllText("actor"));
                    tracker=int.Parse(File.ReadAllText("tracking"));
                    CheckNoWpf(owner);
                }
                if (Gone(player) || Gone(tracker)) throw new Exception("Lost session");
                Log("PASS "+file+" released. Owner "+owner.Id+" player "+player+" tracker "+tracker);
            }
            if (!owner.WaitForExit(5000) || owner.ExitCode!=0 || !Gone(player) || !Gone(tracker))
                throw new Exception("Session did not exit cleanly");
            if (runtime)
            {
                Log("PASS packaged player + MediaPipe, two restores, live preview, UDP feedback, tracker restart and clean exit");
                return 0;
            }
            string keys=File.ReadAllText(tracker+".keys");
            if (!keys.Contains("MC") || !keys.Contains("P") || !keys.Contains("H") ||
                !keys.Contains("N") || !keys.EndsWith("!")) throw new Exception("Control channel "+keys);
            Log("PASS restore twice, preview, calibration, green screen, camera restart, graceful close and EOF "+keys);
            Log("PASS compact layout bounds, monitor removal, virtual camera key with separator and non-ASCII text");
            File.Delete("tracking");
            Environment.SetEnvironmentVariable("TEST_BENCH","1");
            using (var done=new EventWaitHandle(false,EventResetMode.ManualReset,id+"Done"))
            {
                var bench=Start("--bench "+id+"Done");
                Wait(()=>File.Exists("tracking"),"bench startup");
                CheckNoWpf(bench);
                done.Set();
                if (!bench.WaitForExit(5000) || bench.ExitCode!=0) throw new Exception("Benchmark shutdown");
                Log("PASS benchmark startup and shutdown");
            }
            return 0;
        }
    }

    sealed partial class Program
    {
        public static int TestPanel()
        {
            var app=new Application();
            var ui=new Program(true);
            ui.Connect();
            int n=File.Exists("panel2") ? 3 : File.Exists("panel1") ? 2 : 1;
            ui.win.ContentRendered+=delegate { ui.Scenario(n); };
            return app.Run(ui.win);
        }

        void Scenario(int n)
        {
            bool runtime=Environment.GetEnvironmentVariable("OC_LIVE_CALIBRATION_TEST")=="1";
            const string testDevice=@"\\?\virtual|摄像头 1|demo";
            File.WriteAllText("panel"+n,Process.GetCurrentProcess().Id.ToString());
            if (n==1)
            {
                var small=new Rect(0,0,800,560);
                var second=new Rect(-1280,0,1280,720);
                var saved=new Rect(-1100,80,760,490);
                var clipped=new Rect(700,400,760,490);
                if (RestoreOrigin(saved,small,new[]{second})!=saved.TopLeft ||
                    RestoreOrigin(saved,small,new Rect[0])!=new Point(20,35) ||
                    RestoreOrigin(clipped,small,new[]{second})!=new Point(20,35))
                    throw new Exception("Restore outside the work area");
                selectedKey=testDevice;
                SelectMode(2);
                narrow=true;
                Get<CheckBox>("Camera").IsChecked=true;
                StartPlayer(Path.Combine(root,@"Build\Windows\MYLG.exe"));
                File.WriteAllText("actor",player.Id.ToString());
                if (runtime) win.Closed+=delegate { File.WriteAllText("tracking",tracker.Id.ToString()); };
                win.WindowState=WindowState.Minimized; // Before the first ready event.
                return;
            }
            if (player.Id.ToString()!=File.ReadAllText("actor") || tracker.Id.ToString()!=File.ReadAllText("tracking") ||
                index!=2 || !CameraOn || !narrow || !screenReady || selectedKey!=testDevice) throw new Exception("Restore failed");
            var timer=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(80) };
            if (n==2)
            {
                UpdateGreenScreen(true);
                if (Button("GreenScreen").Content.ToString()!="收起绿幕") throw new Exception("Green screen did not show");
                Menu("Cal",tabs[2]);
                CalibrationCommand('C');
                Preview(true);
                timer.Tick+=delegate {
                    if (step>=0 && receiving && (!runtime || Get<Image>("CameraImage").Source!=null))
                    {
                        timer.Stop();
                        win.WindowState=WindowState.Minimized;
                    }
                };
            }
            else
            {
                if (Button("GreenScreen").Content.ToString()!="收起绿幕") throw new Exception("Green screen moved");
                UpdateGreenScreen(true);
                Get<CheckBox>("Camera").IsChecked=false;
                ToggleCamera();
                bool restarting=false;
                timer.Tick+=delegate {
                    if (tracker==null && !restarting)
                    {
                        restarting=true;
                        Get<CheckBox>("Camera").IsChecked=true;
                        ToggleCamera();
                    }
                    else if (restarting && receiving)
                    {
                        timer.Stop();
                        closeAfterStop=true;
                        Stop();
                    }
                };
            }
            timer.Start();
        }
    }

    static class DummyPlayer
    {
        delegate IntPtr Callback(IntPtr w,uint message,IntPtr wp,IntPtr lp);
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        struct WindowClass
        {
            public uint style;
            public Callback procedure;
            public int classExtra,windowExtra;
            public IntPtr module,icon,cursor,brush;
            public string menu,name;
        }
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern ushort RegisterClass(ref WindowClass wc);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr CreateWindowEx(uint flags,string name,
            string title,uint style,int x,int y,int width,int height,IntPtr owner,IntPtr menu,IntPtr module,IntPtr data);
        [DllImport("user32.dll")] static extern IntPtr DefWindowProc(IntPtr w,uint msg,IntPtr wp,IntPtr lp);
        [DllImport("user32.dll")] static extern void PostQuitMessage(int status);
        public static int Run()
        {
            var wc=new WindowClass { name="UnityWndClass",module=Process.GetCurrentProcess().MainModule.BaseAddress,
                procedure=delegate(IntPtr w,uint m,IntPtr wp,IntPtr lp) {
                    if (m==2) PostQuitMessage(0);
                    return DefWindowProc(w,m,wp,lp);
                } };
            if (RegisterClass(ref wc)==0 || CreateWindowEx(0,wc.name,"Tray test",0x10CF0000,20,20,320,240,
                IntPtr.Zero,IntPtr.Zero,wc.module,IntPtr.Zero)==IntPtr.Zero) throw new Exception("Window creation");
            Forms.Application.Run();
            GC.KeepAlive(wc);
            return 0;
        }
    }
}
