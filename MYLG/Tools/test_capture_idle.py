"""Check empty-frame caching and recovery with real MediaPipe and no camera."""
import contextlib
import io
import os
from pathlib import Path
import sys
from types import SimpleNamespace
from unittest.mock import patch

import cv2
import matplotlib
import numpy as np

import capture
from calibration import Guide


def replay(frames, compat=False, calibrating=False):
    # A fixed 20 Hz clock makes the detector's temporal filtering reproducible.
    scans, poses, previews = [], [], []
    index = -1

    def read():
        nonlocal index
        index += 1
        return (True, frames[index].copy()) if index < len(frames) else (False, None)

    def detector(tracker, _model):
        def detect(image, timestamp):
            scans.append(index)
            return tracker.detect_for_video(image, timestamp)
        return detect

    reader = SimpleNamespace(isOpened=lambda: True, read=read, release=lambda: None)
    sink = SimpleNamespace(sendto=lambda data, addr: poses.append((index, data)))
    clock = SimpleNamespace(perf_counter=lambda: max(0, index) * .05,
                            process_time=lambda: 0., sleep=lambda _: None)
    cal = capture.Calibration(None)
    if calibrating:
        cal.guide = Guide()
    with (
        patch.dict(os.environ, MYLG_CAPTURE_COMPAT=str(int(compat))),
        patch.object(sys, 'argv', ['capture.py', '--video', 'replay', '--studio', '--hz', '20']),
        patch.object(capture, 'time', clock),
        patch.object(capture, 'video_detector', detector),
        patch.object(capture, 'Calibration', return_value=cal),
        patch.object(capture.socket, 'socket', return_value=contextlib.nullcontext(sink)),
        patch.object(cv2, 'VideoCapture', return_value=reader),
        patch.object(capture.Viewfinder, 'submit', lambda *_: previews.append(index)),
        contextlib.redirect_stdout(io.StringIO()),
    ):
        capture.run()
    assert previews == list(range(len(frames)))
    return scans, poses


if __name__ == '__main__':
    sample = Path(matplotlib.get_data_path()) / 'sample_data/grace_hopper.jpg'
    face = cv2.resize(cv2.imread(str(sample)), (409, 480))
    face = cv2.copyMakeBorder(face, 0, 0, 115, 116, cv2.BORDER_CONSTANT)
    blank = np.zeros_like(face)
    changed = blank.copy()
    changed[-1, -1, 2] = 1
    frames = [face] * 4 + [blank] * 4 + [changed] * 12 + [face] * 4
    full, reference = replay(frames, compat=True)
    scans, poses = replay(frames)
    assert full == list(range(len(frames)))
    assert scans[:7] == [0, 1, 2, 3, 4, 5, 8]  # Loss, full search, one-byte change.
    assert 13 <= scans[7] <= 14 and 18 <= scans[8] <= 19
    assert poses == reference and [i for i, _ in poses] == [0, 1, 2, 3, 20, 21, 22, 23]
    assert replay([blank] * 10, calibrating=True)[0] == list(range(10))
    print('PASS: identical poses, immediate recovery, periodic rescan, preview and calibration')
