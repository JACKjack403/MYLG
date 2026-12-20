"""Paired Windows tracker measurements on identical BGR pixels.

Stage-Bench14.ps1 must have staged portable 1.4.5 and 1.4.6 builds
or 1.4.7 and 1.4.8 with --native-pair.
The native pair uses the same BelowNormal process class as the launcher.
Each process runs the actual sender with its default inference settings. The
Python test adapter replaces only the device reader and annotates read/send
times. Both clocks use the same Windows performance counter. No webcam is used.
"""
import argparse
import csv
import ctypes as ct
import os
from pathlib import Path
import socket
import statistics
import subprocess
import sys
import tempfile
import time


HERE = Path(__file__).resolve()
WORK = HERE.parents[1]/'diagnostics'
STAGE = WORK/'compare14'


def python_adapter():
    import capture_runtime
    capture_runtime.load_mediapipe()
    import capture
    import numpy as np
    assert Path(capture.__file__).resolve().parent == Path.cwd()/'Tools'
    sys.argv = sys.argv[2:]
    trace = []

    class RawCamera:
        def __init__(self, name):
            assert name.endswith('.bgr24')
            self.f = open(name, 'rb', buffering=0)
            self.release = self.f.close
            self.isOpened = lambda: True

        def read(self):
            begin = time.perf_counter()
            pixels = self.f.read(640*480*3)
            if not pixels:
                return False, None
            image = np.frombuffer(pixels, np.uint8).reshape((480,640,3))
            ready = time.perf_counter()
            trace.append([begin,ready])
            return True, image

    class TimedSocket(socket.socket):
        def sendto(self, *args):
            n = super().sendto(*args)
            trace[-1].append(time.perf_counter())
            return n

    capture.cv2.VideoCapture = RawCamera
    capture.socket.socket = TimedSocket
    capture.run()
    for a,b,c in trace:
        print(f'TRACE {a:.9f} {b:.9f} {c:.9f}')


def sample(process):
    # PSAPI PROCESS_MEMORY_COUNTERS_EX x64, and FILETIME in 100 ns units.
    class Memory(ct.Structure):
        _fields_ = [('size',ct.c_uint32),('faults',ct.c_uint32)] + [(n,ct.c_size_t) for n in
            ('peak','working','peakPaged','paged','peakNonpaged','nonpaged','pagefile','peakFile','private')]

    handle = ct.c_void_p(int(process._handle))
    mem = Memory()
    mem.size = ct.sizeof(mem)
    ts = [ct.c_uint64() for _ in range(4)]
    if not ct.windll.psapi.GetProcessMemoryInfo(handle,ct.byref(mem),mem.size):
        raise ct.WinError()
    if not ct.windll.kernel32.GetProcessTimes(handle,*(ct.byref(x) for x in ts)):
        raise ct.WinError()
    return (time.perf_counter(), (ts[2].value+ts[3].value)*1e-7, mem.working/2**20, mem.private/2**20)


