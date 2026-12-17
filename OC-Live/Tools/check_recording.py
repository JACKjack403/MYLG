"""Check the latest isolated OBS recording before reporting resource samples."""
import csv
import os
import re
from pathlib import Path
import sys
import cv2
import numpy as np

folder = Path(__file__).resolve().parents[1] / 'diagnostics'
mode = 'unity' if '--unity' in sys.argv else 'preview'
logs = (folder/'obs-portable').glob('*/obs-studio/logs/*.txt')
exe = "MYLG.exe" if mode == 'unity' else "MYLGPreview.exe"
for log in sorted(logs, key=lambda p:p.stat().st_mtime, reverse=True):
    report = log.read_text(encoding='utf-8-sig',errors='replace')
    if ('executable: '+exe) not in report:
        continue
    match = re.search(r"Output of file '(.+?\.mkv)' stopped",report)
    if not match:
        raise RuntimeError(f'No completed recording in {log.name}')
    clip = Path(match[1])
    assert clip.resolve().parent == (folder/'recordings').resolve()
    break
else:
    raise RuntimeError('No matching OBS test log')
cap = cv2.VideoCapture(str(clip))
assert cap.isOpened()
fps, n = cap.get(cv2.CAP_PROP_FPS), int(cap.get(cv2.CAP_PROP_FRAME_COUNT))
print(clip.name, fps, n)
heights = []
centers = []
greens = []
for i in range(0, n, 15):
    ok = cap.grab()
    for _ in range(14):
        ok = cap.grab()
    if not ok:
        break
    ok, img = cap.retrieve()
    assert ok and img.shape == (1080,1920,3)
    if i == 300:
        cv2.imwrite(str(folder/(mode+'-sample.png')),img)
    b,g,r = cv2.split(img[540:,480:1440])
    greens.append(((g>160)&(r<80)&(b<80)).mean())
    y,x = np.where(r>120)
    if x.size and np.any(y<240):
        centers.append(x[y<240].mean())
        heights.append(x.size)
cap.release()
print('visible samples',len(heights),'green fraction',np.mean(greens),'head range px',np.ptp(centers) if centers else None)
assert fps == 60 and n>1200 and len(heights)>60
assert np.mean(greens)<.01 and np.ptp(centers)>8
for line in report.splitlines():
    if 'lagged frames' in line or 'skipped frames' in line or 'Total drawn frames' in line:
        print(line)
with (folder/(mode+'-stats.csv')).open(encoding='utf-8-sig') as f:
    measurements = list(csv.DictReader(f))
for phase in ('baseline','avatar','combined'):
    rows = [r for r in measurements if r['phase']==phase]
    elapsed=(int(rows[-1]['time'])-int(rows[0]['time']))/1000
    print(phase,len(rows),round(elapsed,2))
    for k in rows[0]:
        if k in ('phase','time') or not rows[0][k]:
            continue
        a=np.array([float(r[k] or 0) for r in rows])
        if k.endswith('CPU'):
            print(k,round(100*(a[-1]-a[0])/elapsed/os.cpu_count(),2),'%')
        else:
            print(k,'mean',round(a.mean(),2),'max',round(a.max(),2))
