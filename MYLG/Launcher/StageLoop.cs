using System;
using System.Reflection;
using System.Runtime;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace OCLive
{
    // The production rig is rendered offline by Tools/Render-Stage143.ps1.
    // Wait for the next distinct pose instead of running a display-rate callback.
    sealed class StageLoop
    {
        readonly Image portrait;
        StageFrames frames;
        readonly DispatcherTimer clock=new DispatcherTimer(DispatcherPriority.Background);
        readonly DispatcherTimer release=new DispatcherTimer(DispatcherPriority.ApplicationIdle) {
            Interval=TimeSpan.FromSeconds(1.5)
        };
        // Exhale, blink, inhale, exhale. The long pauses are at the turning points.
        // Each pair is a Unity frame and the wait before the next frame in milliseconds.
        static readonly int[,] sequence={
            {0,300},{11,32},{13,28},{14,60},{13,32},{12,34},{11,38},{0,220},
            {1,240},{2,170},{3,140},{4,130},{5,130},{6,140},{7,150},{8,170},{9,240},{10,380},
            {9,310},{8,220},{7,190},{6,180},{5,180},{4,190},{3,220},{2,280},{1,330}
        };
        int position;
        public bool Playing {get{return clock.IsEnabled;}}
        public int Ticks {get;private set;}

        public static BitmapImage Load(string key)
        {
            using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream(key)){
                if(stream==null)throw new InvalidOperationException("缺少启动器资源 "+key);
                var image=new BitmapImage();
                image.BeginInit();
                image.CacheOption=BitmapCacheOption.OnLoad;
                image.StreamSource=stream;
                image.EndInit();
                image.Freeze();
                return image;
            }
        }
        public StageLoop(Image target)
        {
            portrait=target;
            Show(StageFrames.Still);
            // A short focus change should not force a fresh decode. Drop patches
            // after a longer pause and the displayed bitmap too when minimized.
            release.Tick+=delegate {
                release.Stop();
                if(Playing || (frames==null && portrait.Source!=null))return;
                if(portrait.Source!=null)portrait.Source.Freeze();
                frames=null;
                // The delta arrays live on the large object heap. Return those
                // pages during the existing idle collection, never during play.
                GCSettings.LargeObjectHeapCompactionMode=GCLargeObjectHeapCompactionMode.CompactOnce;
                GC.Collect();
            };
            clock.Tick+=delegate {
                ++Ticks;
                position=(position+1)%sequence.GetLength(0);
                Show(sequence[position,0]);
                clock.Interval=TimeSpan.FromMilliseconds(sequence[position,1]);
            };
        }
        public void Show(int n)
        {
            if(frames==null)frames=new StageFrames();
            var image=frames.Show(n);
            if(portrait.Source!=image)portrait.Source=image;
        }
        public void SetActive(bool active,bool minimized)
        {
            if(minimized || !active){
                clock.Stop();
                if(minimized)portrait.Source=null;
                else if(frames!=null || portrait.Source==null)Show(StageFrames.Still);
                if(!release.IsEnabled)release.Start();
                return;
            }
            release.Stop();
            if(Playing) return;
            position=12;
            Show(sequence[position,0]);
            frames.WarmBlink();
            clock.Interval=TimeSpan.FromMilliseconds(sequence[position,1]);
            clock.Start();
        }
    }
}
