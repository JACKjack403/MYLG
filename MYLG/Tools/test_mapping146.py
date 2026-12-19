r"""Check native mapping against the 1.4.5 Python fallback, no devices or personal profiles.

From MYLG in PowerShell, use the same x64 compiler as the sender:
.\diagnostics\toolchain\bin\clang++.exe -std=c++20 -static -DUNICODE -D_UNICODE -DNOMINMAX -ffp-contract=off -O2 -shared native\tests\MappingTest.cpp native\Mapping.cpp -o diagnostics\MappingTest.dll
.\.venv\Scripts\python.exe -B Tools\test_mapping146.py
"""
import ctypes as ct
import json
import math
from pathlib import Path
import struct
import tempfile

import numpy as np

from calibration import Calibration, valid
from capture import Gaze, pack_pose
from studio import Studio
from test_calibration import sample


ROOT = Path(__file__).resolve().parents[1]
bridge = ct.CDLL(str(ROOT / 'diagnostics' / 'MappingTest.dll'))
bridge.start.argtypes = [ct.c_int, ct.c_wchar_p, ct.c_int, ct.c_int, ct.c_int]
bridge.start.restype = ct.c_void_p
bridge.stop.argtypes = [ct.c_void_p]
bridge.stop.restype = None
bridge.tick.argtypes = [ct.c_void_p, ct.c_double, ct.c_char_p, ct.c_int, ct.POINTER(ct.c_float),
                        ct.c_int, ct.POINTER(ct.c_char_p), ct.POINTER(ct.c_double),
                        ct.POINTER(ct.c_int), ct.POINTER(ct.c_int), ct.POINTER(ct.c_float)]
bridge.tick.restype = ct.c_char_p

rng = np.random.default_rng(146)
channels = list(sample()) + ['mouthFunnel', 'mouthPucker', 'mouthStretchLeft', 'mouthStretchRight',
                             'mouthClose', 'browInnerUp', 'browOuterUpLeft', 'browOuterUpRight',
                             'browDownLeft', 'browDownRight', 'eyeSquintLeft', 'eyeSquintRight',
                             'cheekSquintLeft', 'cheekSquintRight', 'eyeWideLeft', 'eyeWideRight']


def pose(amp=1.):
    a = rng.uniform(-amp, amp, 3)
    (cx, cy, cz), (sx, sy, sz) = np.cos(a), np.sin(a)
    m = np.eye(4, dtype=np.float32, order='F')
    m[:3, :3] = [[cy*cz, sx*sy*cz-cx*sz, cx*sy*cz+sx*sz],
                 [cy*sz, sx*sy*sz+cx*cz, cx*sy*sz-sx*cz],
                 [-sy, sx*cy, cx*cy]]
    m[0, 3] = rng.uniform(-9., 9.)
    m[2, 3] = -rng.uniform(33., 68.)
    return m


class Replay:
    packets = reports = blank = 0

    def __init__(self, root, hz, studio=True, no_gaze=False, legacy=False):
        self.hz, self.studio, self.no_gaze, self.legacy = hz, studio, no_gaze, legacy
        self.cal = Calibration(root / 'py.json' if root else None)
        self.cal.report = lambda *args, **_: self.report.append(' '.join(map(str, args)))
        self.active = self.neutral = None
        self.eyes, self.features = Gaze(hz), Studio(hz)
        self.handle = bridge.start(hz, str(root / 'cpp.json') if root else '', studio, no_gaze, legacy)

    def __enter__(self):
        return self

    def __exit__(self, *_):
        bridge.stop(self.handle)

    def tick(self, now, scores, m, commands=b'', received=True):
        self.report = []
        for c in commands:
            self.cal.command(bytes([c]))
        head = m[:3, :3]
        vals = self.cal.tick(now, scores, head, received)
        if self.active is not self.cal.profile:
            self.active = self.cal.profile
            self.features = Studio(self.hz, self.active)
            self.neutral = np.asarray(self.active['head']) if self.active else None
            self.eyes = Gaze(self.hz)
            if self.active:
                self.eyes.center = self.active['gaze']
        packet = b''
        if scores:
            if self.neutral is None:
                self.neutral = head.copy()
            packet, yaw = pack_pose(head, self.neutral, vals)
            b = dict(scores, eyeBlinkLeft=vals[0], eyeBlinkRight=vals[1])
            if not self.legacy:
                packet += struct.pack('<2f', *((0., 0.) if self.no_gaze else self.eyes.read(b)))
                if self.studio:
                    packet += struct.pack('<13f', *self.features.read(b, m, yaw))
        scores = scores or {}
        n = len(scores)
        keys = (ct.c_char_p * n)(*(k.encode() for k in scores))
        raw = (ct.c_double * n)(*scores.values())
        active, count, out = ct.c_int(), ct.c_int(), (ct.c_float * 22)()
        feedback = bridge.tick(self.handle, now, commands, received,
                               (ct.c_float*16)(*m.ravel()) if scores else None, n, keys, raw,
                               ct.byref(active), ct.byref(count), out).decode()
        context = (self.hz, now, self.cal.status, commands)
        assert active.value == bool(self.cal.guide), context
        assert feedback == ''.join(self.report), (context, feedback, self.report)
        result = bytes(out)[:count.value]
        if result != packet:
            a, b = (np.frombuffer(buf, dtype='<f') for buf in [packet, result])
            raise AssertionError((context, a, b, a-b))
        Replay.reports += bool(feedback)
        Replay.packets += bool(packet)
        Replay.blank += not packet


