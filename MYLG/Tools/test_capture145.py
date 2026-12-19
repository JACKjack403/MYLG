"""Compare two capture senders at fixed timestamps, without a camera or socket.

Run with the candidate's venv and pass the reference MYLG directory. Example:
  .venv/Scripts/python.exe -B Tools/test_capture145.py ../../MYLG-VTuber-Studio/MYLG
"""
import contextlib
import hashlib
import io
import json
import math
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import time
from types import SimpleNamespace
from unittest.mock import patch


HERE = Path(__file__).resolve()
N, LOST, BACK = 72, 22, 48
CASES = [
    (15, '--studio', False), (20, '--studio', True),
    (30, '--studio', False), (60, '--studio', True),
    (30, '--studio --no-gaze', True), (30, '', False), (30, '--legacy', False),
    (15, '--studio', True), (60, '--studio', False),
]


def write_clip(path):
    import cv2
    import numpy as np
    sample = Path(cv2.__file__).resolve().parents[1] / 'matplotlib/mpl-data/sample_data/grace_hopper.jpg'
    source = cv2.resize(cv2.imread(str(sample)), (409, 480))
    source = cv2.copyMakeBorder(source, 0, 0, 115, 116, cv2.BORDER_CONSTANT)
    writer = cv2.VideoWriter(str(path), cv2.VideoWriter_fourcc(*'MJPG'), 60, (640, 480))
    assert writer.isOpened()
    try:
        for i in range(N + LOST + BACK):
            m = cv2.getRotationMatrix2D((320, 240), 15 * math.sin(i / 8), 1)
            writer.write(np.zeros_like(source) if N <= i < N + LOST
                         else cv2.warpAffine(source, m, (640, 480)))
    finally:
        writer.release()


def fallback(mp, reader):
    """Recover a failed conversion without rerunning a detector timestamp."""
    import capture_compact as compact
    import cv2
    model = HERE.with_name('face_landmarker.task')
    vision = mp.tasks.vision
    options = vision.FaceLandmarkerOptions(
        mp.tasks.BaseOptions(model_asset_path=str(model)), running_mode=vision.RunningMode.VIDEO,
        output_face_blendshapes=True, output_facial_transformation_matrixes=True)
    try:
        ok, frame = reader.read()
        assert ok
    finally:
        reader.release()
    image = mp.Image(image_format=mp.ImageFormat.SRGB, data=cv2.cvtColor(frame, cv2.COLOR_BGR2RGB))
    with vision.FaceLandmarker.create_from_options(options) as tracker:
        for env in ({'MYLG_COMPACT_FACE': '0'}, {'MYLG_CAPTURE_COMPAT': '1'}):
            with patch.dict(os.environ, env):
                assert compact.video_detector(tracker, model) == tracker.detect_for_video
        assert compact.video_detector(tracker, HERE) == tracker.detect_for_video
        with patch.dict(compact._FILES, {'c/libmediapipe.dll': 'wrong digest'}):
            assert compact.video_detector(tracker, model) == tracker.detect_for_video
        for n, mode in enumerate(('error', 'mismatch')):
            detector = compact.video_detector(tracker, model)
            original = detector.unpack

            def inject(view):
                if view.face_landmarks_count:
                    return original(view)
                if mode == 'error':
                    raise ValueError('test parser error')
                result = original(view)
                result.face_blendshapes[0][0].score = -123.
                return result

            detector.unpack = inject
            with patch.object(detector, 'release', wraps=detector.release) as release:
                result = detector(image, n * 100)
                assert not detector.active
                assert len(result.face_landmarks[0]) == 478
                assert result.face_blendshapes[0][0].score != -123.
                assert len(detector(image, n * 100 + 33).face_landmarks[0]) == 478
                release.assert_called_once()


