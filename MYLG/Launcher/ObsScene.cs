using System;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace OCLive
{
    static class ObsScene
    {
        static string Setting(string path, string key)
        {
            if (!File.Exists(path)) return "";
            foreach (var line in File.ReadLines(path))
                if (line.StartsWith(key + "=", StringComparison.Ordinal))
                    return line.Substring(key.Length+1).Trim();
            return "";
        }

        // Add an independent collection. Never edit profiles, scenes or stream settings.
        public static string Collection(bool narrow,bool extreme=false,bool tight=false)
        {
            return extreme ? "MYLG 极限" : tight ? "MYLG 贴边绿幕" : narrow ? "MYLG 窄绿幕" : "MYLG";
        }

        public static bool Install(string root,bool narrow=false,bool extreme=false,bool tight=false)
        {
            var dir = Path.Combine(root, "basic", "scenes");
            Directory.CreateDirectory(dir);
            string filename=extreme ? "MYLG-Extreme.json" : tight ? "MYLG-Tight.json" : narrow ? "MYLG-Narrow.json" : "MYLG-Modes.json";
            var target = Path.Combine(dir, filename);
            var serializer = new JavaScriptSerializer();
            foreach (string path in Directory.GetFiles(dir, "*.json"))
            {
                try
                {
                    var scene = serializer.Deserialize<Header>(File.ReadAllText(path));
                    if (scene != null && scene.name == Collection(narrow,extreme,tight)) return false;
                }
                catch (ArgumentException) { }
                catch (InvalidOperationException) { }
            }
            if (File.Exists(target)) throw new IOException(filename+" 已存在，已保留原文件。请检查现有场景集合。");
            string profile = Setting(Path.Combine(root,"user.ini"), "ProfileDir");
            string ini = Path.Combine(root, "basic", "profiles", Path.GetFileName(profile), "basic.ini");
            int w, h;
            if (!int.TryParse(Setting(ini,"BaseCX"), out w) || !int.TryParse(Setting(ini,"BaseCY"), out h)
                || w < 160 || h < 90 || w > 16384 || h > 16384) { w=1920; h=1080; }
            dynamic data = serializer.DeserializeObject(Program.Resource("obs"));
            data["resolution"] = new {x=w,y=h};
            var item = data["sources"][1]["settings"]["items"][0];
            data["name"]=Collection(narrow,extreme,tight);
            if (narrow || tight || extreme) {
                item["crop_left"]=0;
                item["crop_right"]=0;
            }
            double height = Math.Min(h*.5, w*9.0/16);
            double width = height*16/9;
            if (extreme)
            {
                // Match the fixed portrait pixel-for-pixel whenever the canvas allows.
                item["crop_top"]=0;
                item["crop_bottom"]=0;
                var mode=PerformanceMode.Extreme;
                double scale=Math.Min(1,Math.Min((double)w/mode.WindowWidth(false),(double)h/mode.Height));
                width=mode.WindowWidth(false)*scale;
                height=mode.Height*scale;
            }
            item["pos"] = new { x=(w-width)*.5, y=h-height };
            item["bounds"] = new { x=width,y=height };
            string json = serializer.Serialize(data);
            var temp = Path.Combine(dir,Guid.NewGuid().ToString("N")+".tmp");
            try
            {
                File.WriteAllText(temp,json,new UTF8Encoding(false));
                File.Move(temp,target);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
            return true;
        }
        public sealed class Header { public string name { get; set; } }
    }
}
