"""Read-only cross-check of the 1.4 replay, new hair envelopes and OBS recordings."""
from pathlib import Path
import argparse
import csv
import hashlib
import cv2
import numpy as np

cv2.setNumThreads(1)
root = Path(__file__).resolve().parents[1]
p = argparse.ArgumentParser()
p.add_argument('--old', type=Path, default=root.parents[1]/'MYLG-1.4/OC-Live')
p.add_argument('--recordings', action='store_true')
args = p.parse_args()
diag = root/'diagnostics/v141'
old = args.old/'Build/Windows'
new = root/'Build/Windows'


def animation(path):
    prefixes = ('OC hair ', 'OC fringe ', 'MYLG tufts ', 'OC dynamics ', 'OC body ')
    return [s for s in (path/'motion.log').read_text(encoding='utf-8-sig').splitlines() if s.startswith(prefixes)]


def rows(path):
    with path.open(encoding='utf-8-sig') as f:
        return list(csv.DictReader(f))


def neutral(path):
    return cv2.imread(str(path/'MYLG_Data/Motion/frame-000.png'))


for file in ('Assets/OCLive/Avatar.fbx', 'Tools/face_landmarker.task', 'Tools/capture.py', 'Tools/studio.py',
             'Tools/capture_runtime.py', 'Assets/OCLive/PortraitMotion.cs','Assets/OCLive/EcoReceiver.cs'):
    def sha(folder):
        with (folder/file).open('rb') as f:
            return hashlib.file_digest(f,'sha256').hexdigest()
    assert sha(root)==sha(args.old),file
    print('PASS identical', file, sha(root))
assert len(animation(new))==1650 and animation(old)==animation(new)
print('PASS 330 motion frames, 1650/1650 body, hair, fringe and dynamics state records equal')
a,b = neutral(old),neutral(new)
assert a.shape[0]==540 and b.shape[:2]==(384,400)
x = (a.shape[1]-400)//2
delta = cv2.absdiff(a[22:406, x:x+400],b)
print('Neutral crop, changed pixels:', np.count_nonzero(delta.any(axis=2)), 'of', delta.shape[0]*delta.shape[1],
      'max:', delta.max(), 'mean absolute error per channel out of 255:', delta.mean())
for hz in (30,60):
    v = rows(diag/f'vertices{hz}.csv')
    g = rows(diag/f'gaps{hz}.csv')
    assert len(v)==len(g)==20*hz and all(r['status']=='OK' for r in g)
    assert [int(r['frame']) for r in v]==list(range(len(v)))
    gap=[min(float(r[k]) for r in v) for k in ('left','right','top','bottom')]
    assert min(gap)>=8
    lens = np.array([float(r['ortho']) for r in v])
    print(hz,'FPS',len(v),'frames, L R T B vertex minima',gap,'raster L R T minima',
          [min(int(r[k]) for r in g) for k in ('left','right','top')],
          'max subject reduction %',round(100*(1-lens.min()/lens.max()),3),
          'max change between frames %',round(100*np.abs(np.diff(lens.min()/lens)).max(),3))
if args.recordings:
    for hz in (30,60):
        folder = root/f'diagnostics/v14/obs-clean{hz}'
        for i in (1,2):
            movie = next((folder/f'{i}-extreme-standard').glob('*.mkv'))
            cap = cv2.VideoCapture(str(movie))
            top=[]; left=[]; right=[]; osd=[]
            while True:
                ok,pic=cap.read()
                if not ok: break
                region=pic[696:,760:1160]
                # A 400x384 white-haired portrait centered against the black OBS background.
                y,x=np.where(cv2.cvtColor(region,cv2.COLOR_BGR2GRAY)>90)
                assert len(x)>20000
                top.append(y.min())
                hair=x[y<264]
                left.append(hair.min())
                right.append(399-hair.max())
                osd.append(int(region[:16,:80].max()))
            cap.release()
            assert len(top)>480 and min(top+left+right)>2
            print('OBS',hz,'round',i,'decoded',len(top),'top/upper left/right margins',min(top),min(left),min(right),'upper-left max channel',max(osd))
