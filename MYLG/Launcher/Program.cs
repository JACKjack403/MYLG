using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using FilePath = System.IO.Path;

[assembly: AssemblyTitle("MYLG Launcher")]
[assembly: AssemblyProduct("MYLG")]
[assembly: AssemblyVersion("1.4.8.0")]
[assembly: AssemblyDescription("Make You Live Again")]

namespace OCLive
{
    sealed partial class Program
    {
        readonly string root = FilePath.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
        // Keep the established settings location so MYLG can reuse device profiles.
        readonly string settings = FilePath.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"OC Live","Launcher.ini");
        readonly Window win = (Window)XamlReader.Parse(Resource("ui"));
        readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        readonly int[] rates = PerformanceMode.All.Select(m=>m.CaptureRates[0]).ToArray();
        readonly int[] outputs = PerformanceMode.All.Select(m=>m.OutputRates[0]).ToArray();
        int legacyEcoRate=15, classicIndex=1;
        readonly string[] motionNames = {"上层头发物理","呼吸","自动待机","眼球追踪","五口型","眉毛追踪","微表情","眼睛光效与缩瞳","刘海投影","头发微风","探身与肩颈","衣物惯性"};
        readonly string[] motionFlags = {"upper-hair","breath","idle","gaze","visemes","brows","micro","eyes","fringe-shadow","wind","lean","cloth"};
        readonly bool[] motionOn = {true,true,true,true,true,true,true,true,true,true,true,true};
        string MotionPath { get { return FilePath.ChangeExtension(settings,"motion"); } }
        int index=1;
        enum GreenSize { Standard, Narrow, Tight }
        GreenSize green;
        string selectedKey;
        List<CameraDevice> cameras;
        CameraDevice camera;
        PerformanceMode Mode { get { return PerformanceMode.All[index]; } }
        static readonly int extremeIndex=Array.IndexOf(PerformanceMode.All,PerformanceMode.Extreme);
        bool Extreme { get { return Mode==PerformanceMode.Extreme; } }
        bool UseNarrow { get { return !Extreme && green==GreenSize.Narrow; } }
        bool UseTight { get { return !Extreme && green==GreenSize.Tight; } }
        int GreenWidth(GreenSize size) { return size==GreenSize.Tight ? Mode.PortraitWidth : Mode.WindowWidth(size==GreenSize.Narrow); }
        string CollectionName { get { return ObsScene.Collection(UseNarrow,Extreme,UseTight); } }
        Process player, tracker;
        CaptureKind captureKind;
        GreenScreen greenScreen;
        bool stopping, closeAfterStop, playerReady, releasing, windowCheckQueued;
        DateTime started;
        TrackerInbox inbox;
        bool CameraOn { get { return Get<CheckBox>("Camera").IsChecked==true; } }
        readonly bool review;

