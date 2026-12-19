// Compiled only in the disposable benchmark directory alongside the matching WPF sources.
using System;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace OCLive
{
#if TRAY_BENCH
    static class TrayReplay
#else
    sealed partial class Program
#endif
    {
        static string benchLog;
        static string benchInput;
#if TRAY_BENCH
        // The staged test hosts call this on their existing timer. Only
        // timestamps are kept during the replay. No observer timer or pipe.
        static readonly System.Collections.Generic.List<long> ticks=new System.Collections.Generic.List<long>(256);
        internal static void RecordTick() { ticks.Add(System.Diagnostics.Stopwatch.GetTimestamp()); }
#endif
        [STAThread]
        internal static int Benchmark(string[] args)
        {
            benchLog=args[0];
            benchInput=args[1];
            int selected=int.Parse(args[2]);
#if TRAY_BENCH
            var mode=PerformanceMode.All[selected];
            string launch=String.Format(@"--mode {0} --output-fps {1} -screen-fullscreen 0 -screen-width {2} -screen-height {3} --capture-feedback -force-d3d11 -force-gfx-st -job-worker-count 1 {4} --test -logFile ""{5}""",
                mode.Id,mode.OutputRates[0],mode.Width,mode.Height,Environment.GetEnvironmentVariable("MYLG_TEST_ARGS"),benchLog);
            string capture=String.Format("-u Tools\\capture.py --video \"{0}\" --hz {1} --studio --mouth-level 4 --profile \"{2}\"",
                benchInput,int.Parse(args[3]),Path.GetFullPath(@"diagnostics\v12\review-camera.json"));
            using(var done=new EventWaitHandle(false,EventResetMode.ManualReset,args[4]))
            {
                int code=TrayHost.Benchmark(launch,capture,done);
                using(var stream=new StreamWriter(benchLog+".ticks"))
                    foreach(long stamp in ticks) stream.WriteLine(stamp);
                return code;
            }
#else
            var app=new Application();
            var ui=new Program(true);
            ui.rates[selected]=int.Parse(args[3]);
            var choices=ui.Get<StackPanel>("Choices");
            if (choices!=null) ((RadioButton)choices.Children[selected]).IsChecked=true;
            else typeof(Program).GetMethod("SelectMode",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)
                    .Invoke(ui,new object[]{selected});
            ui.Get<CheckBox>("Camera").IsChecked=true;
            ui.win.Show();
            ui.win.WindowState=WindowState.Minimized;
            ui.Start();
            if (ui.player==null) throw new Exception(ui.Get<TextBlock>("Status").Text);
            using(var done=new EventWaitHandle(false,EventResetMode.ManualReset,args[4]))
            {
                var callback=ThreadPool.RegisterWaitForSingleObject(done,delegate {
                    ui.win.Dispatcher.BeginInvoke(new Action(delegate {
                        if (ui.player==null) app.Shutdown();
                        else { ui.closeAfterStop=true; ui.Stop(); }
                    }));
                },null,75000,true);
                app.Run();
                callback.Unregister(null);
            }
            return 0;
#endif
        }
    }

    static class TestHost
    {
        [STAThread] public static int Main(string[] args)
        {
            try {
#if TRAY_BENCH
                if(args.Length==1 && args[0]=="--panel") return PanelEntry.Start(true,null,true);
                return TrayReplay.Benchmark(args);
#else
                return Program.Benchmark(args);
#endif
            }
            catch(Exception ex) { File.WriteAllText(args[0]+".error",ex.ToString()); return 1; }
        }
    }
}
