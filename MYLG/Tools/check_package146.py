"""Check 1.4.6 against 1.4.5, or compare a newer version to its predecessor.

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


def run(base, candidate, v147=False, v148=False):
    if base == candidate or not __debug__:
        raise ValueError('Use separate release folders and enable assertions')
    root = Path(__file__).resolve().parents[1]
    for folder in ['Build/Windows', '.venv']:
        expected = manifest(base/folder)
        result = manifest(candidate/folder)
        assert expected
        if (v147 or v148) and folder=='Build/Windows':
            script = Path('MYLG_Data/Managed/Assembly-CSharp.dll')
            assert expected.pop(script) != result[script]
            assert result.pop(script) == sha(root/folder/script)
            print('PASS Unity script assembly matches the reviewed build')
        if result != expected:
            changes = [str(k) for k in expected.keys()|result.keys() if expected.get(k)!=result.get(k)]
            raise RuntimeError(f'Changed {folder} files {changes[:8]}')
        print(f'PASS {folder} identical files: {len(result)}')
    for f in ['MYLG-Modes.json', 'Tools/face_landmarker.task', 'Tools/capture.py', 'Tools/capture_compact.py',
              'Tools/capture_runtime.py', 'Tools/capture_preview.py', 'Tools/studio.py', 'Tools/calibration.py']:
        assert sha(candidate/f)==sha(root/f), f
        if not v147 or f not in ('Tools/capture.py','Tools/calibration.py'):
            assert sha(base/f)==sha(candidate/f), f
    for f in ['MYLG Launcher.exe','Tools/MYLG Capture.exe','Tools/NativeNotices.txt',
              'Start-Capture.cmd','Start-Python.cmd','Start-NoTray.cmd']:
        assert sha(root/f)==sha(candidate/f), f
    if v147 or v148:
        assert sha(root/'Start-Standard.cmd')==sha(candidate/'Start-Standard.cmd')
        if v148:
            for f in ['Tools/MYLG Capture.exe','MYLG Launcher.exe']:
                assert sha(candidate/f)!=sha(base/f), f
        assert ('1.4.8' if v148 else '1.4.7') in (candidate/'README.txt').read_text(encoding='utf-8-sig')
    print('PASS unchanged model and settings. Python, sender and launcher match build.')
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
    versions = parser.add_mutually_exclusive_group()
    versions.add_argument('--v147',action='store_true')
    versions.add_argument('--v148',action='store_true')
    args = parser.parse_args()
    run(args.reference.resolve(),args.candidate.resolve(),args.v147,args.v148)
