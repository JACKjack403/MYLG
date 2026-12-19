using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace OCLive
{
    // Keep the entry point and the session owner independent of PresentationFramework.
    // The same executable is a disposable WPF panel only when started by its owner.
    static class LauncherEntry
    {
        [STAThread]
        static int Main(string[] args)
        {
            return Run(args,@"Local\MYLGLauncher");
        }

        internal static int Run(string[] args,string instance)
        {
            bool review=Array.IndexOf(args,"--review")>=0;
            try
            {
                if (args.Length==1 && args[0]=="--panel") return PanelEntry.Start(false,null,true);
                bool first;
                string name=instance+(review?"Review":"");
                using (var wake=new EventWaitHandle(false,EventResetMode.AutoReset,name+"Show"))
                using (var mutex=new Mutex(true,name,out first))
                {
                    if (!first) { if (!review) wake.Set(); return 0; }
                    if (review || Array.IndexOf(args,"--no-tray")>=0 ||
                        Environment.GetEnvironmentVariable("MYLG_NO_TRAY")=="1")
                        return PanelEntry.Start(review,wake,false);
                    return TrayHost.Run(wake);
                }
            }
            catch (Exception e)
            {
                if (review) File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"launcher-review.log"),e.ToString());
                else MessageBox.Show(e.Message,"MYLG");
                return 1;
            }
        }
    }

    static class PanelEntry
    {
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        internal static int Start(bool review,WaitHandle wake,bool attached)
        {
            return Program.RunWindow(review,wake,attached);
        }
    }

    // Nothing that carries motion data goes through the panel. The tracker always
    // has the same two parent watches and stdin pipe, even while the panel is gone.
    sealed class TrayHost : IDisposable
    {
        readonly string root=AppDomain.CurrentDomain.BaseDirectory;
        sealed class DispatcherWindow : Control
        {
            public Action DisplayChanged;
            protected override void WndProc(ref Message message)
            {
                base.WndProc(ref message);
                // WM_DISPLAYCHANGE, WM_DPICHANGED
                if ((message.Msg==0x007e || message.Msg==0x02e0) && DisplayChanged!=null) DisplayChanged();
            }
        }
        readonly DispatcherWindow dispatcher=new DispatcherWindow();
        readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer();
        readonly NotifyIcon icon=new NotifyIcon();
        readonly ContextMenu menu=new ContextMenu();
        readonly SessionJob job=new SessionJob();
        readonly int pid=Process.GetCurrentProcess().Id;
        Process panel, player, tracker;
        CaptureKind captureKind;
        string trackerArgs;
        char lastMouth;
        GreenScreen window;
        MenuItem toggle;
        bool detaching, reopen, listening, releasing, exiting, pending, testing;
        string snapshot="", lastCal, lastInput, testPlayer, testCapture;
        DateTime closeStarted, inputAt;
        int result;

        TrayHost()
        {
            // The dispatcher is never shown. A real handle is needed for BeginInvoke.
            dispatcher.CreateControl();
            dispatcher.DisplayChanged=QueueWindowCheck;
            menu.MenuItems.Add("打开 MYLG",delegate { Open(); }).DefaultItem=true;
            toggle=menu.MenuItems.Add("显示绿幕",delegate { RefreshWindow(true); });
            menu.MenuItems.Add("-");
            menu.MenuItems.Add("退出 MYLG",delegate {
                if (panel!=null && !detaching) { Send("close"); return; }
                if (player==null || MessageBox.Show("退出将停止角色和面捕。要继续吗？","MYLG",
                    MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes)
                    Exit();
            });
            icon.Text="MYLG";
            icon.Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? SystemIcons.Application;
            icon.ContextMenu=menu;
            icon.MouseClick+=delegate(object sender,MouseEventArgs e) { if (e.Button==MouseButtons.Left) Open(); };
            icon.Visible=true;
            timer.Tick+=delegate { Poll(); };
            RefreshWindow(false);
        }

        public static int Run(WaitHandle wake)
        {
            using (var host=new TrayHost())
            {
                var registration=ThreadPool.RegisterWaitForSingleObject(wake,delegate { host.Post(host.Open); },null,-1,false);
                try
                {
                    host.Open();
                    Application.Run();
                    return host.result;
                }
                finally { registration.Unregister(null); }
            }
        }

        // Launch and minimize a review panel before starting the measured replay.
        // Only the panel loads WPF. No camera or user preferences are involved.
        internal static int Benchmark(string playerArgs,string captureArgs,WaitHandle done)
        {
            using (var host=new TrayHost())
            {
                host.testPlayer=playerArgs;
                host.testCapture=captureArgs;
                host.Open();
                host.testing=true;
                var registration=ThreadPool.RegisterWaitForSingleObject(done,delegate(object state,bool timeout){
                    host.Post(delegate { if (timeout) host.result=1; host.Exit(); });
                },null,75000,true);
                try { Application.Run(); return host.result; }
                finally { registration.Unregister(null); }
            }
        }

        void Post(Action action)
        {
            try { dispatcher.BeginInvoke(action); }
            catch (InvalidOperationException) { } // Already disposed during shutdown.
        }

        Process Launch(string path,string args,string folder,bool pipes)
        {
            var child=Process.Start(new ProcessStartInfo(path,args) {
                UseShellExecute=false,WorkingDirectory=folder,CreateNoWindow=pipes,
                RedirectStandardInput=pipes,RedirectStandardOutput=pipes
            });
            Own(child);
            return child;
        }

        void Own(Process child)
        {
            job.Add(child);
            child.Exited+=delegate { Post(Poll); };
            child.EnableRaisingEvents=true;
        }

        void Open()
        {
            if (testing || exiting) return;
            if (panel!=null)
            {
                if (detaching || panel.HasExited) reopen=true;
                else Send("show");
                return;
            }
            detaching=reopen=false;
            var ui=panel=Launch(Application.ExecutablePath,"--panel",root,true);
            ui.OutputDataReceived+=delegate(object sender,DataReceivedEventArgs e) {
                if (e.Data!=null) Post(delegate { if (ui==panel) Command(e.Data); });
            };
            ui.BeginOutputReadLine();
        }

        // Only the two inherited anonymous pipes are used. No public listener,
        // shared files or process discovery. Replies and events are ASCII lines.
        void Send(string line)
        {
            if (panel==null || panel.HasExited) return;
            try { panel.StandardInput.WriteLine(line); }
            catch (IOException) { }
            catch (InvalidOperationException) { }
        }

        static string Unpack(string value)
        {
            return Encoding.UTF8.GetString(Convert.FromBase64String(value));
        }

        void Command(string command)
        {
            string[] parts=command.Split(new[]{' '},2);
            string data=parts.Length==2 ? parts[1] : "";
            string reply="ok";
            try
            {
                // Honor the user's stop before considering a native retry.
                if (parts[0]!="release") CollectExited();
                switch (parts[0])
                {
                    case "state":
                        reply=(player==null ? 0 : player.Id)+" "+snapshot;
                        break;
                    case "play": reply=StartPlayer(Unpack(data)).ToString(); break;
                    case "capture": StartTracker(Unpack(data)); reply=TrackerInfo(); break;
                    case "tracker": reply=TrackerInfo(); break;
                    case "listen":
                        listening=tracker!=null && !releasing && data==tracker.Id.ToString();
                        if (listening)
                        {
                            Key('U'); // Request a fresh heartbeat and calibration snapshot on restore.
                            if (lastCal!=null) Send("@"+data+" "+lastCal);
                            if (lastInput!=null && (DateTime.UtcNow-inputAt).TotalSeconds<6)
                                Send("@"+data+" "+lastInput);
                        }
                        break;
                    case "key": if (data.Length!=1 || !Key(data[0])) reply="fail"; break;
                    case "release": ReleaseTracker(); break;
                    case "screen":
                        if (data=="toggle") RefreshWindow(true);
                        reply=window==null || !window.Ready ? "waiting" : window.Parked ? "parked" : "shown";
                        break;
                    case "hide":
                        snapshot=data;
                        detaching=true;
                        Silence();
                        break;
                    default: reply="fail"; break;
                }
            }
            catch (Exception e)
            {
                reply="fail "+Convert.ToBase64String(Encoding.UTF8.GetBytes(e.Message));
            }
            Send("="+reply);
        }

        int StartPlayer(string args)
        {
            if (player!=null || tracker!=null || exiting) throw new InvalidOperationException("请等待上次会话退出。");
            string dir=Path.Combine(root,@"Build\Windows");
            player=Launch(Path.Combine(dir,"MYLG.exe"),args,dir,false);
            window=new GreenScreen(player,QueueWindowCheck);
            RefreshWindow(false);
            return player.Id;
        }

        string TrackerInfo()
        {
            return (tracker==null || releasing ? 0 : tracker.Id)+" "+captureKind;
        }

        void StartTracker(string args)
        {
            if (player==null || tracker!=null || exiting) throw new InvalidOperationException("面捕正在切换。");
            trackerArgs=args+" --watch-pid "+player.Id+" --watch-pid "+pid+" --stop-on-eof";
            lastMouth='\0';
            LaunchTracker(false);
        }

        void LaunchTracker(bool retry)
        {
            var source=tracker=CaptureBackend.Start(root,trackerArgs,retry,out captureKind);
            Own(source);
            releasing=listening=false;
            lastCal=lastInput=null;
            source.OutputDataReceived+=delegate(object sender,DataReceivedEventArgs e) {
                if (e.Data!=null) Post(delegate {
                    if (source!=tracker || releasing || detaching || panel==null) return;
                    string line=e.Data;
                    if (line.StartsWith("CAL ",StringComparison.Ordinal)) lastCal=line;
                    else if (line.StartsWith("INPUT ",StringComparison.Ordinal)) { lastInput=line; inputAt=DateTime.UtcNow; }
                    else if (!line.StartsWith("PREVIEW ",StringComparison.Ordinal)) return;
                    if (listening) Send("@"+source.Id+" "+line);
                });
            };
            source.BeginOutputReadLine();
            // Native failure can restart the fallback after WPF has left.
            if (panel==null || detaching) Key('Q');
            if (retry && lastMouth!='\0') Key(lastMouth);
            RefreshWindow(false);
        }

        bool Key(char key)
        {
            if (tracker==null || releasing || tracker.HasExited) return false;
            try
            {
                tracker.StandardInput.BaseStream.WriteByte((byte)key);
                tracker.StandardInput.BaseStream.Flush();
                if (key>='0' && key<='8') lastMouth=key;
                return true;
            }
            catch (IOException) { return false; }
            catch (InvalidOperationException) { return false; }
        }

        void Silence()
        {
            listening=false;
            Key('H'); // Stop viewfinder, including after an unexpected panel exit.
            Key('N'); // Dismiss calibration as on an ordinary minimize.
            Key('Q'); // No status pipe traffic while there is no subscriber.
            lastCal=lastInput=null;
        }

        void ReleaseTracker()
        {
            if (tracker==null || releasing) return;
            releasing=true;
            listening=false;
            try { tracker.StandardInput.Close(); }
            catch (IOException) { }
        }

        void QueueWindowCheck()
        {
            if (pending || exiting) return;
            pending=true;
            Post(delegate { pending=false; if (player!=null && !player.HasExited) RefreshWindow(false); });
        }

        void RefreshWindow(bool change)
        {
            if (window!=null && !player.HasExited && !exiting) window.Update(change);
            toggle.Enabled=window!=null && window.Ready && !exiting;
            toggle.Text=window==null || window.Parked ? "显示绿幕" : "收起绿幕";
            icon.Text=player==null ? "MYLG" : tracker==null || releasing ? "MYLG · 角色运行中" :
                "MYLG · 角色和面捕运行中 · "+CaptureBackend.Label(captureKind);
            // Child exit, minimize, moves and display changes already arrive as
            // events. Keep a bounded shutdown retry and a fallback for failed hooks.
            bool needsWindow=window!=null && (!window.Ready || !window.Watching);
            timer.Interval=exiting ? 250 : window!=null && !window.Ready ? 60 : 350;
            timer.Enabled=exiting || needsWindow;
        }

        void CollectExited()
        {
            if (player!=null && player.HasExited)
            {
                ReleaseTracker();
                window.Dispose(); window=null;
                player.Dispose(); player=null;
                if (!exiting && panel==null && !testing)
                    icon.ShowBalloonTip(3000,"MYLG","角色已退出。点击托盘图标返回启动器。",ToolTipIcon.Info);
            }
            if (tracker!=null && tracker.HasExited)
            {
                bool unexpected=!releasing && !exiting && player!=null && !player.HasExited;
                bool retry=unexpected && CaptureBackend.Retry(captureKind,tracker);
                tracker.Dispose(); tracker=null;
                releasing=listening=false;
                // Only the owner retries, even with the WPF panel open. The
                // panel re-attaches using 'tracker' when its old PID exits.
                if (retry)
                {
                    try { LaunchTracker(true); return; }
                    catch (System.ComponentModel.Win32Exception) { }
                    catch (IOException) { }
                }
                if (unexpected && panel==null && !testing)
                    icon.ShowBalloonTip(3000,"MYLG","面捕已断开，点击托盘图标检查摄像头。",ToolTipIcon.Warning);
            }
        }

        void Poll()
        {
            CollectExited();
            if (panel!=null && panel.HasExited)
            {
                bool failed=panel.ExitCode!=0;
                panel.Dispose(); panel=null;
                if (testing && detaching && !failed && !exiting)
                {
                    StartPlayer(testPlayer);
                    StartTracker(testCapture);
                }
                if (!detaching) Silence();
                if (reopen) Open();
                else if (!detaching && (!failed || player==null)) { result=failed ? 1 : 0; Exit(); return; }
                else if (failed && !exiting)
                    icon.ShowBalloonTip(3000,"MYLG","角色仍在运行，点击托盘图标重新打开启动器。",ToolTipIcon.Warning);
            }
            if (testing && panel==null && !exiting && (player==null || tracker==null)) { result=1; Exit(); return; }
            if (exiting)
            {
                if (player==null && tracker==null && panel==null) { Application.ExitThread(); return; }
                if (player!=null)
                {
                    try { player.Refresh(); player.CloseMainWindow(); }
                    catch (InvalidOperationException) { }
                }
                if ((DateTime.UtcNow-closeStarted).TotalSeconds>8)
                {
                    // The job owns only this session's children. The user already
                    // confirmed exit. A hung driver must not leave an orphan.
                    result=1; Application.ExitThread(); return;
                }
            }
            RefreshWindow(false);
        }

        void Exit()
        {
            if (exiting) return;
            exiting=true;
            closeStarted=DateTime.UtcNow;
            ReleaseTracker();
            Poll();
        }

        public void Dispose()
        {
            timer.Dispose();
            icon.Visible=false;
            icon.Dispose();
            menu.Dispose();
            if (window!=null) window.Dispose();
            ReleaseTracker();
            job.Dispose();
            foreach (var child in new[]{tracker,player,panel}) if (child!=null) child.Dispose();
            dispatcher.Dispose();
        }
    }

    // Child handles are attached immediately after creation. If the session
    // owner crashes, Windows closes its private job and releases the camera.
    sealed class SessionJob : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        struct Limits
        {
            public long processTime, jobTime;
            public uint flags;
            public UIntPtr minWorkingSet,maxWorkingSet;
            public uint activeProcesses;
            public UIntPtr affinity;
            public uint priority,scheduling;
            public ulong reads,writes,other,readBytes,writeBytes,otherBytes;
            public UIntPtr processMemory,jobMemory,peakProcess,peakJob;
        }
        [DllImport("kernel32.dll")] static extern IntPtr CreateJobObject(IntPtr attributes,string name);
        [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(IntPtr job,int kind,ref Limits info,uint size);
        [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(IntPtr job,IntPtr process);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
        IntPtr handle=CreateJobObject(IntPtr.Zero,null);
        public SessionJob()
        {
            var limits=new Limits {flags=0x2000}; // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
            if (handle!=IntPtr.Zero && !SetInformationJobObject(handle,9,ref limits,(uint)Marshal.SizeOf(typeof(Limits))))
                Dispose();
        }
        public void Add(Process child)
        {
            // Restricted desktops may prohibit nested jobs. The ordinary EOF
            // and process-handle watches remain active in either case.
            if (handle!=IntPtr.Zero) AssignProcessToJobObject(handle,child.Handle);
        }
        public void Dispose() { if (handle!=IntPtr.Zero) CloseHandle(handle); handle=IntPtr.Zero; }
    }
}
