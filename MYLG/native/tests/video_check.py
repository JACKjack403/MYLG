r"""No hardware required. From MYLG use .\.venv\Scripts\python.exe -B native\tests\video_check.py"""
import base64
import os
import struct
import subprocess
import tempfile
from pathlib import Path

os.environ["OPENCV_OPENCL_RUNTIME"] = "disabled"
import cv2
import numpy as np


def write_dib(path, frame):
    """Three identical, lossless bottom-up RGB24 AVI frames with DIB padding."""
    h, w, _ = frame.shape
    data = np.pad(frame[::-1].reshape(h, -1), ((0, 0), (0, -w*3 % 4))).tobytes()
    size = len(data)

    def chunk(name, payload):
        return name + struct.pack('<I', len(payload)) + payload

    avih = chunk(b'avih', struct.pack('<14I', 33333, size*30, 0, 16, 3, 0, 1, size, w, h, 0, 0, 0, 0))
    strh = chunk(b'strh', struct.pack('<4s4sIHH8I4h', b'vids', b'DIB ', 0, 0, 0, 0, 1, 30, 0, 3, size,
                                    0xffffffff, 0, 0, 0, w, h))
    strf = chunk(b'strf', struct.pack('<IIIHHIIIIII', 40, w, h, 1, 24, 0, size, 0, 0, 0, 0))
    header = chunk(b'LIST', b'hdrl' + avih + chunk(b'LIST', b'strl' + strh + strf))
    frames = chunk(b'LIST', b'movi' + chunk(b'00db', data)*3)
    index = b''.join(struct.pack('<4sIII', b'00db', 16, 4 + i*(size+8), size) for i in range(3))
    path.write_bytes(chunk(b'RIFF', b'AVI ' + header + frames + chunk(b'idx1', index)))


def run(temp):
    root = Path(__file__).resolve().parents[2]
    exe = temp / 'VideoCheck.exe'
    compiler = root / 'diagnostics/toolchain/bin/clang++.exe'
    flags = ('-std=c++20 -O2 -static -municode -DNOMINMAX -DUNICODE -D_UNICODE -ffp-contract=off '
             '-Wall -Wextra -Wpedantic').split()
    libs = '-lole32 -loleaut32 -lstrmiids -luuid -lwindowscodecs -lcrypt32 -lmfplat -lmfreadwrite -lmfuuid'.split()
    subprocess.run([compiler, *flags, Path(__file__).with_name('VideoCheck.cpp'), *libs, '-o', exe], check=True)
    subprocess.run([exe, '-', 'check', '-'], timeout=15, check=True)
    print('PASS 48 rates, jitter, pause, bunched frames, DIB ownership, short sample, 2560 packed RGB rows and guards')

    def verify(source, mode, expected, lossless=True):
        output = temp / 'pixels.rgb'
        result = subprocess.check_output([exe, source, mode, output], timeout=12)
        pixels = np.fromfile(output, dtype=np.uint8).reshape(expected.shape)[:, :, ::-1]
        if lossless:
            assert np.array_equal(pixels, expected), np.count_nonzero(pixels != expected)
        else:
            assert cv2.absdiff(pixels, expected).mean() < 12
        assert result.startswith(b'PREVIEW ')
        data = base64.b64decode(result.strip()[8:], validate=True)
        preview = cv2.imdecode(np.frombuffer(data, np.uint8), cv2.IMREAD_COLOR)
        h, w = pixels.shape[:2]
        target = cv2.resize(pixels, (336, round(h*336/w)), interpolation=cv2.INTER_AREA)[:, ::-1]
        assert preview.shape == target.shape and cv2.absdiff(preview, target).mean() < 5

    raw = temp / '测试.bgr24'
    for w, h in [(640, 480), (1280, 720), (810, 463)]:
        y, x = np.indices((h, w))
        frame = np.stack([x//4, y//3, (w-x)//3 + y//6], axis=-1).astype(np.uint8)
        expected = cv2.resize(frame, (640, round(h*640/w))) if w > 640 else frame
        avi = temp / '测试.avi'
        write_dib(avi, frame)
        for mode in ('dshow', 'mf'):
            verify(avi, mode, expected)
        if w == 640:
            raw.write_bytes(frame.tobytes()*3)
            verify(raw, 'raw', expected)
            clip = temp / 'MJPG.avi'
            writer = cv2.VideoWriter(str(clip), cv2.VideoWriter_fourcc(*'MJPG'), 30, (w, h))
            assert writer.isOpened()
            for _ in range(3):
                writer.write(frame)
            writer.release()
            for mode in ('dshow', 'mf'):
                verify(clip, mode, expected, lossless=False)
    for bad_length in (0, 1, 640*480*3-1, 640*480*3+1):
        raw.write_bytes(bytes(bad_length))
        result = subprocess.run([exe, raw, 'raw', temp / 'bad.rgb'], capture_output=True, timeout=12)
        assert result.returncode == 1 and b'whole 640x480' in result.stderr
    print('PASS DirectShow file source, Media Foundation, raw BGR24, RGB parity, resize, JPEG preview and short inputs')


if __name__ == '__main__':
    with tempfile.TemporaryDirectory(prefix='MYLGVideo-') as temp:
        run(Path(temp))
