// Same course for each comparison, one device per session. Wait for stdin
// while switching versions and save timings only after all measurements.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;

static class Session147
{
    struct Tick { public int Run; public long Start, End; public uint Pixel; }

    public static int Main(string[] args)
    {
        Thread.CurrentThread.CurrentCulture=CultureInfo.InvariantCulture;
        int seconds=int.Parse(args[0]), adapter=int.Parse(args[1]);
        if (seconds<5 || seconds>30 || adapter<0 || File.Exists(args[2])) return 2;
        const int width=1600, height=900, samples=2;
        var frames=new List<Tick>(seconds*500*16);
        using (var renderer=new Renderer(width,height,adapter))
        {
            Console.WriteLine("ready "+renderer.Adapter);
            string request;
            int run=0;
            while ((request=Console.ReadLine())!=null && request=="run")
            {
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
