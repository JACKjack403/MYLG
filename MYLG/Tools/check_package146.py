"""Check one unpacked 1.4.6 release against a clean 1.4.5 release.

Run on disposable release copies before launching any player in them.
The check is read-only apart from a temporary, deliberately invalid sender
environment for testing the Python-fallback signal.
"""
import argparse
from hashlib import file_digest
from pathlib import Path
import shutil
import subprocess
import tempfile


def sha(path):
    with path.open('rb') as stream:
        return file_digest(stream, 'sha256').hexdigest()


def manifest(directory):
    return {f.relative_to(directory): sha(f) for f in directory.rglob('*')
            if f.is_file() and '__pycache__' not in f.parts}


def run(base, candidate):
    if base == candidate or not __debug__:
        raise ValueError('Use separate 1.4.5, 1.4.6 folders and enable assertions')
    root = Path(__file__).resolve().parents[1]
    for folder in ['Build/Windows', '.venv']:
        expected = manifest(base/folder)
        result = manifest(candidate/folder)
        assert expected
        if result != expected:
            changes = [str(k) for k in expected.keys()|result.keys() if expected.get(k)!=result.get(k)]
            raise RuntimeError(f'Changed {folder} files {changes[:8]}')
        print(f'PASS {folder} identical files: {len(result)}')
    for f in ['MYLG-Modes.json', 'Tools/face_landmarker.task', 'Tools/capture.py', 'Tools/capture_compact.py',
              'Tools/capture_runtime.py', 'Tools/capture_preview.py', 'Tools/studio.py', 'Tools/calibration.py']:
        assert sha(base/f)==sha(candidate/f)==sha(root/f), f
    for f in ['MYLG Launcher.exe','Tools/MYLG Capture.exe','Tools/NativeNotices.txt',
              'Start-Capture.cmd','Start-Python.cmd','Start-NoTray.cmd']:
        assert sha(root/f)==sha(candidate/f), f
    print('PASS unchanged model, settings and Python fallback. Release matches built sender and launcher.')
    exe = candidate/'Tools/MYLG Capture.exe'
    dll = Path('.venv/Scripts/Lib/site-packages/mediapipe/tasks/c/libmediapipe.dll')
    with tempfile.TemporaryDirectory(prefix='MYLG 兼容 ') as folder:
        d = Path(folder)
        (d/'Tools').mkdir()
        copy = d/'Tools/MYLG Capture.exe'
        shutil.copy2(exe,copy)
        target = d/dll
        target.parent.mkdir(parents=True)
        (d/'.venv/Scripts/python312._pth').touch()
        cli = [copy,'--video',d/'input.bgr24','--fixed-clock','--port','39363']
        (d/'input.bgr24').write_bytes(bytes(640*480*3))
        model = d/'Tools/face_landmarker.task'
        target.write_bytes(b'unrecognized library')
        for phase in ['dll','model','complete']:
            result = subprocess.run(cli, capture_output=True, timeout=20, creationflags=subprocess.CREATE_NO_WINDOW)
            if phase=='complete':
                assert result.returncode==0 and b'Frames=1, sent=0' in result.stdout, result.stderr
                print('PASS native launch under a non-ASCII path without an interpreter')
            else:
                assert result.returncode==42 and b'unverified' in result.stderr, result.stderr
                print('PASS fallback signal from unrecognized '+phase)
                if phase=='dll':
                    shutil.copy2(candidate/dll,target)
                    model.write_bytes(b'unrecognized task')
                else:
                    shutil.copy2(candidate/'Tools/face_landmarker.task',model)


if __name__=='__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('reference',type=Path)
    parser.add_argument('candidate',type=Path)
    args = parser.parse_args()
    run(args.reference.resolve(),args.candidate.resolve())
