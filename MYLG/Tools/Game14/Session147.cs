// Same course for each comparison, one device per session. Save timings
// only after all measurements. The optional sustained load also simulates
// gameplay during startup/shutdown of each avatar; never run it at idle.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;

static class Session147
{
    struct Tick { public int Run; public long Start, End; public uint Pixel; }
    static volatile bool requested, closed;

    static void Commands()
    {
        try
        {
            while (Console.ReadLine()=="run") requested=true;
        }
        finally { closed=true; }
    }

    public static int Main(string[] args)
    {
        Thread.CurrentThread.CurrentCulture=CultureInfo.InvariantCulture;
        int seconds=int.Parse(args[0]), adapter=int.Parse(args[1]);
        if (seconds<5 || seconds>30 || adapter<0 || File.Exists(args[2])) return 2;
        bool heavy=args[3]=="heavy";
        bool sustained=args.Length>4 && args[4]=="sustained";
        int width=heavy?1920:1600, height=heavy?1080:900, samples=heavy?4:2;
        var frames=new List<Tick>(seconds*500*16);
        using (var renderer=new Renderer(width,height,adapter,true))
        {
            Console.WriteLine("ready "+renderer.Adapter+" "+width+"x"+height+" samples="+samples+" sustained="+sustained);
            if (sustained) new Thread(Commands) { IsBackground=true }.Start();
            int run=0;
            var clock=Stopwatch.StartNew();
            var transition=new Race();
            var constants=new float[16];
            constants[0]=width; constants[1]=height; constants[2]=samples;
            while (true)
            {
                if (sustained)
                {
                    // The controller requests a scored segment after the
                    // previous segment has finished. Bound a stalled client.
                    long until=clock.ElapsedMilliseconds+45000;
                    while (!requested && !closed)
                    {
                        if (clock.ElapsedMilliseconds>until) return 5;
                        transition.Simulate(clock.Elapsed.TotalSeconds,constants);
                        renderer.Frame(constants);
                    }
                    if (closed) break;
                    requested=false;
                    // Preheat once, then reset the course. All scored runs,
                    // controls included, see the same four-second lead-in.
                    if (run==0) while (clock.ElapsedMilliseconds<12000)
                    {
                        if (closed) return 6;
                        transition.Simulate(clock.Elapsed.TotalSeconds,constants);
                        renderer.Frame(constants);
                    }
                }
                else if (Console.ReadLine()!="run") break;
                if (++run>48) return 3;
                var course=new Race();
                var data=new float[16];
                data[0]=width; data[1]=height; data[2]=samples;
                long hz=Stopwatch.Frequency;
                long origin=Stopwatch.GetTimestamp(), last=origin;
                long begin=origin+hz*4, end=begin+hz*seconds;
                int first=frames.Count;
                while (last<end)
                {
                    course.Simulate((last-origin)/(double)hz,data);
                    renderer.Frame(data);
                    if (closed) return 6;
                    long now=Stopwatch.GetTimestamp();
                    if (last>=begin && now<=end)
                        frames.Add(new Tick { Run=run, Start=last, End=now, Pixel=renderer.Pixel });
                    last=now;
                }
                if (frames.Count-first<seconds*20) return 4;
                Console.WriteLine("done "+run);
            }
        }
        using (var writer=new StreamWriter(new FileStream(args[2],FileMode.CreateNew,FileAccess.Write)))
        {
            writer.WriteLine("run,qpc_start,qpc_end,frame_ms,pixel");
            foreach (var t in frames)
                writer.WriteLine("{0},{1},{2},{3:F5},{4:X8}",t.Run,t.Start,t.End,
                    1000.0*(t.End-t.Start)/Stopwatch.Frequency,t.Pixel);
        }
        return 0;
    }
}
