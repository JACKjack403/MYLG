"""Synthetic blendshapes and the actual MediaPipe model. No camera required."""
import socket
import struct
import subprocess
import sys
from pathlib import Path
from capture import Gaze


def sample(x=0., y=0., blink=0.):
    return dict(eyeBlinkLeft=blink, eyeBlinkRight=blink,
                eyeLookOutLeft=max(0, x), eyeLookInLeft=max(0, -x),
                eyeLookOutRight=max(0, -x), eyeLookInRight=max(0, x),
                eyeLookUpLeft=max(0, y), eyeLookUpRight=max(0, y),
                eyeLookDownLeft=max(0, -y), eyeLookDownRight=max(0, -y))


for rate in (15, 20, 30, 60):
    gaze = Gaze(rate)
    for _ in range(rate):
        gaze.read(sample(.7, -.4, 1))
    assert gaze.center is None
    for _ in range(rate):
        assert gaze.read(sample(.07, -.09)) == (0, 0)
    assert gaze.read(sample(.09, -.1)) == (0, 0)
    assert gaze.read(sample(.8, -.8)) == (1, -1)
    assert gaze.read(sample(-.8, .8)) == (-1, 1)
    assert gaze.read(sample(.8, -.8, 1)) == (0, 0)
print('PASS: neutral, dead zone, signed limits and blink at four capture rates')

for legacy in (False, True):
    with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as receiver:
        receiver.bind(('127.0.0.1', 0))
        receiver.settimeout(1)
        cmd = [sys.executable, str(Path(__file__).with_name('test_capture.py')),
               str(receiver.getsockname()[1]), '30', '--hz', '30']
        subprocess.run(cmd + (['--legacy'] if legacy else []), check=True, timeout=30)
        fmt = '<7f' if legacy else '<9f'
        packets = [struct.unpack(fmt, receiver.recv(256)) for _ in range(30)]
        if not legacy:
            eyes = [v for p in packets for v in p[7:]]
            assert all(-1 <= v <= 1 for v in eyes)
            print('Sample gaze range', min(eyes), max(eyes))
        print('PASS:', len(packets), 'packets x', struct.calcsize(fmt), 'bytes')
