// Runs the built WPF launcher on a private desktop. No camera, OBS or player.
using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Globalization;

class MeasureStage
{
    static readonly BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
    static void Wait(int milliseconds)
    {
        var frame=new DispatcherFrame();
        var timer=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(milliseconds) };
        timer.Tick+=delegate { timer.Stop(); frame.Continue=false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }
    static object Field(object target,string key){return target.GetType().GetField(key,flags).GetValue(target);}
    static int Ticks(object loop){return (int)loop.GetType().GetProperty("Ticks").GetValue(loop,null);}
    static void Measure(Window win,object loop,string name,int ms,bool expectActive)
    {
        using(var p=Process.GetCurrentProcess()){
            Wait(650);
            var start=p.TotalProcessorTime;
            var sw=Stopwatch.StartNew();
            int ticks=Ticks(loop);
            Wait(ms);
            var cpu=(p.TotalProcessorTime-start).TotalMilliseconds;
            double elapsed=sw.Elapsed.TotalMilliseconds;
            p.Refresh();
            int updates=Ticks(loop)-ticks;
            File.AppendAllText("idle.csv",String.Format(CultureInfo.InvariantCulture,
                "{0},{1},{2},{3:F0},{4:F3},{5:F4},{6:F2},{7}\r\n",
                name,win.IsActive,updates,elapsed,cpu,100*cpu/elapsed/Environment.ProcessorCount,p.WorkingSet64/1048576.0,Environment.ProcessorCount));
            if(expectActive ? updates<1 : updates!=0) throw new Exception("Unexpected animation state "+name);
        }
    }
    [STAThread] static int Main(string[] args)
    {
        try{
            File.WriteAllText("idle.csv","phase,active,frames,ms,cpu_ms,cpu_pct_machine,working_set_mib,logical_processors\r\n");
            var app=new Application();
            var t=Assembly.LoadFrom(args[0]).GetType("OCLive.Program");
            var ui=Activator.CreateInstance(t,flags,null,new object[]{true},null);
            var win=(Window)Field(ui,"win");
            var loop=Field(ui,"loop");
            win.Show();win.Activate();
            Wait(5300);
            Measure(win,loop,"visible",6000,true);
            var other=new Window {Width=64,Height=64};
            other.Show();other.Activate();
            Measure(win,loop,"unfocused",10000,false);
            win.WindowState=WindowState.Minimized;
            Measure(win,loop,"minimized",10000,false);
            if(((Image)win.FindName("Hero")).Source!=null)throw new Exception("Minimized portrait retained");
            other.Close();win.WindowState=WindowState.Normal;win.Activate();
            Measure(win,loop,"restored",1500,true);
            win.Close();
            File.WriteAllText("idle-result.log","PASS active motion, no inactive or minimized frame updates, restored motion");
            return 0;
        }catch(Exception ex){ File.WriteAllText("idle-result.log",ex.ToString());return 1; }
    }
}
