"""Process-local startup for capture.py. Never edit the installed packages."""
import hashlib
from importlib.machinery import PathFinder, SourceFileLoader
from importlib.util import LazyLoader
import os
from pathlib import Path
import sys


# MediaPipe 1.4.0 imports both drawing modules at package initialization.
# drawing_styles in turn uses drawing_utils, which imports matplotlib.pyplot.
# Only defer the two modules in the exact distribution verified for capture.
_HASHES = {
    '__init__.py': '9564100894620188d45fa4f6c716af1bd237324805906fa60c72b51cb8312c75',
    'tasks/python/vision/__init__.py': '5e4d23ac690d6618411673b2075aa8a328ed387cefea8ff7e6ce544b2b2adeef',
    'tasks/python/vision/drawing_styles.py': '2f292e1eb8a77744daf0d393edd06ec07dc13fafe2a9391fcfc32f21474106a3',
    'tasks/python/vision/drawing_utils.py': '0ea59f061fba9e8ca240c21e2107ad7d16a026d2619e278bbe06035ee0783b8f',
}


def _verified_vision():
    if 'mediapipe' in sys.modules:
        return None
    spec = PathFinder.find_spec('mediapipe')
    if not spec or not isinstance(spec.loader, SourceFileLoader):
        return None
    root = Path(spec.origin).parent
    try:
        for name, digest in _HASHES.items():
            if hashlib.sha256((root / name).read_bytes()).hexdigest() != digest:
                return None
    except OSError:
        return None
    return root / 'tasks/python/vision'


class _LazyDrawing:
    def __init__(self, folder):
        self.folder = folder

    def find_spec(self, fullname, path, target=None):
        if fullname not in ('mediapipe.tasks.python.vision.drawing_styles',
                            'mediapipe.tasks.python.vision.drawing_utils'):
            return None
        spec = PathFinder.find_spec(fullname, path)
        if (spec and isinstance(spec.loader, SourceFileLoader)
                and Path(spec.origin).parent == self.folder):
            spec.loader = LazyLoader(spec.loader)
            return spec
        return None


def load_mediapipe():
    """Call once, before importing cv2 or NumPy, in the sender process only."""
    compat = os.environ.get('MYLG_CAPTURE_COMPAT') == '1'
    if not compat and os.environ.get('MYLG_BLAS_DEFAULT') != '1':
        os.environ['OPENBLAS_NUM_THREADS'] = '1'
    folder = None
    if not compat and os.environ.get('MYLG_EAGER_DRAWING') != '1':
        folder = _verified_vision()
    if folder is None:
        import mediapipe
        return mediapipe
    finder = _LazyDrawing(folder)
    sys.meta_path.insert(0, finder)
    try:
        import mediapipe
    finally:
        sys.meta_path.remove(finder)
    return mediapipe
