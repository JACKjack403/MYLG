"""Measure still intervals in the local 1080p60 OBS fixture, after recording.

This measures change in the encoded image. A stationary pose, a repeated
capture and a stalled renderer can all produce a quiet frame.
"""
import csv
import os
from pathlib import Path
import sys

os.environ['OPENCV_OPENCL_RUNTIME'] = 'disabled'
import cv2


def analyze(path):
    clip = cv2.VideoCapture(str(path), cv2.CAP_FFMPEG, [
        cv2.CAP_PROP_HW_ACCELERATION, cv2.VIDEO_ACCELERATION_NONE,
        cv2.CAP_PROP_N_THREADS, 1])
    count = quiet = streak = peak = peak_end = 0
    previous = None
    try:
        if not clip.isOpened() or abs(clip.get(cv2.CAP_PROP_FPS) - 60) > .1:
            raise ValueError('Expected the local 60 FPS recording')
        while True:
            ok, frame = clip.read()
            if not ok:
                break
            if frame.shape != (1080, 1920, 3):
                raise ValueError('Expected 1080p')
            # Fixed head region at the same destination in both recordings.
            head = cv2.cvtColor(frame[64:624:4, 640:1280:4], cv2.COLOR_BGR2GRAY)
            if previous is not None:
                changed = cv2.countNonZero(cv2.compare(cv2.absdiff(head, previous), 12, cv2.CMP_GT))
                if changed < head.size * .002:
                    quiet += 1
                    streak += 1
                    if streak > peak:
                        peak, peak_end = streak, count
                else:
                    streak = 0
            previous = head
            count += 1
    finally:
        clip.release()
    return count, quiet, peak, peak_end


def main(folder):
    cv2.setNumThreads(1)
    writer = csv.writer(sys.stdout, lineterminator='\n')
    writer.writerow(['Round','Variant','Frames','QuietTransitions','LongestRun','EndFrame'])
    with (folder/'results.csv').open(encoding='utf-8-sig') as stream:
        for row in csv.DictReader(stream):
            case = folder / '{Round}-{Mode}-{Variant}'.format(**row)
            path, = case.glob('*.mkv')
            result = analyze(path)
            if result[0] != int(row['DecodedFrames']):
                raise ValueError('Incomplete recording')
            writer.writerow([row['Round'], row['Variant'], *result])


if __name__ == '__main__':
    main(Path(sys.argv[1]))