def replay(tools, temp, candidate):
    sys.path.insert(0, str(tools))
    import capture_runtime
    capture_runtime.load_mediapipe()
    import capture
    import test_calibration
    assert Path(capture.__file__).resolve().parent == tools
    if candidate:
        assert 'matplotlib' not in sys.modules and 'sounddevice' not in sys.modules
    real_detector = capture.video_detector
    real_reader = capture.cv2.VideoCapture
    if candidate:
        fallback(capture.mp, real_reader(str(temp / 'face.avi')))
    packets, profiles, scans = [], {}, []
    index = -1

    class Clip:
        def __init__(self, name):
            assert name == str(temp / 'face.avi')
            self.reader = real_reader(name)
            self.release = self.reader.release
            self.isOpened = self.reader.isOpened

        def read(self):
            nonlocal index
            index += 1
            return self.reader.read()

    def detector(tracker, model):
        chosen = real_detector(tracker, model)

        def checked(image, stamp):
            assert stamp == round(index * 1000 / hz)
            scans.append(index)
            result = chosen(image, stamp)
            if candidate:
                assert chosen.active and chosen.checked, 'unexpected parser fallback'
            return result
        return checked

    def send(packet, destination):
        assert destination == ('127.0.0.1', 0)
        expected = 28 if '--legacy' in flags else 88 if '--studio' in flags else 36
        assert len(packet) == expected
        packets.append((index, packet.hex()))

    def clock():
        return (round(index * 1000 / hz) + .1) / 1000 if index >= 0 else 0.

    capture.cv2.VideoCapture = Clip
    capture.video_detector = detector
    capture.time = SimpleNamespace(perf_counter=clock, process_time=time.process_time,
                                   sleep=lambda _: None)
    sink = SimpleNamespace(bind=lambda _: None, sendto=send)
    capture.socket = SimpleNamespace(AF_INET=2, SOCK_DGRAM=2, socket=lambda *_: contextlib.nullcontext(sink))
    capture.select = SimpleNamespace(select=lambda *_: ([], [], []))

    runs = []
    for hz, flags, calibrated in CASES:
        index = -1
        packets, scans = [], []
        sys.argv = ['capture.py', '--video', str(temp / 'face.avi'), '--port', '0',
                    '--hz', str(hz), *flags.split()]
        with contextlib.redirect_stdout(io.StringIO()):
            if calibrated:
                profile = temp / f'{candidate}-{hz}.json'
                cal = capture.Calibration(profile)
                test_calibration.exercise(cal, hz)
                assert cal.status == 'saved'
                profiles[hz] = profile.read_text(encoding='utf8')
                sys.argv.extend(['--profile', str(profile)])
            capture.run()
        assert index == N + LOST + BACK
        assert [n for n, _ in packets] == [i for i in range(index) if not N <= i < N + LOST]
        runs.append((packets, scans))
    return json.dumps([profiles, runs])


def compare(reference):
    source = reference.resolve() / 'Tools'
    assert source != HERE.parent
    assert (source / 'face_landmarker.task').read_bytes() == (HERE.parent / 'face_landmarker.task').read_bytes()
    env = {k: v for k, v in os.environ.items() if not k.startswith('MYLG_')}
    with tempfile.TemporaryDirectory() as folder:
        write_clip(Path(folder) / 'face.avi')
        results = []
        for tools in (source, HERE.parent):
            data = subprocess.check_output([sys.executable, '-B', str(HERE), str(tools), folder],
                                           env=env, timeout=120)
            results.append(json.loads(data))
    assert results[0][0] == results[1][0], 'calibration data changed'
    print('PASS startup, explicit opt-outs, model/DLL checks, parser recovery and calibration')
    for case, base, test in zip(CASES, results[0][1], results[1][1], strict=True):
        assert base[1] == test[1], f'{case}: changed inference timestamps'
        assert base[0] == test[0], f'{case}: motion packet mismatch'
        digest = hashlib.sha256(b''.join(bytes.fromhex(data) for _, data in test[0])).hexdigest()
        print(f'PASS {case}: {len(test[0])} identical packets, {LOST} blank frames, recovery, {digest}')


if __name__ == '__main__':
    if not __debug__:
        raise RuntimeError('Run without -O')
    if len(sys.argv) == 3:
        root = Path(sys.argv[1])
        print(replay(root, Path(sys.argv[2]), root == HERE.parent))
    elif len(sys.argv) == 2:
        compare(Path(sys.argv[1]))
    else:
        raise SystemExit('Pass the reference MYLG directory as the only argument')
