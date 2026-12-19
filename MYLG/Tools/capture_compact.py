"""MYLG sender adapter for verified runtimes. No changes to installed packages.

The sender consumes every blendshape and the pose matrix. MediaPipe still
computes all landmarks. Only conversion of the unused points to Python is
skipped. The callable returned here is *not* a general landmark detector.
"""
import ctypes
import hashlib
import os
from pathlib import Path
import sys


# Only the tested Windows x64 MediaPipe 1.4.0 ABI and the original task model.
# Verify the DLL actually used by this tracker, once before opening the camera.
_TASK_SHA = '64184e229b263107bc2b804c6625db1341ff2bb731874b0bcc2fe6544e0bc9ff'
_FILES = {
    'c/libmediapipe.dll': 'ac9d4a1fd9869dfce2d66ccca5bb6f658c0b66421d75a9226d8364c28021af3d',
    'python/vision/face_landmarker.py': '6494b3bd0001e3ad2f8aac7c4082073993b17513bc86ac7ea83d70b122977986',
    'python/vision/core/image.py': 'b55a47faa0f7ff3a56a4a81e70b761694d79e46f2aa50f7a5d36eb1c33e3ce5e',
    'python/components/containers/landmark_c.py': 'afcc5f18da976bc7a1f54924e75e58e49d22c7a8d5efde1a3f7a8bd2f8833611',
    'python/components/containers/category_c.py': '24c7eaa192f95478744cf4362817bfecb28fcd3acf60cef7de53f540c206369c',
    'python/components/containers/matrix_c.py': 'f8345c7a875958b8538336d0640435fd8159a0024861de6adc1210106fb7a609',
    'python/core/serial_dispatcher.py': 'e31320d721200c259933e451005cf77d4ebcd7f78404e4be0fc8f1c00aa1363a',
    'python/core/mediapipe_c_bindings.py': '6201c63af838f1c25e2ae42ccea1227ec9bf785369cf0ff74156fc498a6d5919',
    'python/core/mediapipe_c_utils.py': '03aea94f6ecce2737bbc831c06d3be0a552be6603f86b8e25430a42824627ddb',
}


def _sha(path):
    with path.open('rb') as stream:
        return hashlib.file_digest(stream, 'sha256').hexdigest()


def _check_version(version):
    if (version != '1.4.0' or sys.platform != 'win32' or ctypes.sizeof(ctypes.c_void_p) != 8
            or sys.version_info[:2] != (3, 12)):
        raise ValueError('untested MediaPipe or Python runtime')


def _verify(tracker, model):
    import mediapipe as mp
    _check_version(mp.__version__)
    from mediapipe.tasks.python.vision import face_landmarker as fl
    root = Path(mp.__file__).resolve().parent / 'tasks'
    if (type(tracker) is not fl.FaceLandmarker or not tracker._handle
            or not (root / 'python/vision/face_landmarker.py').samefile(fl.__file__)
            or not (root / 'c/libmediapipe.dll').samefile(tracker._lib._lib._name)):
        raise ValueError('unexpected tracker or shared library')
    if _sha(Path(model)) != _TASK_SHA:
        raise ValueError('untested face model')
    for name, expected in _FILES.items():
        if _sha(root / name) != expected:
            raise ValueError('untested file ' + name)
    return fl


def _fallback(reason):
    # Keep stdout reserved for the launcher's line protocol.
    if sys.stderr:
        try:
            print('MYLG compact face disabled:', reason, file=sys.stderr, flush=True)
        except (OSError, ValueError):
            pass


def _project(raw, unpack):
    counts = (raw.face_landmarks_count, raw.face_blendshapes_count,
              raw.facial_transformation_matrixes_count)
    if counts == (0, 0, 0):
        return unpack(raw)
    if counts != (1, 1, 1):
        raise ValueError('unexpected face result layout')
    matrix = raw.facial_transformation_matrixes[0]
    if (raw.face_landmarks[0].landmarks_count != 478 or raw.face_blendshapes[0].categories_count != 52
            or (matrix.rows, matrix.cols) != (4, 4)):
        raise ValueError('unexpected face result dimensions')
    # Copy only the struct header. This non-owning view lives until unpack()
    # returns independent Python categories and the original NumPy matrix copy.
    # The untouched owning result is always the one passed to CloseResult.
    view = type(raw).from_buffer_copy(raw)
    view.face_landmarks_count = 0
    return unpack(view)


class _CompactVideo:
    def __init__(self, tracker, fl):
        self.standard = tracker.detect_for_video
        self.handle = tracker._handle
        # Execute both native calls on the tracker's dedicated worker in one
        # round trip. Its dispatcher handles nested calls from that same worker
        # directly, with the original signatures and status checks.
        self.submit = tracker._lib._worker.call
        self.detect = tracker._lib.MpFaceLandmarkerDetectForVideo
        self.release = tracker._lib.MpFaceLandmarkerCloseResult
        self.raw_type = fl.MpFaceLandmarkerResultC
        self.unpack = fl.FaceLandmarkerResult.from_ctypes
        self.active = True
        self.checked = False

    def __call__(self, image, timestamp):
        if not self.active:
            return self.standard(image, timestamp)
        return self.submit(self._process, image, timestamp)

    def _process(self, image, timestamp):
        try:
            raw = self.raw_type()
            pointer = ctypes.byref(raw)
            image_ptr = image._image_ptr
        except Exception as error:
            self.active = False
            _fallback(error)
            return self.standard(image, timestamp)

        # A submitted timestamp cannot be replayed. Native inference errors
        # propagate as in the public API. Recover parser failures in-place.
        self.detect(self.handle, image_ptr, None, timestamp, pointer)
        try:
            try:
                result = _project(raw, self.unpack)
                if not self.checked and result.face_blendshapes:
                    reference = self.unpack(raw)
                    if (reference.face_blendshapes != result.face_blendshapes or
                            reference.facial_transformation_matrixes[0].tobytes() !=
                            result.facial_transformation_matrixes[0].tobytes()):
                        raise ValueError('first-face self-test failed')
                    self.checked = True
                return result
            except Exception as error:
                self.active = False
                _fallback(error)
                return self.unpack(raw)
        finally:
            self.release(pointer)


def video_detector(tracker, model):
    """Use the official API on unverified builds and for explicit opt-outs."""
    if os.environ.get('MYLG_COMPACT_FACE', '1') == '1' and os.environ.get('MYLG_CAPTURE_COMPAT') != '1':
        try:
            return _CompactVideo(tracker, _verify(tracker, model))
        except Exception as error:
            _fallback(error)
    return tracker.detect_for_video
