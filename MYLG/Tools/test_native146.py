"""Run both real landmarker pipelines with identical pixels and timestamps.

Pass the 1.4.5 MYLG source directory. Only disposable calibration files and
loopback sockets are used, never physical cameras or user profiles.
"""
import argparse
import hashlib
import json
import math
import os
from pathlib import Path
import socket
import struct
import subprocess
import sys
import tempfile
import threading

from test_capture145 import CASES, N, LOST, BACK, write_clip


HERE = Path(__file__).resolve().parent
EXE = HERE / 'MYLG Capture.exe'


def collect(exe, args):
    packets = []
    done = threading.Event()
    with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as sock:
        sock.bind(('127.0.0.1', 0))
        sock.settimeout(.12)

        def read():
            while True:
                try:
                    packets.append(sock.recv(512))
                except TimeoutError:
                    if done.is_set():
                        return

        th = threading.Thread(target=read)
        th.start()
        try:
            result = subprocess.run([exe, *args, '--port', str(sock.getsockname()[1])],
                                    timeout=40, capture_output=True, creationflags=subprocess.CREATE_NO_WINDOW)
            if result.returncode:
                raise RuntimeError(result.stderr.decode(errors='replace'))
        finally:
            done.set()
            th.join()
    trace = [s.split() for s in result.stdout.decode('ascii').splitlines() if s.startswith('TRACE ')]
    scans = [n for n, line in enumerate(trace) if int(line[5])]
    indices = [n for n, line in enumerate(trace) if int(line[6])]
    assert len(trace)==N+LOST+BACK and len(indices)==len(packets)==N+BACK
    return scans, list(zip(indices, packets, strict=True)), trace


def check(source, exe):
    import cv2

    if not __debug__:
        raise RuntimeError('Do not disable assertions')
    assert all((source / 'Tools' / f).read_bytes()==(HERE / f).read_bytes() for f in
               ['face_landmarker.task', 'capture.py', 'calibration.py', 'capture_runtime.py',
                'capture_compact.py', 'studio.py', 'capture_preview.py'])
    with tempfile.TemporaryDirectory(prefix='MYLG 复测 ') as temp:
        tmp = Path(temp)
        avi = tmp/'face.avi'
        raw = tmp/'same pixels.bgr24'
        write_clip(avi)
        clip = cv2.VideoCapture(str(avi))
        with raw.open('wb') as f:
            while True:
                ok, image = clip.read()
                if not ok:
                    break
                assert image.shape == (480,640,3)
                f.write(image)
        clip.release()
        assert raw.stat().st_size == (N+LOST+BACK)*640*480*3
        data = subprocess.check_output([sys.executable, '-B', HERE/'test_capture145.py',
                                        source / 'Tools', tmp], timeout=140,
                                        env={k:v for k,v in os.environ.items() if not k.startswith('MYLG_')})
        profiles, oracle = json.loads(data)
        worst, exact, count = 0., 0, 0
        for (hz, flags, calibrated), (baseline, expected_scans) in zip(CASES,oracle,strict=True):
            args = ['--video',raw,'--fixed-clock','--trace','--hz',str(hz),*flags.split()]
            if calibrated:
                path = tmp/f'校准 {hz}.json'
                path.write_text(profiles[str(hz)], encoding='utf8')
                args.extend(['--profile',path])
            scans, received, trace = collect(exe, args)
            assert scans==expected_scans, (hz, flags, sorted(set(scans)^set(expected_scans)))
            assert all(int(trace[n][4])==round(1000*n/hz) for n in scans)
            equal = 0
            for (ref_index, packet), (index, output) in zip(baseline,received,strict=True):
                expected = bytes.fromhex(packet)
                assert index==ref_index and len(output)==len(expected)
                if output==expected:
                    equal += 1
                else:
                    fmt = '<%df' % (len(output)//4)
                    diffs = [abs(x-y) for x,y in zip(struct.unpack(fmt,expected),struct.unpack(fmt,output))]
                    assert all(math.isfinite(d) for d in diffs)
                    worst = max(worst,max(diffs))
                    if count-exact<3 and equal<3:
                        print('Mismatch',hz,flags,index,'max delta',max(diffs),'channel',diffs.index(max(diffs)))
            exact += equal
            count += len(received)
            digest = hashlib.sha256(b''.join(b for _,b in received)).hexdigest()
            print(f'{hz}Hz {flags} calibrated={calibrated} identical={equal}/{len(received)} blank={LOST} recovery=OK {digest}',flush=True)
        print(f'Native vs Python identical packets={exact}/{count} blank={len(CASES)*LOST} max absolute delta={worst}')
        assert exact==count, 'non-identical packets'


if __name__=='__main__':
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('source',type=Path)
    p.add_argument('--exe',type=Path,default=EXE)
    args = p.parse_args()
    check(args.source.resolve(),args.exe.resolve())
