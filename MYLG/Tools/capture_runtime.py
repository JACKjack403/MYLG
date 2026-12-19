"""Process-local startup for capture.py. Never edit the installed packages."""
import hashlib
from importlib.machinery import PathFinder, SourceFileLoader
from importlib.util import LazyLoader
import os
from pathlib import Path
import sys


# MediaPipe 1.4.0 imports the audio, text, decision, retrieval and drawing
# modules on startup. None is used by the sender. Defer only these exact
# installed modules; keep their normal imports available if ever accessed.
_HASHES = {
    '__init__.py': '9564100894620188d45fa4f6c716af1bd237324805906fa60c72b51cb8312c75',
    'tasks/python/__init__.py': '69299f3c321c4599b746e7116d4744aac9e717012a3536c1e976ea42fd68953e',
    'tasks/python/audio/__init__.py': 'c4263e6945f007ce7eaac42231e023ad89e37d2e6a7c2122270671cd93275411',
    'tasks/python/decision/__init__.py': 'd993622cc97a670c9dcd43f694b28846597dbbbadf913ff3932d8002469268dc',
    'tasks/python/retrieval/__init__.py': 'd59b940dea9120e052a5a2d40e69a79590d2b5c7b92da1e76bed5435961ddb5c',
    'tasks/python/text/__init__.py': '6385453e4decd41f56f7ba3225163e78f6f46e664acdbee5896a1c11a539e184',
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
    return root / 'tasks/python'


class _LazyTasks:
    def __init__(self, folder):
        self.paths = {
            'mediapipe.tasks.python.' + name: folder / name / '__init__.py'
            for name in ('audio', 'decision', 'retrieval', 'text')
        }
        for name in ('drawing_styles', 'drawing_utils'):
            self.paths['mediapipe.tasks.python.vision.' + name] = folder / 'vision' / (name + '.py')

    def find_spec(self, fullname, path, target=None):
        if fullname not in self.paths:
            return None
        spec = PathFinder.find_spec(fullname, path)
        if (spec and isinstance(spec.loader, SourceFileLoader)
                and Path(spec.origin) == self.paths[fullname]):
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
    finder = _LazyTasks(folder)
    sys.meta_path.insert(0, finder)
    try:
        import mediapipe
    finally:
        sys.meta_path.remove(finder)
    return mediapipe
