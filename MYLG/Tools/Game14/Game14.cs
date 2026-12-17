using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using P = System.IntPtr;

// Deterministic three-lane slalom at 120 physics ticks/s. AI follows a fixed
// sequence of safe lanes. Missing an opening costs speed and flashes the hull.
sealed class Race {
    static readonly int[] route={0,1,0,-1,1,0,1,-1,0,-1,1,0,-1,0,1,-1};
    const double dt=1.0/120;
    int gate;
    double x,v,distance,flash,speed=26;
    public int Score, Hits, Tick;
    double Lane(int i) { return 3.1*route[i%route.Length]; }
    double Ahead(int i) { return 25+29*i-distance; }
    void Step() {
        Tick++;
        // Leave time for steering and braking before reaching the next opening.
        double accel=(Lane(gate)-x)*84-v*17;
        v+=Math.Max(-60,Math.Min(60,accel))*dt;
        x+=v*dt;
        speed=Math.Min(28,speed+2*dt);
        distance+=speed*dt;
        flash=Math.Max(0,flash-3*dt);
        if(Ahead(gate)<-1.25) {
            if(Math.Abs(x-Lane(gate))<.56) Score++;
            else { Hits++; speed*=.79; flash=1; }
            gate++;
        }
    }
    public void Simulate(double t,float[] data) {
        while(Tick+1<=t*120) Step();
        data[3]=(float)(Tick*dt); data[4]=(float)x; data[5]=(float)v;
        data[6]=(float)distance; data[7]=(float)flash;
        // Keep the most recent gate in view until it passes the chase camera.
        int first=gate>0 && Ahead(gate-1)>-7.5 ? gate-1 : gate;
        for(int j=0;j<4;j++) {
            data[8+2*j]=(float)Ahead(first+j);
            data[9+2*j]=(float)Lane(first+j);
        }
    }
}

