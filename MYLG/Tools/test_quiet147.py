"""Exercise the subscriber lifecycle on both real backends with a file fixture."""
import argparse
import os
from pathlib import Path
import socket
import subprocess
import tempfile
import threading


def check(root, clip, native):
    cmd = ([root/'Tools/MYLG Capture.exe'] if native else
           [root/'.venv/Scripts/python.exe', '-B', '-u', 'Tools/capture.py'])
    with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as sink, tempfile.TemporaryDirectory() as tmp:
        sink.bind(('127.0.0.1', 0))
        sink.settimeout(7)
        cmd += ['--video', clip, '--port', str(sink.getsockname()[1]), '--hz', '30', '--studio',
                '--watch-pid', str(os.getpid()), '--stop-on-eof', '--profile', Path(tmp)/'test.json']
        with subprocess.Popen(cmd, cwd=root, stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                              creationflags=subprocess.CREATE_NO_WINDOW) as proc:
            reports = []
            def collect():
                for line in proc.stdout:
                    if line.startswith((b'INPUT ', b'CAL ', b'PREVIEW ')):
                        reports.append(line.split()[0])
            reader = threading.Thread(target=collect)
            reader.start()

            def frames(n):
                for _ in range(n):
                    packet, addr = sink.recvfrom(256)
                    assert len(packet) == 88
                    sink.sendto(b'OC1', addr)

            try:
                frames(21)
                assert {b'INPUT', b'CAL'} <= set(reports), reports
                for _ in range(2):
                    proc.stdin.write(b'HNQ')
                    proc.stdin.flush()
                    frames(6)  # allow in-flight lines to drain
                    start = len(reports)
                    frames(38)
                    assert len(reports) == start, reports[start:]
                    proc.stdin.write(b'UP')
                    proc.stdin.flush()
                    frames(12)
                    assert set(reports[start:]) == {b'INPUT', b'CAL', b'PREVIEW'}, reports[start:]
                proc.stdin.close()
                assert proc.wait(timeout=6) == 0
            finally:
                if proc.poll() is None:
                    proc.kill()
                reader.join(timeout=5)
                assert not reader.is_alive()
    print('PASS', 'native' if native else 'python', '133 packets, two quiet intervals and restores, EOF')


if __name__ == '__main__':
    base = Path(__file__).resolve().parents[1]
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--runtime', type=Path, default=base)
    parser.add_argument('--clip', type=Path, default=base/'diagnostics/compare14/pose.avi')
    args = parser.parse_args()
    if not __debug__ or not args.clip.is_file():
        parser.error('Enable assertions and provide the staged replay')
    for backend in (True, False):
        check(args.runtime.resolve(), args.clip.resolve(), backend)
