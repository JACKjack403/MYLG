"""Optional camera sender. Started explicitly, never launched by Unity."""
import argparse
import math
import os
from pathlib import Path
import queue
import select
import socket
import struct
import sys
import threading
import time

if __name__ == '__main__':
    # NumPy frames and the CPU model need no OpenCL device discovery.
    os.environ['OPENCV_OPENCL_RUNTIME'] = 'disabled'
    from capture_runtime import load_mediapipe
    mp = load_mediapipe()
else:
    import mediapipe as mp

import cv2
import numpy as np
from calibration import Calibration, gaze_pair
from capture_compact import video_detector
from capture_preview import Viewfinder
from studio import Studio


def pack_pose(head, neutral, values):
    r = head @ neutral.T
    # In the portrait rig a positive local X rotation lowers the chin.
    # MediaPipe's calibrated pitch has the same sign. Mirror only yaw.
    pitch = math.degrees(math.atan2(r[2, 1], r[2, 2]))
    yaw = math.degrees(math.atan2(-r[2, 0], math.hypot(r[2, 1], r[2, 2])))
    roll = math.degrees(math.atan2(r[1, 0], r[0, 0]))
    return struct.pack('<7f', pitch, -yaw, roll, *values), yaw


class Gaze:
    """Fuse anatomical directions before normalizing. Positive = screen right/up."""
    def __init__(self, hz):
        self.count = max(5, round(hz * .45))
        self.samples = []
        self.center = None

    def read(self, b):
        if max(b['eyeBlinkLeft'], b['eyeBlinkRight']) > .45:
            return 0., 0.  # Receiver holds the last open-eye direction.
        x, y = gaze_pair(b)
        if self.center is None:
            self.samples.append((x, y))
            if len(self.samples) >= self.count:
                self.center = np.median(self.samples, axis=0)
                self.samples.clear()
            return 0., 0.

        def axis(d, dead, span):
            return math.copysign(min(1., max(0., abs(d) - dead) / span), d)
        return axis(x-self.center[0], .035, .42), axis(y-self.center[1], .045, .36)


def watch_processes(pids, preview, commands, control_pipe=False):
    """Release the webcam even if the launcher or Unity closes unexpectedly."""
    import ctypes
    from ctypes import wintypes
    kernel = ctypes.WinDLL('kernel32', use_last_error=True)
    kernel.OpenProcess.argtypes = [wintypes.DWORD, wintypes.BOOL, wintypes.DWORD]
    kernel.OpenProcess.restype = wintypes.HANDLE
    kernel.WaitForMultipleObjects.argtypes = [wintypes.DWORD, ctypes.POINTER(wintypes.HANDLE),
                                             wintypes.BOOL, wintypes.DWORD]
    kernel.CloseHandle.argtypes = [wintypes.HANDLE]
    handles = []
    stop = threading.Event()

    def request_stop():
        stop.set()
        preview.show(False)
        time.sleep(2)  # Driver may be stuck in read() after a USB disconnect.
        os._exit(0)

    if pids:
        if len(pids) > 64:
            raise SystemExit('Too many session processes')
        for pid in pids:
            handle = kernel.OpenProcess(0x100000, False, pid)  # SYNCHRONIZE only
            if not handle:
                for h in handles:
                    kernel.CloseHandle(h)
                raise SystemExit('Session already closed')
            handles.append(handle)

        def monitor():
            try:
                array = (wintypes.HANDLE * len(handles))(*handles)
                kernel.WaitForMultipleObjects(len(handles), array, False, 0xffffffff)
            finally:
                for h in handles:
                    kernel.CloseHandle(h)
                request_stop()
        threading.Thread(target=monitor, daemon=True).start()

    if control_pipe:
        # The launcher owns this session's stdin pipe. Closing it toggles
        # capture off without closing Unity, including under the venv shim.
        def wait_for_close():
            try:
                while True:
                    command = os.read(sys.stdin.fileno(), 1)
                    if not command:
                        break
                    if command in (b'P', b'H'):
                        preview.show(command == b'P')
                    else:
                        commands.put(command)
            finally:
                request_stop()
        threading.Thread(target=wait_for_close, daemon=True).start()
    return stop