static class Game14 {
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]
    static extern P CreateWaitableTimerEx(P attrs,string name,uint flags,uint access);
    [DllImport("kernel32.dll")] static extern bool SetWaitableTimer(P h,ref long due,int period,P cb,P arg,bool resume);
    [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(P h,uint ms);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(P h);
    static readonly double frequency=Stopwatch.Frequency;
    static readonly Dictionary<string,string> args=new Dictionary<string,string>();
    static int Option(string key,int fallback,int min,int max) {
        int value=args.ContainsKey(key)?int.Parse(args[key]):fallback;
        if(value<min||value>max) throw new ArgumentException(key+" must be in "+min+".."+max);
        return value;
    }
    static void Pace(P timer,long deadline) {
        double seconds=(deadline-Stopwatch.GetTimestamp())/frequency;
        if(seconds<=0) return;
        long due=-Math.Max(1L,(long)(seconds*10000000));
        if(!SetWaitableTimer(timer,ref due,0,P.Zero,P.Zero,false) || WaitForSingleObject(timer,1000)!=0)
            throw new Exception("Frame limiter failed");
    }
    struct Sample {
        public long Qpc;
        public int Tick;
        public double Ms,Render,Gpu;
        public uint Color;
        public bool Warm;
    }
    static void Log(StreamWriter output,string s) {
        output.WriteLine(s); output.Flush(); Console.WriteLine(s);
    }
    static int Run(string[] argv) {
        const string usage="Game14.exe --name NAME --seconds 20 --warmup 3 --fps 144 --width 1920 --height 1080 --samples 2 --adapter -1";
        for(int i=0;i<argv.Length;i+=2) {
            if(argv[i]=="--help"){ Console.WriteLine(usage); return 0; }
            if(i+1>=argv.Length || !Regex.IsMatch(argv[i],"^--(name|seconds|warmup|fps|width|height|samples|adapter)$"))
                throw new ArgumentException(usage);
            args.Add(argv[i],argv[i+1]);
        }
        int pid=Process.GetCurrentProcess().Id;
        string name=args.ContainsKey("--name")?args["--name"]:pid.ToString();
        if(!Regex.IsMatch(name,"^[a-zA-Z0-9_-]{1,80}$")) throw new ArgumentException("Invalid run name");
        int seconds=Option("--seconds",20,1,300), warmup=Option("--warmup",3,0,30);
        int fps=Option("--fps",144,0,500), width=Option("--width",1920,320,3840), height=Option("--height",1080,180,2160);
        int samples=Option("--samples",2,1,8), adapter=Option("--adapter",-1,-1,32);
        if(fps!=0 && fps<15) throw new ArgumentException("Use fps 0 for uncapped or 15 to 500");
        if((long)width*height*samples>20000000) throw new ArgumentException("Reduce resolution or samples (maximum 20M rays/frame)");
        string path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"game-"+name);
        if(File.Exists(path+".csv")) throw new IOException("Use a fresh run name");
        var watchdog=new Thread(delegate() {
            Thread.Sleep((seconds+warmup+30)*1000);
            Environment.Exit(124);
        });
        watchdog.IsBackground=true;
        watchdog.Start();
        using(var output=new StreamWriter(new FileStream(path+".txt",FileMode.CreateNew,FileAccess.Write,FileShare.Read))) {
            Log(output,String.Format("Lantern Run | D3D11 offscreen synthetic race | pid={0} width={1} height={2} samples={3} fps_cap={4} warmup={5} seconds={6}",
                pid,width,height,samples,fps,warmup,seconds));
            try {
                var frames=new List<Sample>((warmup+seconds+1)*512);
                var race=new Race();
                float[] data=new float[16];
                data[0]=width; data[1]=height; data[2]=samples;
                long epoch,origin;
                using(var gpu=new Renderer(width,height,adapter)) {
                    Log(output,"adapter="+gpu.Adapter+" qpc_frequency="+Stopwatch.Frequency);
                    race.Simulate(0,data);
                    gpu.Frame(data); // shader and driver first-use work before timing
                    P timer=CreateWaitableTimerEx(P.Zero,null,2,0x1f0003);
                    if(timer==P.Zero) timer=CreateWaitableTimerEx(P.Zero,null,0,0x1f0003);
                    if(timer==P.Zero) throw new Exception("No waitable timer available");
                    try {
                        epoch=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                        origin=Stopwatch.GetTimestamp();
                        Log(output,"ready unix_ms="+epoch+" qpc="+origin);
                        long previous=origin,deadline=origin;
                        long interval=fps==0?0:(long)Math.Round(frequency/fps);
                        while(previous-origin<(seconds+warmup)*frequency) {
                            double t=(previous-origin)/frequency;
                            race.Simulate(t,data);
                            double draw=gpu.Frame(data);
                            long rendered=Stopwatch.GetTimestamp();
                            if(interval>0) {
                                deadline+=interval;
                                if(rendered>deadline+interval) deadline=rendered;
                                Pace(timer,deadline);
                            }
                            long now=Stopwatch.GetTimestamp();
                            frames.Add(new Sample{Qpc=now,Tick=race.Tick,Ms=(now-previous)*1000/frequency,
                                Render=(rendered-previous)*1000/frequency,Gpu=draw,Color=gpu.Pixel,Warm=t<warmup});
                            previous=now;
                        }
                    } finally { CloseHandle(timer); }
                }
                using(var csv=new StreamWriter(new FileStream(path+".csv",FileMode.CreateNew,FileAccess.Write,FileShare.Read))) {
                    csv.WriteLine("unix_ms,qpc,elapsed_ms,frame_ms,render_ms,gpu_ms,warmup,sim_tick,pixel");
                    foreach(var s in frames) {
                        double elapsed=(s.Qpc-origin)*1000/frequency;
                        csv.WriteLine("{0},{1},{2:F4},{3:F4},{4:F4},{5:F4},{6},{7},{8:X8}",
                            epoch+(long)Math.Round(elapsed),s.Qpc,elapsed,s.Ms,s.Render,s.Gpu,s.Warm?1:0,s.Tick,s.Color);
                    }
                }
                var measured=frames.Where(f=>!f.Warm).ToArray();
                var sorted=measured.Select(f=>f.Ms).OrderByDescending(t=>t).ToArray();
                int n=sorted.Length;
                if(n==0) throw new Exception("No measured frames");
                var timestamps=measured.Where(f=>f.Gpu>=0).ToArray();
                int colors=measured.Select(f=>f.Color).Distinct().Count();
                Log(output,String.Format("frames={0} measured_s={1:F3} avg_fps={2:F3} low_1pct_fps={3:F3} p99_ms={4:F4} mean_render_ms={5:F4} mean_gpu_ms={6:F4} gpu_queries={7} colors={8} score={9} hits={10}",
                    n,sorted.Sum()/1000,1000/sorted.Average(),1000/sorted.Take((n+99)/100).Average(),sorted[n/100],
                    measured.Average(f=>f.Render),timestamps.Length==0?-1:timestamps.Average(f=>f.Gpu),timestamps.Length,colors,race.Score,race.Hits));
                if(colors<2) throw new Exception("Static pixel probe. Inspect this run before use.");
                return 0;
            } catch(Exception ex) { Log(output,ex.ToString()); return 1; }
        }
    }
    public static int Main(string[] argv) {
        Thread.CurrentThread.CurrentCulture=CultureInfo.InvariantCulture;
        try { return Run(argv); }
        catch(Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
    }
}
