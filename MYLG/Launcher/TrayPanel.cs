using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace OCLive
{
    // Only the panel thread issues requests. Reports have their own reader so
    // a busy renderer or a slow WPF layout cannot stall the control protocol.
    sealed class TrayPanel
    {
        readonly BlockingCollection<string> replies=new BlockingCollection<string>();
        readonly StreamWriter commands=new StreamWriter(Console.OpenStandardOutput(),new UTF8Encoding(false)) { AutoFlush=true };
        readonly Action<string> signal;
        volatile Action<string> report;

        public TrayPanel(Action<string> notify)
        {
            signal=notify;
            new Thread(Read) { IsBackground=true,Name="MYLG session" }.Start();
        }

        void Read()
        {
            try
            {
                using (var reader=new StreamReader(Console.OpenStandardInput(),Encoding.UTF8))
                {
                    string line;
                    while ((line=reader.ReadLine())!=null)
                    {
                        if (line.StartsWith("=",StringComparison.Ordinal)) replies.Add(line.Substring(1));
                        else if (line.StartsWith("@",StringComparison.Ordinal))
                        {
                            var handler=report;
                            if (handler!=null) handler(line);
                        }
                        else signal(line);
                    }
                }
            }
            catch (IOException) { }
            finally { replies.CompleteAdding(); signal("disconnected"); }
        }

        public string Request(string message)
        {
            commands.WriteLine(message);
            string response;
            if (!replies.TryTake(out response,5000)) throw new IOException("与 MYLG 托盘的连接已断开。");
            if (response.StartsWith("fail ",StringComparison.Ordinal))
                throw new IOException(Encoding.UTF8.GetString(Convert.FromBase64String(response.Substring(5))));
            return response;
        }

        public static string Pack(string text) { return Convert.ToBase64String(Encoding.UTF8.GetBytes(text)); }

        public Process Launch(string operation,string args)
        {
            return Process.GetProcessById(int.Parse(Request(operation+" "+Pack(args))));
        }

        public void Listen(int pid,TrackerInbox inbox)
        {
            string prefix="@"+pid+" ";
            report=delegate(string line) {
                if (line.StartsWith(prefix,StringComparison.Ordinal)) inbox.Receive(line.Substring(prefix.Length));
            };
            Request("listen "+pid);
        }
    }

    sealed partial class Program
    {
        TrayPanel tray;
        bool hiding, screenReady;

        void ActivateWindow()
        {
            if (hiding) return;
            if (win.WindowState==WindowState.Minimized) win.WindowState=WindowState.Normal;
            win.Activate();
        }

        // Preserve the current session independently of disk preferences. In
        // particular a temporary camera selection must not become a default.
        string Snapshot()
        {
            var rect=win.RestoreBounds;
            return TrayPanel.Pack(String.Join("|",index,rates[index],outputs[index],green,CameraOn,
                TrayPanel.Pack(selectedKey ?? ""),large,(int)rect.Left,(int)rect.Top,stage,animate,
                new string(motionOn.Select(v=>v ? '1' : '0').ToArray()),mouthLevel));
        }

        static IEnumerable<Rect> OtherWorkAreas()
        {
            // WPF stores the window in DIPs. Convert the desktop pixel coordinates
            // reported by WinForms with the same system DPI as the launcher.
            var primary=System.Windows.Forms.Screen.PrimaryScreen;
            if (primary==null) yield break;
            double sx=SystemParameters.PrimaryScreenWidth/primary.Bounds.Width;
            double sy=SystemParameters.PrimaryScreenHeight/primary.Bounds.Height;
            foreach (var screen in System.Windows.Forms.Screen.AllScreens)
            {
                if (screen.Primary) continue;
                var area=screen.WorkingArea;
                yield return new Rect(area.Left*sx,area.Top*sy,area.Width*sx,area.Height*sy);
            }
        }

        static Point RestoreOrigin(Rect desired,Rect main,IEnumerable<Rect> others)
        {
            // A monitor may have been unplugged or resized while the panel was
            // gone. Keep the whole title bar and the bottom controls reachable.
            if (main.Contains(desired) || others.Any(area=>area.Contains(desired))) return desired.TopLeft;
            return new Point(main.Left+(main.Width-desired.Width)/2,main.Top+(main.Height-desired.Height)/2);
        }

        void RestorePanel(string snapshot)
        {
            if (String.IsNullOrEmpty(snapshot)) return;
            string[] data=Encoding.UTF8.GetString(Convert.FromBase64String(snapshot)).Split('|');
            index=int.Parse(data[0]);
            rates[index]=int.Parse(data[1]);
            outputs[index]=int.Parse(data[2]);
            green=(GreenSize)Enum.Parse(typeof(GreenSize),data[3]);
            Get<CheckBox>("Camera").IsChecked=bool.Parse(data[4]);
            selectedKey=data[5].Length==0 ? null : Encoding.UTF8.GetString(Convert.FromBase64String(data[5]));
            ScanCameras();
            large=bool.Parse(data[6]);
            Resize();
            double x=int.Parse(data[7]), y=int.Parse(data[8]);
            var position=RestoreOrigin(new Rect(x,y,win.Width,win.Height),SystemParameters.WorkArea,OtherWorkAreas());
            win.WindowStartupLocation=WindowStartupLocation.Manual;
            win.Left=position.X; win.Top=position.Y;
            stage=int.Parse(data[9]);
            animate=bool.Parse(data[10]);
            ApplyBackdrop();
            for(int i=0;i<motionOn.Length;i++) motionOn[i]=data[11][i]=='1';
            mouthLevel=int.Parse(data[12]);
            Get<Slider>("Mouth").Value=mouthLevel;
            MouthLabel();
        }

        static Process Attach(string value)
        {
            int pid=int.Parse(value);
            if (pid==0) return null;
            try { return Process.GetProcessById(pid); }
            catch (ArgumentException) { return null; }
        }

        Process TrayTracker(string args)
        {
            // An incompatible native executable may already have exited by
            // the time we read its PID. Ask the owner about its replacement.
            string request=args==null ? "tracker" : "capture "+TrayPanel.Pack(args);
            for(int i=0;i<2;i++)
            {
                string[] info=tray.Request(request).Split(' ');
                if (info[0]=="0") return null;
                var source=Attach(info[0]);
                if (source!=null)
                {
                    // Retain the process handle through the exit notification.
                    try
                    {
                        if (source.Handle!=IntPtr.Zero && !source.HasExited)
                        {
                            captureKind=(CaptureKind)Enum.Parse(typeof(CaptureKind),info[1]);
                            return source;
                        }
                    }
                    catch (InvalidOperationException) { }
                    catch (System.ComponentModel.Win32Exception) { }
                    source.Dispose();
                }
                request="tracker";
            }
            return null;
        }

        void Connect()
        {
            tray=new TrayPanel(delegate(string message) {
                win.Dispatcher.BeginInvoke(new Action(delegate {
                    if (message=="show") ActivateWindow();
                    if (message=="close") { ActivateWindow(); win.Close(); }
                    if (message=="disconnected") Application.Current.Shutdown(1);
                }));
            });
            string[] data=tray.Request("state").Split(' ');
            RestorePanel(data[1]);
            player=Attach(data[0]);
            if (player!=null)
            {
                playerReady=true;
                WatchExit(player);
                tracker=TrayTracker(null);
                Get<CheckBox>("Camera").IsChecked=tracker!=null;
                if (tracker!=null)
                {
                    ListenToTracker(tracker);
                    CameraState("连接中");
                    Status("角色运行中 · 正在同步面捕状态…");
                }
                Busy(true);
                timer.Start();
                Tick();
            }
            UpdateSettings();
        }

        void MinimizeToTray()
        {
            // Let startup complete before detaching. The user can minimize
            // immediately after Start, before Unity has created its window.
            if (tray==null || hiding || stopping || releasing || (player!=null && !playerReady) ||
                win.WindowState!=WindowState.Minimized) return;
            tray.Request("hide "+Snapshot());
            hiding=true;
            timer.Stop();
            win.Dispatcher.BeginInvoke(new Action(win.Close));
        }

        internal static int RunWindow(bool reviewMode,WaitHandle wake,bool attached)
        {
            var app=new Application();
            var ui=new Program(reviewMode);
            if (attached)
            {
                ui.Connect();
                if (reviewMode) ui.win.ContentRendered+=delegate { ui.win.WindowState=WindowState.Minimized; };
            }
            else if (reviewMode) { ui.Review(); return 0; }
            if (wake==null) return app.Run(ui.win);
            var registration=ThreadPool.RegisterWaitForSingleObject(wake,delegate {
                ui.win.Dispatcher.BeginInvoke(new Action(ui.ActivateWindow));
            },null,-1,false);
            try { return app.Run(ui.win); }
            finally { registration.Unregister(null); }
        }
    }
}
