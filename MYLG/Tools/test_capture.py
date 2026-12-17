"""Exercise capture.py on a rotating Matplotlib sample and a blank tail."""
import math
import os
from pathlib import Path
import subprocess
import sys
import tempfile

import cv2
import matplotlib
import numpy as np

sample = Path(matplotlib.get_data_path()) / 'sample_data/grace_hopper.jpg'
image = cv2.imread(str(sample))
assert image is not None
image = cv2.resize(image, (409, 480))
image = cv2.copyMakeBorder(image, 0, 0, 115, 116, cv2.BORDER_CONSTANT)
with tempfile.TemporaryDirectory() as folder:
    path = str(Path(folder) / 'replay.avi')
    video = cv2.VideoWriter(path, cv2.VideoWriter_fourcc(*'MJPG'), 15, (640, 480))
    assert video.isOpened()
    guide = os.environ.get('OC_LIVE_CALIBRATION_TEST')=='1' and '--profile' in sys.argv
    for index in range(900 if guide else int(sys.argv[2]) if len(sys.argv)>2 else 90):
        transform = cv2.getRotationMatrix2D((320, 240), 15 * math.sin(index / 8), 1)
        video.write(cv2.warpAffine(image, transform, (640, 480)))
    for _ in range(22):
        video.write(np.zeros_like(image))
    video.release()
    if guide:
        from test_calibration import integration
        integration(path)
        sys.exit(0)
    subprocess.run([sys.executable, str(Path(__file__).with_name('capture.py')),
                    '--video', path, '--port', sys.argv[1], *sys.argv[3:]], check=True, timeout=100)
