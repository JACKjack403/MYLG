# Run a local test on an invisible, temporary Win32 desktop. This isolates
# windows only. Use test profiles, files, mutexes and ports separately.
# Arguments is the raw argument tail, including any quotes the target needs.
# Write results to a file. No console or redirected streams are inherited.
# Exit codes: target's exit code, 124 on timeout, 125 on setup failure.
[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$FilePath,
    [AllowEmptyString()][string]$Arguments = '',
    [string]$WorkingDirectory = (Get-Location).ProviderPath,
    [ValidateRange(1,2147483)][int]$TimeoutSeconds = 120
)
$ErrorActionPreference = 'Stop'
try {
    $dir = Get-Item -LiteralPath $WorkingDirectory
    if (!$dir.PSIsContainer -or $dir.PSProvider.Name -ne 'FileSystem') { throw 'Expected a filesystem directory' }
    if (Test-Path -LiteralPath $FilePath -PathType Leaf) {
        $exe = (Get-Item -LiteralPath $FilePath).FullName
    } else {
        $exe = (Get-Command -Name $FilePath -CommandType Application | Select-Object -First 1).Source
    }
    if (!$exe -or [IO.Path]::GetExtension($exe) -ne '.exe') { throw 'FilePath must name an executable' }
    if (-not ('OCLive.Tests.IsolatedDesktop13' -as [type])) {
        Add-Type -TypeDefinition @'
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace OCLive.Tests
{
    public static class IsolatedDesktop13
    {
        [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
        struct Startup
        {
            public uint size;
            public string reserved, desktop, title;
            public uint x, y, width, height, charsX, charsY, fill, flags;
            public ushort show, reservedLength;
            public IntPtr reservedData, input, output, error;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct Child
        {
            public IntPtr process, thread;
            public uint pid, tid;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct BasicLimits
        {
            public long processTime, jobTime;
            public uint flags;
            public UIntPtr minWorkingSet, maxWorkingSet;
            public uint processLimit;
            public UIntPtr affinity;
            public uint priority, scheduling;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct ExtendedLimits
        {
            public BasicLimits basic;
            public ulong reads, writes, other, readBytes, writtenBytes, otherBytes;
            public UIntPtr processMemory, jobMemory, peakProcess, peakJob;
        }
        [DllImport("user32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
        static extern IntPtr CreateDesktop(string name, IntPtr device, IntPtr mode, uint flags, uint access, IntPtr security);
        [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr desktop);
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
        static extern IntPtr CreateJobObject(IntPtr security, string name);
        [DllImport("kernel32.dll", SetLastError=true)]
        static extern bool SetInformationJobObject(IntPtr job, int kind, ref ExtendedLimits limits, int size);
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
        static extern bool CreateProcess(string path, StringBuilder args, IntPtr processSecurity, IntPtr threadSecurity,
            bool inherit, uint flags, IntPtr env, string dir, ref Startup startup, out Child child);
        [DllImport("kernel32.dll", SetLastError=true)]
        static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
        [DllImport("kernel32.dll", SetLastError=true)] static extern uint ResumeThread(IntPtr thread);
        [DllImport("kernel32.dll", SetLastError=true)] static extern uint WaitForSingleObject(IntPtr handle, uint timeout);
        [DllImport("kernel32.dll", SetLastError=true)] static extern bool GetExitCodeProcess(IntPtr process, out uint code);
        [DllImport("kernel32.dll")] static extern bool TerminateProcess(IntPtr process, uint code);
        [DllImport("kernel32.dll")] static extern bool TerminateJobObject(IntPtr job, uint code);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);

        static Exception Error(string operation)
        {
            var e=new Win32Exception(Marshal.GetLastWin32Error());
            return new InvalidOperationException(operation+" failed ("+e.NativeErrorCode+"): "+e.Message, e);
        }

        public static int Run(string exe, string args, string dir, int seconds)
        {
            const uint CreateSuspended=4, NoWindow=0x08000000, KillOnClose=0x2000, Timeout=258;
            const uint DesktopRead=1, DesktopCreateWindow=2, DesktopWrite=0x80;
            string name="MYLG_Test13_"+Guid.NewGuid().ToString("N");
            IntPtr desktop=IntPtr.Zero, job=IntPtr.Zero;
            Child child=new Child();
            try
            {
                desktop=CreateDesktop(name,IntPtr.Zero,IntPtr.Zero,0,DesktopRead|DesktopCreateWindow|DesktopWrite,IntPtr.Zero);
                if (desktop==IntPtr.Zero) throw Error("CreateDesktop");
                job=CreateJobObject(IntPtr.Zero,null);
                if (job==IntPtr.Zero) throw Error("CreateJobObject");
                var limits=new ExtendedLimits();
                limits.basic.flags=KillOnClose;
                if (!SetInformationJobObject(job,9,ref limits,Marshal.SizeOf(typeof(ExtendedLimits))))
                    throw Error("SetInformationJobObject");
                var startup=new Startup { size=(uint)Marshal.SizeOf(typeof(Startup)), desktop=name };
                var command=new StringBuilder("\""+exe+"\"");
                if (!String.IsNullOrEmpty(args)) command.Append(' ').Append(args);
                if (!CreateProcess(exe,command,IntPtr.Zero,IntPtr.Zero,false,CreateSuspended|NoWindow,
                                   IntPtr.Zero,dir,ref startup,out child)) throw Error("CreateProcess");
                // Start only after ownership is established. Never use process
                // names or unrelated PIDs for timeout and descendant cleanup.
                if (!AssignProcessToJobObject(job,child.process))
                {
                    var error=Error("AssignProcessToJobObject");
                    TerminateProcess(child.process,125);
                    throw error;
                }
                if (ResumeThread(child.thread)==uint.MaxValue) throw Error("ResumeThread");
                uint result=WaitForSingleObject(child.process,(uint)seconds*1000U);
                if (result==Timeout)
                {
                    TerminateJobObject(job,124);
                    WaitForSingleObject(child.process,5000);
                    return 124;
                }
                if (result!=0) throw Error("WaitForSingleObject");
                uint code;
                if (!GetExitCodeProcess(child.process,out code)) throw Error("GetExitCodeProcess");
                return unchecked((int)code);
            }
            finally
            {
                if (job!=IntPtr.Zero) CloseHandle(job);
                if (child.thread!=IntPtr.Zero) CloseHandle(child.thread);
                if (child.process!=IntPtr.Zero) CloseHandle(child.process);
                if (desktop!=IntPtr.Zero) CloseDesktop(desktop);
            }
        }
    }
}
'@
    }
    $status = [OCLive.Tests.IsolatedDesktop13]::Run($exe,$Arguments,$dir.FullName,$TimeoutSeconds)
    exit $status
} catch {
    Write-Error -Message $_.Exception.Message -ErrorAction Continue
    exit 125
}
