"""Optional local viewfinder. Pose packets never enter this queue."""
import base64
from collections import deque
import sys
import threading

import cv2


def _jpeg(frame):
    size = (336, max(1, round(336 * frame.shape[0] / frame.shape[1])))
    small = cv2.flip(cv2.resize(frame, size, interpolation=cv2.INTER_AREA), 1)
    ok, jpg = cv2.imencode('.jpg', small, [cv2.IMWRITE_JPEG_QUALITY, 72])
    if ok:
        return 'PREVIEW ' + base64.b64encode(jpg).decode('ascii')


class Viewfinder:
    """Start one writer on first preview. Serialize all subsequent pipe lines."""
    def __init__(self):
        self.stream = sys.stdout
        self.changed = threading.Condition()
        self.worker = None
        self.frame = None
        self.lines = deque(maxlen=32)
        self.enabled = self.closed = False
        self.epoch = 0
        self.due = 0

    def show(self, enabled):
        with self.changed:
            self.epoch += 1
            self.enabled = enabled and not self.closed
            self.frame = None
            self.due = 0

    def submit(self, now, frame):
        # VideoCapture.read() returns a fresh array. The sender never mutates
        # it afterwards, so the worker can own this reference without copying.
        if not self.enabled or now < self.due:
            return
        with self.changed:
            if not self.enabled or self.closed:
                return
            if self.worker is None:
                self.worker = threading.Thread(target=self._write, name='MYLG preview', daemon=True)
                self.worker.start()
            self.frame = frame
            self.due = now + .16
            self.changed.notify()

    def report(self, *fields, flush=True):
        # Only the capture loop calls report/submit. Once preview starts, no
        # writes on that loop can interleave with JPEGs or wait on a slow pipe.
        if self.worker is None:
            print(*fields, file=self.stream, flush=flush)
            return
        with self.changed:
            if not self.closed:
                self.lines.append(' '.join(map(str, fields)))
                self.changed.notify()

    def _write(self):
        try:
            while True:
                with self.changed:
                    self.changed.wait_for(lambda: self.closed or self.lines or self.frame is not None)
                    if self.lines:
                        line = self.lines.popleft()
                        frame = None
                    elif self.closed:
                        return
                    else:
                        frame, self.frame = self.frame, None
                        epoch = self.epoch
                if frame is not None:
                    try:
                        line = _jpeg(frame)
                    except cv2.error:
                        continue
                    finally:
                        del frame
                    with self.changed:
                        if not line or self.closed or epoch != self.epoch:
                            del line
                            continue
                print(line, file=self.stream, flush=True)
                del line
        except (OSError, ValueError):
            # The launcher can disappear while a line is being written.
            self.close()

    def close(self):
        with self.changed:
            self.enabled = False
            self.closed = True
            self.frame = None
            self.changed.notify()
        if self.worker and self.worker is not threading.current_thread():
            self.worker.join(timeout=.25)
