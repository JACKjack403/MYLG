// Compiled only in the disposable benchmark directory alongside the matching WPF sources.
using System;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace OCLive
{
    sealed partial class Program
    {
        static string benchLog;
        static string benchInput;
        [STAThread]
        internal static int Benchmark(string[] args)
        {
            benchLog=args[0];
            benchInput=args[1];
            int selected=int.Parse(args[2]);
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
        }
    }

    static class TestHost
    {
        [STAThread] public static int Main(string[] args)
        {
            try { return Program.Benchmark(args); }
            catch(Exception ex) { File.WriteAllText(args[0]+".error",ex.ToString()); return 1; }
        }
    }
}
