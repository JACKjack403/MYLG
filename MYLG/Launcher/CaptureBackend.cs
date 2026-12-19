using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;

namespace OCLive
{
    enum CaptureKind { Python, Native, Backup }

    // Both launcher modes pass the same canonical Python command. Translate
    // only the live sender, never the --review test rig or another script.
    static class CaptureBackend
    {
        const string Prefix=@"-u Tools\capture.py ";

        static bool ForcePython()
        {
            string compact=Environment.GetEnvironmentVariable("MYLG_COMPACT_FACE");
            return String.Equals(Environment.GetEnvironmentVariable("MYLG_CAPTURE_BACKEND"),"python",StringComparison.OrdinalIgnoreCase)
                || Environment.GetEnvironmentVariable("MYLG_CAPTURE_COMPAT")=="1"
                || compact=="0" || compact=="1";
        }

        static Process Launch(string root,string path,string args)
        {
            var child=Process.Start(new ProcessStartInfo(path,args) {
                WorkingDirectory=root,UseShellExecute=false,CreateNoWindow=true,
                RedirectStandardInput=true,RedirectStandardOutput=true });
            GameScheduling.Apply(child,false);
            return child;
        }

        public static Process Start(string root,string args,bool retry,out CaptureKind kind)
        {
            kind=CaptureKind.Python;
            if (args.StartsWith(Prefix,StringComparison.Ordinal) && !ForcePython())
            {
                string native=Path.Combine(root,@"Tools\MYLG Capture.exe");
                // These imports are resolved by the Windows loader before
                // main can report error 42, e.g. on N editions without MF.
                if (!retry && File.Exists(native) &&
                    File.Exists(Path.Combine(Environment.SystemDirectory,"MFPlat.dll")) &&
                    File.Exists(Path.Combine(Environment.SystemDirectory,"MFReadWrite.dll")))
                {
                    try
                    {
                        kind=CaptureKind.Native;
                        return Launch(root,native,args.Substring(Prefix.Length));
                    }
                    catch (Win32Exception) { } // Missing dependency or an unusable executable.
                    catch (FileNotFoundException) { }
                }
                kind=CaptureKind.Backup;
            }
            return Launch(root,Path.Combine(root,@".venv\Scripts\python.exe"),args);
        }

        public static bool Retry(CaptureKind kind,Process exited)
        {
            // Native returns 42 on startup or capture failure. An unexpected
            // process error is recoverable too. Never loop or restart on EOF.
            return kind==CaptureKind.Native && exited.ExitCode!=0;
        }

        public static string Label(CaptureKind kind)
        {
            return kind==CaptureKind.Native ? "C++" : kind==CaptureKind.Backup ? "Python 回退" : "Python";
        }
    }
}