def benchmark(tmp, clip, hz, version, iteration, warmup, duration, native_pair=False):
    import numpy as np
    reference = '1.4.7' if native_pair else '1.4.5'
    root = STAGE/('load13' if version==reference else 'load14')
    py = root/'.venv/Scripts/python.exe'
    assert (py.parent/'python312._pth').is_file(), 'Use the same portable venv for both tests'
    cmd = ([py,'-B','-u',HERE,'--adapter','Tools/capture.py'] if version=='1.4.5'
           else [root/'Tools/MYLG Capture.exe','--trace'])
    env = {k:v for k,v in os.environ.items() if not k.startswith('MYLG_')}
    env['MPLCONFIGDIR'] = str(tmp/'mpl')
    env['OPENCV_OPENCL_RUNTIME'] = 'disabled'
    arrival, stats = [], []
    n = (warmup + duration + 1)*hz
    with socket.socket(socket.AF_INET,socket.SOCK_DGRAM) as sink, tempfile.TemporaryFile() as out, tempfile.TemporaryFile() as err:
        sink.bind(('127.0.0.1',0))
        sink.settimeout(10)
        cmd.extend(['--video',clip,'--hz',str(hz),'--port',str(sink.getsockname()[1]),
                    '--studio','--mouth-level','4','--profile',tmp/'unused.json'])
        boot = time.perf_counter()
        with subprocess.Popen(cmd, cwd=root,env=env,stdout=out,stderr=err,stdin=subprocess.DEVNULL,
                              creationflags=subprocess.CREATE_NO_WINDOW |
                              (subprocess.BELOW_NORMAL_PRIORITY_CLASS if native_pair else 0)) as child:
            try:
                for i in range(n):
                    data,addr = sink.recvfrom(256)
                    arrival.append(time.perf_counter())
                    assert len(data)==88
                    sink.sendto(b'OC1',addr)
                    if i in (warmup*hz, (warmup+duration)*hz):
                        stats.append(sample(child))
                if child.wait(timeout=8):
                    raise RuntimeError(f'Sender exit code {child.returncode}')
            except BaseException:
                if child.poll() is None:
                    child.kill()
                    child.wait()
                out.seek(0)
                err.seek(0)
                print(err.read(5000).decode(errors='replace'),file=sys.stderr)
                print(out.read(5000).decode(errors='replace'),file=sys.stderr)
                raise
        out.seek(0)
        trace = [list(map(float,line.split()[1:4])) for line in out if line.startswith(b'TRACE ')]
    assert len(stats)==2 and len(trace)==len(arrival)==n
    dt = stats[-1][0]-stats[0][0]
    cpu = (stats[-1][1]-stats[0][1])/dt
    span = slice(warmup*hz,(warmup+duration)*hz)
    start, ready, done = np.array(trace)[span].T
    end = np.array(arrival)[span]
    assert np.all(end>ready) and np.all(done>ready)
    ms = (end-ready)*1000
    if np.min(ms)<0 or np.max(ms)>1000:
        raise RuntimeError('Timestamp or packet ordering error')
    values = dict(Round=iteration,Version=version,Hz=hz,Packets=len(end),
                  ActiveHz=len(end)/(arrival[span.stop]-arrival[span.start]),
                  Seconds=dt,CPUmsSec=cpu*1000,CPUPercent=cpu*100/os.cpu_count(),
                  WorkingMiB=statistics.mean(s[2] for s in stats),
                  PrivateMiB=statistics.mean(s[3] for s in stats),
                  BGRtoUDPp50ms=np.percentile(ms,50),BGRtoUDPp95ms=np.percentile(ms,95),
                  BGRtoUDPp99ms=np.percentile(ms,99),OverBudget=int((ms > 1000/hz).sum()),
                  BGRtoSendp50ms=np.median(1000*(done-ready)),
                  ReadToUDPp50ms=np.median(1000*(end-start)),FirstPacketMs=(arrival[0]-boot)*1000)
    return {k:round(float(v),5) if isinstance(v,(float,np.floating)) else v for k,v in values.items()}


def main():
    os.environ["OPENCV_OPENCL_RUNTIME"] = "disabled"
    import cv2
    from test_capture145 import write_clip
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('name')
    p.add_argument('--native-pair',action='store_true', help='Compare staged 1.4.7 and 1.4.8 native senders')
    p.add_argument('--hz',type=int,nargs='+',choices=(15,20,30,60),default=[30,60])
    p.add_argument('--rounds',type=int,default=4)
    p.add_argument('--duration',type=int,default=10)
    p.add_argument('--warmup',type=int,default=3)
    args = p.parse_args()
    if not __debug__ or not args.name.replace('-','').isalnum() or min(args.rounds,args.duration,args.warmup)<1:
        p.error('Require checks, fresh name and positive durations')
    cv2.setNumThreads(1)
    with tempfile.TemporaryDirectory(dir=WORK) as folder:
        tmp = Path(folder)
        avi = tmp/'face.avi'
        write_clip(avi)
        reader = cv2.VideoCapture(str(avi))
        images = [reader.read()[1].tobytes() for _ in range(72)]
        reader.release()
        clips = {}
        for hz in args.hz:
            path = clips[hz] = tmp/f'face-{hz}.bgr24'
            with path.open('wb') as raw:
                for n in range((args.warmup+args.duration+1)*hz):
                    raw.write(images[n%len(images)])
        del images
        with (WORK/(args.name+'.csv')).open('x',newline='',encoding='utf8') as csvfile:
            writer = None
            for r in range(1,args.rounds+1):
                order = 1 if r%2 else -1
                for hz in args.hz[::order]:
                    pair = ['1.4.7','1.4.8'] if args.native_pair else ['1.4.5','1.4.6']
                    for version in pair[::order]:
                        row = benchmark(tmp,clips[hz],hz,version,r,args.warmup,args.duration,args.native_pair)
                        if writer is None:
                            writer=csv.DictWriter(csvfile,fieldnames=list(row))
                            writer.writeheader()
                        writer.writerow(row)
                        csvfile.flush()
                        print(row,flush=True)


if __name__=='__main__':
    if sys.argv[1:2]==['--adapter']:
        python_adapter()
    else:
        main()