def exercise(r, skip=False):
    for i in range(30*r.hz):
        g = r.cal.guide
        cmd = b'C' if i == 0 else b'S' if skip and g.step in (2, 3) else b''
        scores = sample(g)
        scores.update(browInnerUp=float(rng.random()), eyeWideRight=.04)
        r.tick(i/r.hz, scores, pose(.01), cmd)
        if not r.cal.guide:
            return
    raise AssertionError('Guide stuck')


def verify(root, hz):
    py, cpp = root / 'py.json', root / 'cpp.json'
    with Replay(root, hz) as r:
        exercise(r, skip=hz == 20)
        assert r.cal.status == 'saved'
    p = json.loads(cpp.read_bytes())
    assert valid(p) and p == json.loads(py.read_bytes())
    original = cpp.read_bytes()

    with Replay(root, hz) as r:
        assert r.cal.status == 'loaded'
        for i in range(9):
            r.tick(i/hz, sample(), pose(), str(i).encode())
        # The guide must pause for a missing face or receiver.
        for i in range(8*hz):
            r.tick(1+i/hz, sample() if i%2 else None, pose(), b'C' if i == 0 else b'', not i%2)
        assert r.cal.guide.elapsed == 0
        for i in range(8*hz):
            r.tick(9+i/hz, sample(), pose())
        assert r.cal.guide.step == 1 and r.cal.guide.retry
        for i in range(3):
            r.tick(17+i, dict(sample(), eyeBlinkLeft=.72, eyeBlinkRight=.66), pose())
            r.tick(17+i+.3, sample(), pose())
        assert r.cal.guide.step == 2
        for i, cmd in enumerate((b'X', b'C', b'N', b'M')):
            r.tick(21+i, sample(), pose(), cmd)
        assert r.cal.status == 'cancelled' and cpp.read_bytes() == original

    for profile in (root, None):
        for flags in [(1,0,0), (1,1,0), (0,0,0), (1,0,1)]:
            with Replay(profile, hz, *flags) as r:
                for i in range(hz*4):
                    b = dict(zip(channels, map(float, rng.random(len(channels), dtype=np.float32))))
                    m = pose()
                    if i % 23 == 0:
                        m[2, 3] = np.nan
                    r.tick(i/hz, b if i%11 else None, m, str(i%9).encode() if i%4 == 0 else b'')
    p.pop('expressionFloor')
    for path in (py, cpp):
        extended = dict(p, device={'info': ['相机 "1"', True, False, 1, None, {}]})
        path.write_text(json.dumps(extended).replace('"gaze"', r'"\u0067aze"'))
    with Replay(root, hz) as r:
        for i in range(2*hz):
            r.tick(i/hz, sample(), pose())
        r.tick(3, sample(), pose(), b'R')
        r.tick(4, sample(), pose())
        assert not py.exists() and not cpp.exists()
    for bad in ('{', 'null', '{"version":1}', '{"floor":[0]}', json.dumps(dict(p, speech=math.nan)),
                json.dumps(dict(p, expressionFloor=[1.])), json.dumps(dict(p, head=np.ones((3,3)).tolist()))):
        for path in (py, cpp):
            path.write_text(bad)
        with Replay(root, hz) as r:
            r.tick(0, sample(), pose())
            assert r.cal.status == 'invalid'
        py.unlink()
        cpp.unlink()

    # An unwritable target must not be replaced or leave a stale temp file.
    py.mkdir(parents=True)
    cpp.mkdir(parents=True)
    with Replay(root, hz) as r:
        exercise(r)
        assert r.cal.status == 'error'
        assert set(root.iterdir()) == {py, cpp} and cpp.is_dir()
    print(f'PASS {hz} Hz exact poses, expressions, gaze, protocol lengths, mouth levels, calibration and profiles')


if __name__ == '__main__':
    if not __debug__:
        raise RuntimeError('Run without -O')
    with tempfile.TemporaryDirectory() as folder:
        for hz in (15, 20, 30, 60):
            verify(Path(folder) / f'测试 {hz}', hz)
    print(f'PASS {Replay.packets} byte-identical UDP payloads, {Replay.blank} blank frames, {Replay.reports} identical CAL messages')