        public static string Resource(string name)
        {
            using (var reader = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream(name)))
                return reader.ReadToEnd();
        }
        T Get<T>(string name) where T : FrameworkElement { return (T)win.FindName(name); }
        Button Button(string name) { return Get<Button>(name); }
        void Text(string name,string value)
        {
            var element=Get<TextBlock>(name);
            if (element.Text!=value) element.Text=value;
        }
        void Status(string value,bool error=false)
        {
            var text=Get<TextBlock>("Status");
            if (text.Text!=value) { text.Text=value; text.ToolTip=value; }
            Get<System.Windows.Shapes.Ellipse>("Dot").Fill=error ? Brushes.LightSalmon : Paint("Mint");
            Get<Border>("Notice").Visibility=error || player!=null || value!="" ? Visibility.Visible : Visibility.Collapsed;
        }

        void Save()
        {
            if (review) return;
            try { WritePreferences(settings); }
            catch (IOException) { Status("无法保存配置，本次设置仍有效",true); }
            catch (UnauthorizedAccessException) { Status("配置目录不可写",true); }
        }

        // Keep all three legacy files readable by older launchers. In particular
        // the saved green size always belongs to the previous full-portrait mode.
        void WritePreferences(string path)
        {
            Directory.CreateDirectory(FilePath.GetDirectoryName(path));
            if (!Extreme) classicIndex=index;
            if (rates[2]<=20) legacyEcoRate=rates[2];
            File.WriteAllText(path,String.Join(",",classicIndex,selectedKey==null ? "" :
                Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(selectedKey)),rates[0],legacyEcoRate));
            File.WriteAllText(FilePath.ChangeExtension(path,"fps"),FrameSettings());
            string source=FilePath.ChangeExtension(path,"source14");
            if (!Extreme && (green!=GreenSize.Standard || File.Exists(source)))
                File.WriteAllText(source,green.ToString().ToLowerInvariant());
            string extra=FilePath.ChangeExtension(path,"extreme141");
            if (Extreme || File.Exists(extra))
                File.WriteAllText(extra,String.Join(",",Extreme ? "extreme" : "classic",rates[extremeIndex],outputs[extremeIndex]));
        }

        void Restore()
        {
            if (review || !File.Exists(settings)) return;
            try { ReadPreferences(settings); }
            catch (FormatException) { }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        void ReadPreferences(string path)
        {
            var values=File.ReadAllText(path).Split(',');
            int n;
            if (values.Length!=4) return;
            if (int.TryParse(values[0],out n) && n>=0 && n<3) classicIndex=index=n;
            // Old numeric camera choices did not identify the physical device.
            if (values[1].Length>3)
                selectedKey=System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(values[1]));
            if (values[2]=="60") rates[0]=60;
            if (values[3]=="20") legacyEcoRate=rates[2]=20;
            string frames=FilePath.ChangeExtension(path,"fps");
            if (File.Exists(frames)) RestoreFrames(File.ReadAllText(frames));
            string source=FilePath.ChangeExtension(path,"source14");
            string size=File.Exists(source) ? File.ReadAllText(source) : "";
            green=size=="tight" ? GreenSize.Tight : size=="narrow" ? GreenSize.Narrow : GreenSize.Standard;
            string extra=FilePath.ChangeExtension(path,"extreme141");
            if (!File.Exists(extra)) return;
            var fields=File.ReadAllText(extra).Split(',');
            int rate,output;
            if (fields.Length!=3 || (fields[0]!="extreme" && fields[0]!="classic") ||
                !int.TryParse(fields[1],out rate) || !PerformanceMode.Extreme.CaptureRates.Contains(rate) ||
                !int.TryParse(fields[2],out output) || !PerformanceMode.Extreme.OutputRates.Contains(output)) return;
            rates[extremeIndex]=rate;
            outputs[extremeIndex]=output;
            if (fields[0]=="extreme") index=extremeIndex;
        }

        string FrameSettings()
        {
            return String.Join(",",rates[1],outputs[1],rates[2],outputs[2]);
        }

        void RestoreFrames(string saved)
        {
            var values=saved.Split(',');
            if (values.Length!=4) return;
            for (int i=1;i<=values.Length/2;i++)
            {
                var mode=PerformanceMode.All[i];
                int value;
                if (int.TryParse(values[2*i-2],out value) && mode.CaptureRates.Contains(value)) rates[i]=value;
                if (int.TryParse(values[2*i-1],out value) && mode.OutputRates.Contains(value)) outputs[i]=value;
            }
        }

        void ScanCameras()
        {
            try { cameras=CameraDevice.List(); }
            catch (System.Runtime.InteropServices.COMException) { cameras=new List<CameraDevice>(); }
            if (selectedKey==null)
            {
                var preferred=cameras.FirstOrDefault(c=>!c.Virtual && !c.Infrared) ?? cameras.FirstOrDefault();
                if (preferred!=null) selectedKey=preferred.Key;
            }
            camera=cameras.FirstOrDefault(c=>c.Key==selectedKey);
            string label=camera==null ? "请选择摄像头" : camera.Label;
            SelectProfile();
            Button("Device").ToolTip=camera==null ? "点击刷新设备列表" : label+" · 点击更换设备";
        }

        void UpdateSettings()
        {
            UpdateCameraControls();
            if (player==null)
            {
                if (camera==null && !review) Status("未连接摄像头，可在面捕菜单中刷新设备",true);
                else if (Extreme) Status("请在 OBS 选择「MYLG 极限」");
                else if (camera!=null && camera.Virtual) Status("请确认虚拟摄像头正在输出人脸画面");
                else Status("");
            }
            else if (!CameraOn && tracker==null) Status("角色运行中 · 面捕已关闭");
        }

        void UpdateCameraControls()
        {
            UpdateCalibration();
            Get<CheckBox>("Camera").IsEnabled=!releasing && !stopping;
            Button("Device").IsEnabled=!stopping && tracker==null;
            Button("Preview").Visibility=tracker!=null && !releasing ? Visibility.Visible : Visibility.Collapsed;
            RefreshStage();
        }

        void ShowObs()
        {
            string folder=review ? FilePath.Combine(root,"diagnostics","v143","test-obs") :
                FilePath.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"obs-studio");
            try
            {
                bool added=ObsScene.Install(folder,UseNarrow,Extreme,UseTight);
                string name=CollectionName;
                string message = added ? "已添加独立场景集合「"+name+"」，包含角色窗口采集和绿幕抠像。" :
                    "已有「"+name+"」场景集合，已保留你的设置。";
                if (review) { Status(message); return; }
                if (Process.GetProcessesByName("obs64").Length!=0)
                    message+="\n\n请在本次使用结束后重新打开 OBS，让它读取场景。";
                message+="\n\n在 OBS 的「场景集合」中选择「"+name+"」。游戏画面可以放在角色下方。";
                if (Extreme) message+="\n\n极限模式使用固定头颈特写，请保持四边裁切为 0。切回其他模式后请选择对应的原场景集合。";
                else if (UseNarrow || UseTight) message+="\n\n请保持左右裁切为 0。切回标准绿幕后请使用原场景集合。";
                MessageBox.Show(win,message,"导入 OBS",MessageBoxButton.OK,MessageBoxImage.Information);
            }
            catch (Exception e) { if(review) throw; MessageBox.Show(win,e.Message,"无法导入 OBS"); }
        }

        void Busy(bool running)
        {
            if (open!="Cal") HidePanel();
            if (greenScreen!=null) greenScreen.Dispose();
            greenScreen=running && tray==null ? new GreenScreen(player,QueueWindowCheck) : null;
            screenReady=false;
            Button("GreenScreen").Visibility=Visibility.Collapsed;
            Button("Start").IsEnabled=true;
            UpdateCameraControls();
        }
        static bool Running(Process p) { return p!=null && !p.HasExited; }
        void WatchExit(Process process)
        {
            process.Exited+=delegate {
                win.Dispatcher.BeginInvoke(new Action(delegate {
                    if (process==player || process==tracker) Tick();
                }));
            };
            process.EnableRaisingEvents=true;
        }
        string PlayerArgs()
        {
            string args="--mode "+Mode.Id+" --output-fps "+outputs[index]+" -screen-fullscreen 0 -screen-width "+GreenWidth(green)+" -screen-height "+Mode.Height+" --capture-feedback"+(UseTight ? " --tight" : UseNarrow ? " --narrow" : "");
            // This small portrait scene fits on a single graphics thread. Keep
            // Unity's automatic device selection available for driver issues.
            if (Environment.GetEnvironmentVariable("MYLG_ORIGINAL_RENDER")=="1")
                args+=" --original-render";
            else
                args+=" -force-d3d11 -force-gfx-st -job-worker-count 1";
            for (int i=0;i<motionOn.Length;i++) if (!motionOn[i]) args+=" --no-"+motionFlags[i];
            return args;
        }
        string CaptureArgs()
        {
            // Automated launcher tests must never open a physical camera.
            string source=review ? "Tools\\test_capture.py 39540 40" : "Tools\\capture.py --camera "+camera.Index;
            string watches=tray!=null ? "" : " --watch-pid "+player.Id+" --watch-pid "+Process.GetCurrentProcess().Id+" --stop-on-eof";
            return "-u "+source+" --hz "+rates[index]+watches+(motionOn[4] || motionOn[5] || motionOn[6] || motionOn[10]
                        ? (motionOn[3] ? " --studio" : " --studio --no-gaze") : (motionOn[3] ? "" : " --legacy"))+
                   " --mouth-level "+mouthLevel+" --profile \""+profilePath+"\"";
        }

        void Start()
        {
            string exe=FilePath.Combine(root,@"Build\Windows\MYLG.exe");
            if (!File.Exists(exe)) { Status("未找到 Build\\Windows\\MYLG.exe",true); return; }
            if (Process.GetProcessesByName("MYLG").Length>0 || Process.GetProcessesByName("OC Live").Length>0) { Status("已有角色窗口，请先关闭后再启动",true); return; }
            try
            {
                using(var socket=new UdpClient(new IPEndPoint(IPAddress.Loopback,39540))) { }
            }
            catch (SocketException) { Status("本机面捕端口 39540 已被占用",true); return; }
            StartPlayer(exe);
        }

        void StartPlayer(string exe)
        {
            try
            {
                player=tray!=null ? tray.Launch("play",PlayerArgs()) : Process.Start(new ProcessStartInfo(exe,PlayerArgs()) {
                    UseShellExecute=false,WorkingDirectory=FilePath.GetDirectoryName(exe) });
            }
            catch (Exception e) { Status(e.Message,true); return; }
            started=DateTime.UtcNow;
            stopping=releasing=playerReady=false;
            Busy(true);
            WatchExit(player);
            Status("正在启动"+Mode.Label+"…");
            timer.Interval=TimeSpan.FromMilliseconds(60);
            timer.Start();
        }

        bool previewOpen;
        void Preview(bool show)
        {
            if (show && (!Running(tracker) || releasing || stopping)) return;
            if (previewOpen==show) return;
            if (Running(tracker) && !releasing)
            {
                try
                {
                    if (!CalibrationCommand(show ? 'P' : 'H')) show=false;
                }
                catch (IOException) { show=false; }
                catch (ObjectDisposedException) { show=false; }
            }
            previewOpen=show;
            ConfigureInbox();
            Get<Image>("CameraImage").Source=null;
            Get<Border>("Viewfinder").Visibility=show ? Visibility.Visible : Visibility.Collapsed;
            SyncAnimation();
            Text("PreviewText",show ? "关闭取景" : "查看取景");
            AutomationProperties.SetName(Button("Preview"),Get<TextBlock>("PreviewText").Text);
        }

        void DrawPreview(object sender, string line)
        {
            if (!previewOpen || sender!=tracker || releasing || stopping) return;
            using (var bytes=new MemoryStream(Convert.FromBase64String(line.Substring(8))))
            {
                var image=new BitmapImage();
                image.BeginInit();
                image.CacheOption=BitmapCacheOption.OnLoad;
                image.StreamSource=bytes;
                image.EndInit();
                image.Freeze();
                Get<Image>("CameraImage").Source=image;
            }
        }

        void ConfigureInbox()
        {
            if (inbox!=null) inbox.Configure(win.WindowState==WindowState.Minimized,calOpen,previewOpen);
        }

        // The classic taskbar mode keeps WPF alive while minimized. It can
        // release its subscription too. Tray sessions do this in TrayHost.
        bool reportsPaused;
        void SyncDirectSubscription()
        {
            if (tray!=null || inbox==null || stopping || releasing) return;
            bool pause=win.WindowState==WindowState.Minimized;
            if (reportsPaused==pause) return;
            if (!pause) inbox.RequestSnapshot();
            if (CalibrationCommand(pause ? 'Q' : 'U')) reportsPaused=pause;
        }

        void ReadReports(Process source)
        {
            if (source!=tracker || stopping || releasing || inbox==null) return;
            string cal, input, frame;
            if (!inbox.Drain(out cal,out input,out frame)) return;
            if (cal!=null) CalibrationReport(source,cal);
            if (frame!=null) DrawPreview(source,frame);
            if (input==null || inbox.UntilTimeout<=TimeSpan.Zero) return;
            var parts=input.Split(' ');
            if (parts.Length!=3) return;
            bool face=parts[2]=="1";
            CameraState(face ? "跟踪中" : "寻找人脸");
            bool missing=face && !receiving;
            Status(CaptureBackend.Label(captureKind)+" · "+(!face ? "未检测到人脸，请点「查看取景」调整位置" :
                   missing ? "已检测到人脸 · 等待角色接收" :
                   "面捕中 · "+parts[1]+" Hz · "+(hasProfile ? "已应用校准" : Mode.Label)), !face || missing);
        }

        void ListenToTracker(Process source)
        {
            var reports=inbox=new TrackerInbox(delegate {
                win.Dispatcher.BeginInvoke(new Action(()=>ReadReports(source)));
            });
            ConfigureInbox();
            if (tray!=null) tray.Listen(source.Id,reports);
            else
            {
                source.OutputDataReceived += (sender,e) => reports.Receive(e.Data);
                source.BeginOutputReadLine();
                reportsPaused=false;
                SyncDirectSubscription();
            }
            WatchExit(source);
        }

        void LaunchTracker()
        {
            ScanCameras();
            if (camera==null && !review)
            {
                Get<CheckBox>("Camera").IsChecked=false;
                UpdateSettings();
                Status("原摄像头未连接，请重新选择设备",true);
                return;
            }
            try
            {
                string args=CaptureArgs();
                tracker=tray!=null ? TrayTracker(args) : CaptureBackend.Start(root,args,false,out captureKind);
                if (tracker==null) throw new IOException("面捕进程已退出");
                ListenToTracker(tracker);
                if (calOpen) CalibrationCommand(calPending ? 'C' : 'M');
                UpdateCameraControls();
                CameraState("连接中");
                Status("角色运行中 · 正在连接摄像头…");
            }
            catch (Exception)
            {
                Get<CheckBox>("Camera").IsChecked=false;
                ReleaseTracker();
                Status("面捕启动失败，请检查 Tools 和 .venv 是否完整",true);
            }
        }

        bool RestoreCapture()
        {
            // The tray owns its child even if no WPF panel is open. Only
            // --no-tray launches the backup directly from this dispatcher.
            var previous=tracker;
            try
            {
                var next=tray!=null ? TrayTracker(null) :
                    CaptureBackend.Retry(captureKind,previous) ? CaptureBackend.Start(root,CaptureArgs(),true,out captureKind) : null;
                if (next==null) return false;
                previous.Dispose();
                tracker=next;
                bool startGuide=calPending;
                EndCalibration();
                calPending=startGuide;
                ListenToTracker(tracker);
                if (calOpen) CalibrationCommand(calPending ? 'C' : 'M');
                if (previewOpen) CalibrationCommand('P');
                UpdateCameraControls();
                CameraState("连接中");
                Status("正在使用 Python 重新连接摄像头…");
                return true;
            }
            catch (System.ComponentModel.Win32Exception) { }
            catch (IOException) { }
            catch (InvalidOperationException) { }
            return false;
        }

        void ReleaseTracker()
        {
            EndCalibration();
            Preview(false);
            inbox=null;
            if (tracker!=null && !releasing)
            {
                releasing=true;
                try
                {
                    if (tray!=null) tray.Request("release");
                    else tracker.StandardInput.Close();
                }
                catch (IOException) { }
                Status("正在关闭面捕…");
            }
            UpdateCameraControls();
        }

        void ToggleCamera()
        {
            UpdateSettings();
            if (!playerReady || stopping || !Running(player)) return;
            if (CameraOn && tracker==null) LaunchTracker();
            else if (!CameraOn) ReleaseTracker();
        }

        void UpdateGreenScreen(bool toggle)
        {
            if ((tray==null && greenScreen==null) || stopping || (toggle && !Running(player))) return;
            var button=Button("GreenScreen");
            bool parked,success;
            if (tray!=null)
            {
                string state=tray.Request(toggle ? "screen toggle" : "screen");
                screenReady=success=state=="parked" || state=="shown";
                parked=state=="parked";
            }
            else
            {
                success=greenScreen.Update(toggle);
                screenReady=greenScreen.Ready;
                parked=greenScreen.Parked;
            }
            if (toggle && !success) Status("暂时无法移动绿幕窗口，请稍后重试",true);
            string title=parked ? "显示绿幕" : "收起绿幕";
            if (screenReady && button.Visibility==Visibility.Visible && title.Equals(button.Content)) return;
            button.Visibility=screenReady ? Visibility.Visible : Visibility.Collapsed;
            button.Content=title;
            button.ToolTip=parked ? "绿幕正在后台运行，点击查看角色窗口" : "将绿幕放到后台，保持 OBS 窗口采集";
        }

        void QueueWindowCheck()
        {
            // WinEvent callbacks run on this dispatcher's thread. Coalesce the
            // location events from one move, including our own SetWindowPos.
            if (windowCheckQueued || !playerReady || stopping) return;
            windowCheckQueued=true;
            win.Dispatcher.BeginInvoke(new Action(delegate {
                windowCheckQueued=false;
                if (playerReady && Running(player)) UpdateGreenScreen(false);
            }));
        }

        IntPtr WindowMessage(IntPtr w, int message, IntPtr a, IntPtr b, ref bool handled)
        {
            const int DisplayChange=0x007E, SettingChange=0x001A, DpiChange=0x02E0;
            if (message==DisplayChange || message==SettingChange || message==DpiChange) QueueWindowCheck();
            return IntPtr.Zero;
        }

        void ScheduleWatchdog()
        {
            // On the direct path window events and process exits continue
            // to work even with no panel heartbeat or dispatcher timer.
            if (tray==null && greenScreen.Watching && greenScreen.Ready &&
                win.WindowState==WindowState.Minimized)
            {
                timer.Stop();
                return;
            }
            // Keep fast polling only if system hooks were unavailable. A late
            // capture heartbeat also shortens the next check to its deadline.
            TimeSpan next=TimeSpan.FromMilliseconds(tray!=null || greenScreen.Watching ? 3000 : 350);
            if (inbox!=null && !releasing && win.WindowState!=WindowState.Minimized)
            {
                TimeSpan remaining=inbox.UntilTimeout;
                if (remaining<=TimeSpan.Zero)
                {
                    CameraState("无画面");
                    Status("摄像头未返回画面，请关闭面捕后重试",true);
                }
                else if (remaining<next) next=TimeSpan.FromMilliseconds(Math.Max(10,remaining.TotalMilliseconds));
            }
            if (timer.Interval!=next) timer.Interval=next;
            if (!timer.IsEnabled) timer.Start();
        }

        void Tick()
        {
            if (hiding) return;
            if (!Running(player))
            {
                if (player==null) return;
                Preview(false);
                if (Running(tracker))
                {
                    if (!releasing) ReleaseTracker();
                    return;
                }
                timer.Stop();
                stopping=releasing=playerReady=false;
                bool crash=player.ExitCode!=0;
                EndCalibration();
                inbox=null;
                if (tracker!=null) { tracker.Dispose(); tracker=null; }
                player.Dispose(); player=null;
                Busy(false);
                UpdateSettings();
                if (crash) Status("角色异常退出，请检查 Unity 日志",true);
                if (closeAfterStop) win.Close();
                else MinimizeToTray();
                return;
            }
            if (stopping)
            {
                // The tracker exit callback may arrive while Unity is already
                // processing a previous close request. Its own exit callback
                // (or the next watchdog tick) will finish session cleanup.
                try { player.Refresh(); player.CloseMainWindow(); }
                catch (InvalidOperationException)
                {
                    if (!player.HasExited) throw;
                    return;
                }
                if ((DateTime.UtcNow-started).TotalSeconds>8)
                {
                    stopping=closeAfterStop=false; Button("Start").IsEnabled=true;
                    UpdateCameraControls();
                    Status("角色仍在运行，请关闭角色窗口",true);
                }
                return;
            }
            UpdateGreenScreen(false);
            if (!playerReady && screenReady)
            {
                playerReady=true;
                ToggleCamera();
            }
            if (tracker!=null && tracker.HasExited)
            {
                if (!releasing && CameraOn && captureKind==CaptureKind.Native && RestoreCapture())
                {
                    ScheduleWatchdog();
                    MinimizeToTray();
                    return;
                }
                EndCalibration();
                Preview(false);
                bool unexpected=!releasing;
                inbox=null;
                tracker.Dispose(); tracker=null;
                releasing=false;
                Get<CheckBox>("Camera").IsChecked=false;
                UpdateSettings();
                if (unexpected)
                {
                    CameraState("连接失败");
                    Status(camera!=null && camera.Virtual ? "虚拟摄像头无信号，请切换实体摄像头" :
                        "未能读取摄像头，请检查占用或隐私权限",true);
                }
            }
            if (playerReady) ScheduleWatchdog();
            MinimizeToTray();
        }

        void Stop()
        {
            stopping=true;
            timer.Interval=TimeSpan.FromMilliseconds(350);
            timer.Start();
            ReleaseTracker();
            started=DateTime.UtcNow;
            Button("Start").IsEnabled=false;
            Status("正在停止角色和面捕…");
            Tick();
        }

        Program(bool reviewMode)
        {
            review=reviewMode;
            Restore();
            if (!review && File.Exists(MotionPath))
            {
                try
                {
                    var disabled=File.ReadAllLines(MotionPath);
                    for (int i=0;i<motionOn.Length;i++) motionOn[i]=!disabled.Contains(motionFlags[i]);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            ScanCameras();
            InitCalibration();
            InitStage();
            Button("GreenScreen").Click += delegate { UpdateGreenScreen(true); };
            Button("Preview").Click += delegate { Preview(!previewOpen); };
            Button("HidePreview").Click += delegate { Preview(false); };
            win.SourceInitialized+=delegate {
                HwndSource.FromHwnd(new WindowInteropHelper(win).Handle).AddHook(WindowMessage);
            };
            win.StateChanged += delegate {
                ConfigureInbox();
                if (win.WindowState==WindowState.Minimized) {
                    Preview(false);
                    HidePanel();
                    SyncDirectSubscription();
                    if (tray==null && playerReady && !stopping) ScheduleWatchdog();
                    Get<Image>("Scene").Source=null;
                    MinimizeToTray();
                }
                else {
                    ApplyBackdrop();
                    SyncDirectSubscription();
                    if (playerReady && !stopping) ScheduleWatchdog();
                }
                SyncAnimation();
            };
            Get<CheckBox>("Camera").Click += delegate { ToggleCamera(); };
            Button("Start").Click += delegate {
                HidePanel();
                if (player==null) Start(); else Stop();
            };
            timer.Tick += delegate { Tick(); };
            win.Closing += (sender,e) => {
                if (player==null || hiding) return;
                e.Cancel=true;
                if (stopping || MessageBox.Show(win,"关闭启动器将停止角色和面捕。要继续吗？","MYLG",
                    MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes) return;
                if (player==null) { e.Cancel=false; return; }
                closeAfterStop=true;
                win.Dispatcher.BeginInvoke(new Action(Stop));
            };
            UpdateSettings();
        }

        void ReviewFrames()
        {
            string defaults=FrameSettings();
            int original=index;
            int fineRate=rates[0], extremeRate=rates[extremeIndex], extremeOutput=outputs[extremeIndex];
            var source=green;
            for(index=0;index<PerformanceMode.All.Length;index++)
            {
                foreach(GreenSize size in Enum.GetValues(typeof(GreenSize)))
                {
                    green=size;
                    var tokens=PlayerArgs().Split(' ');
                    if (Mode.WindowWidth(tokens)!=GreenWidth(size) ||
                        tokens[Array.IndexOf(tokens,"-screen-width")+1]!=GreenWidth(size).ToString() ||
                        tokens[Array.IndexOf(tokens,"-screen-height")+1]!=Mode.Height.ToString() ||
                        tokens.Contains("--narrow")!=UseNarrow || tokens.Contains("--tight")!=UseTight)
                        throw new InvalidOperationException("Incorrect OBS width");
                }
            }
            green=source;
            using (var stub=Process.GetCurrentProcess())
            {
                player=stub; // CaptureArgs only needs the process ID. No camera is opened.
                for (index=0;index<PerformanceMode.All.Length;index++)
                {
                    foreach (int capture in Mode.CaptureRates)
                    foreach (int output in Mode.OutputRates)
                    {
                        rates[index]=capture;
                        outputs[index]=output;
                        var args=PlayerArgs().Split(' ');
                        if (PerformanceMode.FromArgs(args)!=Mode || Mode.OutputFps(args)!=output ||
                            !CaptureArgs().Contains(" --hz "+capture+" "))
                            throw new InvalidOperationException("Incorrect capture or output rate");
                    }
                }
                player=null;
            }
            RestoreFrames("30,60,60,30");
            RestoreFrames("bad,15,0,120");
            if (FrameSettings()!="30,60,60,30") throw new InvalidOperationException("Frame rate settings");
            RestoreFrames(defaults);
            rates[0]=fineRate;
            rates[extremeIndex]=extremeRate;
            outputs[extremeIndex]=extremeOutput;
            index=original;
            UpdateSettings();
        }

        static void ReviewInbox()
        {
            int posts=0;
            var reports=new TrackerInbox(delegate { posts++; });
            const string level="CAL loaded 1 1 1 -1 0 0 0 0 0 0 0 ";
            string cal, input, frame;
            reports.Receive("INPUT 30 1");
            reports.Receive(level+"20");
            if (posts!=1 || !reports.Drain(out cal,out input,out frame) || cal!=level+"20" || input!="INPUT 30 1")
                throw new InvalidOperationException("Missing capture status");
            reports.Receive("INPUT 30 1");
            reports.Receive(level+"21");
            reports.Receive("PREVIEW closed");
            if (posts!=1) throw new InvalidOperationException("Redundant capture status");
            reports.Configure(true,false,false);
            reports.Receive("INPUT 30 0");
            reports.Receive("INPUT 60 1");
            if (posts!=1) throw new InvalidOperationException("Minimized status refresh");
            reports.Configure(false,true,true);
            reports.Receive(level+"22");
            reports.Receive("PREVIEW old");
            reports.Receive("PREVIEW new");
            if (posts!=2 || !reports.Drain(out cal,out input,out frame) || cal!=level+"22" ||
                input!="INPUT 60 1" || frame!="PREVIEW new")
                throw new InvalidOperationException("Restored status or live preview");
            reports.Receive(level+"23");
            reports.Receive("PREVIEW closing");
            reports.Configure(false,true,false);
            if (posts!=3 || !reports.Drain(out cal,out input,out frame) || cal!=level+"23" || input!=null || frame!=null)
                throw new InvalidOperationException("Meter refresh or preview close");
        }

        void Review()
        {
            ReviewFrames();
            ReviewInbox();
            for (int i=0;i<motionFlags.Length;i++)
            {
                motionOn[i]=false;
                if (!PlayerArgs().EndsWith(" --no-"+motionFlags[i]))
                    throw new InvalidOperationException("Incorrect motion flag");
                motionOn[i]=true;
            }
            ReviewStage();
        }

    }
}
