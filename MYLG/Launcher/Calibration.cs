using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace OCLive
{
    sealed partial class Program
    {
        string profilePath, calState="default";
        bool calOpen, calPending, hasProfile, receiving, seesFace, retry;
        int step=-1, remaining, progress, blinks;
        int mouthLevel=4;
        string MouthPath { get { return Path.ChangeExtension(profilePath,"mouth"); } }
        readonly ProgressBar[] levels=new ProgressBar[4];
        readonly TextBlock[] readings=new TextBlock[4];
        readonly string[] prompts={
            "放松，正视镜头", "自然眨眼三次", "闭一下左眼", "闭一下右眼",
            "用平时的音量说句话", "张大嘴，保持片刻", "先微笑，再笑着说话"
        };
        readonly string[] tips={
            "眉眼放松，正视镜头，嘴唇轻轻合上。",
            "每次眨眼后睁开双眼，稍停一下再眨。",
            "右眼保持睁开。也可以跳过，沿用双眼眨眼数据。",
            "左眼保持睁开。也可以跳过，沿用双眼眨眼数据。",
            "试着说「大家好，今天我们来玩个游戏」。",
            "像说「啊」一样自然张嘴，保持到倒计时结束。",
            "带着笑容说「大家好，很高兴见到你们」。"
        };

        static string CameraId(string key)
        {
            using (var hash=SHA256.Create())
                return BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(key.ToUpperInvariant()))).Replace("-","");
        }

        void SelectProfile()
        {
            // Never let an automated replay change the real camera's profile.
            string next=review ? Path.Combine(root,"diagnostics","v12","review-camera.json") :
                camera==null ? null : Path.Combine(Path.GetDirectoryName(settings),"Calibration",CameraId(camera.Key)+".json");
            if (next!=profilePath)
            {
                profilePath=next;
                calState="default";
                hasProfile=File.Exists(next);
                mouthLevel=4;
                if (!review && File.Exists(MouthPath))
                {
                    try
                    {
                        int level;
                        if (int.TryParse(File.ReadAllText(MouthPath),out level) && level>=0 && level<=8)
                            mouthLevel=level;
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
                Get<Slider>("Mouth").Value=mouthLevel;
                MouthLabel();
            }
        }

        void MouthLabel()
        {
            Text("MouthValue",(1+.5*mouthLevel).ToString("0.0")+" / 5");
        }

        void SetMouthLevel(int level)
        {
            if (level==mouthLevel || profilePath==null) return;
            mouthLevel=level;
            MouthLabel();
            CalibrationCommand((char)('0'+level));
            if (review) return;
            // Independent of the measured thresholds. A change never rewrites calibration.
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(MouthPath));
                File.WriteAllText(MouthPath,level.ToString());
            }
            catch (IOException) { Status("嘴巴幅度仅本次生效，未能保存",true); }
            catch (UnauthorizedAccessException) { Status("配置目录不可写",true); }
        }

        void InitCalibration()
        {
            MouthLabel();
            Get<Slider>("Mouth").ValueChanged+=delegate(object sender,RoutedPropertyChangedEventArgs<double> e) {
                SetMouthLevel((int)Math.Round(e.NewValue));
            };
            string[] titles={"左眼闭合","右眼闭合","张嘴","微笑"};
            for (int i=0;i<titles.Length;i++)
            {
                var stack=new StackPanel { Margin=new Thickness(5,0,5,0) };
                var row=new Grid();
                row.Children.Add(Text(titles[i],13,Paint("Muted")));
                readings[i]=Text("0",13,System.Windows.Media.Brushes.White,true);
                readings[i].HorizontalAlignment=HorizontalAlignment.Right;
                readings[i].VerticalAlignment=VerticalAlignment.Bottom;
                row.Children.Add(readings[i]);
                stack.Children.Add(row);
                levels[i]=new ProgressBar { Height=6, Margin=new Thickness(0,7,0,0),
                    BorderThickness=new Thickness(0),Background=(System.Windows.Media.Brush)win.FindResource("Rule"),
                    Foreground=(System.Windows.Media.Brush)win.FindResource("Mint") };
                System.Windows.Automation.AutomationProperties.SetName(levels[i],titles[i]);
                stack.Children.Add(levels[i]);
                Get<UniformGrid>("CalMeters").Children.Add(stack);
            }
            Button("CalStart").Click+=delegate {
                if (calPending || step>=0)
                {
                    calPending=false;
                    CalibrationCommand('X');
                    step=-1;
                    calState="cancelled";
                }
                else
                {
                    calPending=true;
                    if (tracker==null)
                    {
                        Get<CheckBox>("Camera").IsChecked=true;
                        ToggleCamera();
                        if (player==null && CameraOn) Start();
                        if (player==null || !CameraOn) calPending=false;
                    }
                    else if (!CalibrationCommand('C')) calPending=false;
                }
                UpdateCalibration();
            };
            Button("CalReset").Click+=delegate {
                if (step==2 || step==3) { CalibrationCommand('S'); return; }
                if (MessageBox.Show(win,"删除当前摄像头保存的表情、视线和头姿校准？其他设备不受影响。",
                    "恢复默认",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes) return;
                if (tracker!=null) { CalibrationCommand('R'); return; }
                try
                {
                    File.Delete(profilePath);
                    hasProfile=false;
                    calState="reset";
                }
                catch (IOException) { calState="error"; }
                catch (UnauthorizedAccessException) { calState="error"; }
                UpdateSettings();
            };
        }

        bool CalibrationCommand(char command)
        {
            if (releasing || stopping || !Running(tracker)) return false;
            try
            {
                if (tray!=null) return tray.Request("key "+command)=="ok";
                tracker.StandardInput.BaseStream.WriteByte((byte)command);
                tracker.StandardInput.BaseStream.Flush();
                return true;
            }
            catch (IOException) { return false; }
            catch (InvalidOperationException) { return false; }
        }

        void ShowCalibration(bool show)
        {
            calOpen=show;
            ConfigureInbox();
            Get<StackPanel>("Calibration").Visibility=show ? Visibility.Visible : Visibility.Collapsed;
            Button("Dismiss").ToolTip=show ? "关闭会取消未完成的校准" : "关闭面板";
            SyncAnimation();
            CalibrationCommand(show ? 'M' : 'N');
            if (!show) { calPending=false; step=-1; }
            UpdateCalibration();
        }

        void EndCalibration()
        {
            calPending=receiving=seesFace=false;
            step=-1;
            calState="default";
            hasProfile=File.Exists(profilePath);
            for(int i=0;i<4;i++) { readings[i].Text="0"; levels[i].Value=0; }
        }

        void CalibrationReport(object source,string line)
        {
            if (source!=tracker || stopping || releasing) return;
            var fields=line.Split(' ');
            if (fields.Length!=14) return;
            int[] data=new int[12];
            for(int i=0;i<data.Length;i++) if (!int.TryParse(fields[i+2],out data[i])) return;
            if (data[3]<-1 || data[3]>=prompts.Length) return;
            hasProfile=data[0]==1;
            seesFace=data[1]==1;
            receiving=data[2]==1;
            calState=fields[1];
            if (!calOpen) return;
            step=data[3];
            if (step>=0) calPending=false;
            remaining=data[4];
            progress=data[5];
            retry=data[6]==1;
            blinks=data[7];
            for (int i=0;i<4;i++)
            {
                levels[i].Value=data[8+i];
                readings[i].Text=data[8+i].ToString();
            }
            UpdateCalibration();
        }

        void UpdateCalibration()
        {
            if (!calOpen) return;
            bool running=step>=0, busy=running || calPending;
            bool skip=step==2 || step==3;
            string label=hasProfile ? (tracker==null || calState=="default" ? "已保存 · 启动自动加载" : "已应用 · 当前摄像头") : "默认参数";
            string title=hasProfile ? "已记住这台摄像头" : "跟随提示做表情";
            string hint=hasProfile ? "下次自动使用。只有想改变跟随效果时才需要重校。" :
                "约 21 秒。只保存本机参数，不录制画面或声音。";
            string seconds="";
            if (running)
            {
                bool paused=!seesFace || !receiving;
                label=String.Format("第 {0} / 7 步{1}",step+1,retry ? "   ·   请再试一次" : "");
                if (step==1) label+="   ·   已眨眼 "+Math.Min(3,blinks)+" 次";
                title=paused ? (!seesFace ? "已暂停，未检测到人脸" : "已暂停，等待角色接收") : prompts[step];
                hint=paused ? "恢复跟踪后自动继续，已保存的校准不会改变。" : tips[step];
                if (step==1 && retry && !paused)
                {
                    title="请再眨眼 "+Math.Max(1,3-blinks)+" 次";
                    hint="已保留刚才的次数。每次稍微闭久一点，再完全睁开。";
                }
                seconds=remaining>0 ? remaining+" 秒" : "";
            }
            else if (calPending) { title="正在连接面捕…"; hint="请坐好并看向镜头，连接成功后开始计时。"; }
            else if (calState=="saved") { title="校准完成，已自动保存"; hint="现在试试眨眼和说话。下次使用这台摄像头时自动加载。"; }
            else if (calState=="cancelled") { title="已取消本次校准"; hint="原来的设置保持不变。"; }
            else if (calState=="reset") { title="已恢复默认"; hint="已清除这台摄像头的校准参数。"; }
            else if (calState=="invalid") { title="未能读取校准文件"; hint="本次使用默认值。可以重新校准以更新文件。"; }
            else if (calState=="error") { title="未能更新校准文件"; hint="旧设置已保留，请检查本机目录权限和可用空间。"; }
            else if (profilePath==null) { title="请先选择摄像头"; hint="不同设备的校准结果会分开保存。"; }
            Text("CalStep",label);
            Text("CalTitle",title);
            Text("CalHint",hint);
            Text("CalSeconds",seconds);
            Get<ProgressBar>("CalProgress").Value=running ? progress : hasProfile && !busy ? 100 : 0;
            Get<Slider>("Mouth").IsEnabled=profilePath!=null && !busy && !releasing && !stopping;
            Button("CalStart").IsEnabled=profilePath!=null && !stopping && !releasing;
            Button("CalStart").Content=busy ? "取消本次校准" : (tracker==null ? "开启面捕并" : "")+(hasProfile ? "重新校准" : "开始校准");
            Button("CalReset").Content=skip ? "跳过单眼" : "恢复默认";
            Button("CalReset").IsEnabled=!releasing && !stopping && (skip || (!busy && (hasProfile || calState=="invalid")));
        }
    }
}
