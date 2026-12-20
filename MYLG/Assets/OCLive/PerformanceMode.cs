using System;

namespace OCLive
{
    // Also compiled into the Windows launcher. Keep player and UI in step.
    public sealed class PerformanceMode
    {
        public readonly string Id, Label, Use;
        public readonly int Width, Height;
        // The first entry is the default for that mode.
        public readonly int[] OutputRates, CaptureRates;
        public static readonly PerformanceMode Fine = new PerformanceMode("quality", "精致模式", "纯聊天", 1080, new[]{60}, new[]{30,60});
        public static readonly PerformanceMode Balanced = new PerformanceMode("balanced", "均衡模式", "日常游戏", 720, new[]{30,60}, new[]{30,60});
        public static readonly PerformanceMode Eco = new PerformanceMode("eco", "省资源模式", "大型 3A 游戏", 540, new[]{30,60}, new[]{15,20,30,60});
        public static readonly PerformanceMode Extreme = new PerformanceMode("extreme", "极限模式", "头颈特写", 384, new[]{30,60}, new[]{30,15,20,60}, 400);
        public static readonly PerformanceMode[] All = { Fine, Balanced, Eco, Extreme };

        PerformanceMode(string id, string label, string use, int height, int[] output, int[] capture, int width=0)
        {
            Id = id; Label = label; Use = use;
            Height = height; Width = width>0 ? width : height * 16 / 9;
            OutputRates = output; CaptureRates = capture;
        }

        // Only the green margins change. Never resize the camera's portrait texture.
        // Exactly half the 2x render target. Integer ceiling avoids a
        // launcher/player rounding mismatch at non-integral widths.
        public int PortraitWidth { get { return this==Extreme ? Width : 2*((Height*44+99)/100); } }

        public int WindowWidth(bool narrow)
        {
            return !narrow || this==Extreme ? Width : Height==1080 ? 992 : Height==720 ? 672 : 512;
        }

        public int WindowWidth(string[] args)
        {
            if (Array.IndexOf(args,"--native-540")>=0) return Width;
            if (Array.IndexOf(args,"--tight")>=0) return PortraitWidth;
            return WindowWidth(Array.IndexOf(args,"--narrow")>=0);
        }

        public int OutputFps(string[] args)
        {
            int i=Array.IndexOf(args, "--output-fps");
            int fps;
            if (i<0) return OutputRates[0];
            if (i+1<args.Length && int.TryParse(args[i+1],out fps) && Array.IndexOf(OutputRates,fps)>=0)
                return fps;
            throw new ArgumentException("Invalid --output-fps for " + Id);
        }

        public static PerformanceMode Find(string id)
        {
            return Array.Find(All, mode => mode.Id == id);
        }

        public static PerformanceMode FromArgs(string[] args)
        {
            if (Array.IndexOf(args, "--native-540") >= 0) return Eco;
            int i = Array.IndexOf(args, "--mode");
            if (i < 0) return Eco; // Preserve existing OBS shortcuts and test captures.
            var preset = i + 1 < args.Length ? Find(args[i+1]) : null;
            if (preset == null) throw new ArgumentException("Use --mode quality, balanced, eco or extreme");
            return preset;
        }
    }
}