def run():
    parser = argparse.ArgumentParser()
    source = parser.add_mutually_exclusive_group()
    source.add_argument('--camera', type=int, default=0)
    source.add_argument('--video', type=Path, help='Replay a local test clip without opening a camera')
    parser.add_argument('--port', type=int, default=39540)
    parser.add_argument('--profile', type=Path, help='Per-device calibration JSON from the launcher')
    parser.add_argument('--mouth-level', type=int, choices=range(9), default=4)
    parser.add_argument('--studio', action='store_true', help='Send MYLG 1.2 expression and torso channels')
    parser.add_argument('--no-gaze', action='store_true')
    parser.add_argument('--legacy', action='store_true', help='Send 1.0 seven-float packets')
    parser.add_argument('--hz', type=int, choices=(15, 20, 30, 60), default=15)
    parser.add_argument('--watch-pid', action='append', type=int, default=[])
    parser.add_argument('--stop-on-eof', action='store_true')
    parser.add_argument('--preview-window', type=int, help='Windows preview window handle. Stop on close or after 90 seconds.')
    args = parser.parse_args()
    preview = Viewfinder()
    commands = queue.SimpleQueue()
    cal = Calibration(args.profile, args.mouth_level)
    cal.report = preview.report
    stop = (watch_processes(args.watch_pid, preview, commands, args.stop_on_eof)
            if args.watch_pid or args.stop_on_eof else threading.Event())
    if args.preview_window:
        import ctypes
        window_open = ctypes.windll.user32.IsWindow
        window_open.argtypes = [ctypes.c_void_p]
        if not window_open(args.preview_window):
            raise SystemExit('Preview window unavailable')
    model = Path(__file__).with_name('face_landmarker.task')
    if not model.is_file():
        raise SystemExit('Missing Tools/face_landmarker.task')
    cv2.setNumThreads(1)
    vision = mp.tasks.vision
    # On Windows some MediaPipe builds cannot open a non-ASCII model path.
    # Keep the file-backed path for installations that can use it directly.
    base = (mp.tasks.BaseOptions(model_asset_buffer=model.read_bytes())
            if sys.platform == 'win32' and not str(model).isascii()
            else mp.tasks.BaseOptions(model_asset_path=str(model)))
    options = vision.FaceLandmarkerOptions(
        base_options=base,
        running_mode=vision.RunningMode.VIDEO, num_faces=1,
        output_face_blendshapes=True, output_facial_transformation_matrixes=True)
    with vision.FaceLandmarker.create_from_options(options) as tracker, \
            socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as udp:
        if stop.is_set():
            return
        detect = video_detector(tracker, model)
        camera = (cv2.VideoCapture(str(args.video)) if args.video
                  else cv2.VideoCapture(args.camera, cv2.CAP_DSHOW))
        try:
            if not camera.isOpened():
                raise SystemExit('Video input unavailable')
            if not args.video:
                camera.set(cv2.CAP_PROP_FRAME_WIDTH, 640)
                camera.set(cv2.CAP_PROP_FRAME_HEIGHT, 480)
                camera.set(cv2.CAP_PROP_FPS, args.hz)
                print('Camera active. Face forward for calibration. Ctrl+C to stop.', flush=True)
            print(f'Target={args.hz}Hz', flush=True)
            neutral = None
            gaze = Gaze(args.hz)
            active = None
            studio = Studio(args.hz)
            receipt = -math.inf
            destination = ('127.0.0.1', args.port)
            if args.profile:
                udp.bind(('127.0.0.1', 0))
            start = time.perf_counter()
            due = start
            sent = frames = 0
            inference_ms = []
            cpu_start = time.process_time()
            last_timestamp = -1
            optimize = os.environ.get('MYLG_CAPTURE_COMPAT') != '1'
            empty_frame = None
            rgb = None
            retry_at = 0.
            tracking = False
            report_at = start + 3
            next_status = start
            samples = []
            while not stop.is_set():
                if args.preview_window:
                    now = time.perf_counter()
                    if not window_open(args.preview_window) or now-start >= 90:
                        preview.report(f'Preview ended. frames={frames}, tracked={sent}')
                        return
                    if now >= report_at:
                        bounds = ''
                        if samples:
                            values = np.array(samples)
                            bounds = f' min={values.min(0).round(2)} max={values.max(0).round(2)}'
                        preview.report(f'{now-start:.1f}s frames={frames} tracked={sent} recent={len(samples)}{bounds}')
                        samples.clear()
                        report_at = now + 3
                delay = due - time.perf_counter()
                if delay > 0:
                    time.sleep(delay)
                    if stop.is_set():
                        break
                due = max(due + 1 / args.hz, time.perf_counter() + .5 / args.hz)
                ok, frame = camera.read()
                if not ok:
                    if args.video and frames:
                        elapsed = time.perf_counter() - start
                        preview.report(f'Frames={frames}, sent={sent}, elapsed={elapsed:.2f}s, rate={frames/elapsed:.2f}Hz')
                        preview.report(f'CPU seconds={time.process_time()-cpu_start:.2f}')
                        preview.report('Inference p50/p95 ms:', np.percentile(inference_ms, [50, 95]).round(2))
                        return
                    raise SystemExit('Camera disconnected')
                frames += 1
                if stop.is_set():
                    return
                if args.preview_window and frames == 1:
                    print(f'Input {frame.shape} brightness={frame.mean():.1f} contrast={frame.std():.1f}',flush=True)
                if frame.shape[1] > 640:
                    frame = cv2.resize(frame, (640, round(640 * frame.shape[0] / frame.shape[1])))
                # Keep reading and previewing every frame. Only reuse an empty
                # result for a byte-identical input, and never during calibration.
                if (empty_frame is not None and cal.guide is None and time.perf_counter() < retry_at
                        and frame.shape == empty_frame.shape and cv2.norm(frame, empty_frame, cv2.NORM_INF) == 0):
                    before = None
                    face_found = False
                else:
                    empty_frame = None
                    # Keep the original BGR frame independent for the preview
                    # worker and the empty-frame cache. Only this loop owns RGB.
                    rgb = cv2.cvtColor(frame, cv2.COLOR_BGR2RGB, dst=rgb)
                    image = mp.Image(image_format=mp.ImageFormat.SRGB, data=rgb)
                    if not optimize:
                        rgb = None
                    last_timestamp = max(last_timestamp + 1, int(1000 * (time.perf_counter() - start)))
                    before = time.perf_counter()
                    result = detect(image, last_timestamp)
                    del image
                    face_found = bool(result.face_blendshapes and result.facial_transformation_matrixes)
                    # Let MediaPipe search the full frame after losing its tracked face.
                    if optimize and not tracking and not face_found:
                        empty_frame = frame
                        retry_at = before + .25
                    tracking = face_found
                now = time.perf_counter()
                if stop.is_set():
                    break
                while not commands.empty():
                    cal.command(commands.get_nowait())
                if args.profile:
                    try:
                        for _ in range(8):
                            if not select.select([udp], [], [], 0)[0]:
                                break
                            ack, address = udp.recvfrom(32)
                            if address == destination and ack == b'OC1':
                                receipt = now
                    except ConnectionResetError:
                        receipt = -math.inf
                b = head = None
                if face_found:
                    head = np.asarray(result.facial_transformation_matrixes[0])[:3, :3]
                    b = {c.category_name: c.score for c in result.face_blendshapes[0]}
                    if not np.isfinite(head).all() or not all(map(math.isfinite, b.values())):
                        b = head = None
                        face_found = False
                values = cal.tick(now, b, head, now-receipt < .45)
                if cal.profile is not active:
                    active = cal.profile
                    studio = Studio(args.hz, active)
                    neutral = np.asarray(active['head']) if active else None
                    gaze = Gaze(args.hz)
                    if active:
                        gaze.center = active['gaze']
                if args.video and before is not None:
                    inference_ms.append(1000 * (time.perf_counter() - before))
                if stop.is_set():
                    break
                if face_found:
                    if neutral is None:
                        neutral = head.copy()
                    packet, yaw = pack_pose(head, neutral, values)
                    if not args.legacy:
                        b['eyeBlinkLeft'], b['eyeBlinkRight'] = values[:2]
                        packet += struct.pack('<2f', *((0.,0.) if args.no_gaze else gaze.read(b)))
                        if args.studio:
                            packet += struct.pack('<13f', *studio.read(b, result.facial_transformation_matrixes[0], yaw))
                    udp.sendto(packet, destination)
                    if args.preview_window:
                        samples.append(struct.unpack_from('<7f', packet))
                    sent += 1
                # Keep framing visible when no face is detected. Only preview
                # images can be superseded in the worker, never UDP frames.
                preview.submit(now, frame)
                del frame
                if not cal.reporting:
                    next_status = 0
                elif args.watch_pid and now >= next_status:
                    rate = frames / max(.001, now - start + 1 / args.hz)
                    preview.report(f'INPUT {rate:.0f} {int(face_found)}')
                    next_status = now + .35
        finally:
            camera.release()
            preview.close()


if __name__ == '__main__':
    try:
        run()
    except KeyboardInterrupt:
        pass
