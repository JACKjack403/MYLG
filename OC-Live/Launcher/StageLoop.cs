using System;
using System.Reflection;
using System.Windows;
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
        readonly BitmapImage[] cache=new BitmapImage[15];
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
        bool dropped;
        public bool Playing {get{return clock.IsEnabled;}}
        public int Ticks {get;private set;}

        public static BitmapImage Load(string key,int height=0)
        {
            using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream(key)){
                if(stream==null)throw new InvalidOperationException("缺少启动器资源 "+key);
                var image=new BitmapImage();
                image.BeginInit();
                image.CacheOption=BitmapCacheOption.OnLoad;
                if(height>0) image.DecodePixelHeight=height;
                image.StreamSource=stream;
                image.EndInit();
                image.Freeze();
                return image;
            }
        }
        public StageLoop(Image target)
        {
            portrait=target;
            Show(5);
            // A short focus change should not force a fresh decode. When idle, release WIC
            // buffers once: a sleeping launcher may otherwise go hours without a collection.
            release.Tick+=delegate {
                release.Stop();
                if(Playing)return;
                for(int i=0;i<cache.Length;i++){
                    if(cache[i]!=null && cache[i]!=portrait.Source){
                        cache[i]=null;
                        dropped=true;
                    }
                }
                if(dropped){dropped=false;GC.Collect();}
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
            if(cache[n]==null) cache[n]=Load("frame"+n,800);
            portrait.Source=cache[n];
        }
        public void SetActive(bool active,bool minimized)
        {
            if(minimized || !active){
                clock.Stop();
                if(minimized)portrait.Source=null;
                else Show(5);
                if(!release.IsEnabled)release.Start();
                return;
            }
            release.Stop();
            if(Playing) return;
            // Warm the short blink before playback. The remaining frames load on first use.
            for(int n=11;n<15;n++) if(cache[n]==null)cache[n]=Load("frame"+n,800);
            position=12;
            Show(sequence[position,0]);
            clock.Interval=TimeSpan.FromMilliseconds(sequence[position,1]);
            clock.Start();
        }
    }
}
