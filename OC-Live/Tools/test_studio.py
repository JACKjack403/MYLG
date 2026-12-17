"""Verify the 1.2 deterministic Unity take, then encode its real camera captures."""
from pathlib import Path
import bpy
import numpy as np
import re
import shutil

live=Path(__file__).resolve().parents[1]
build=live/'Build/Windows'
path=build/'MYLG_Data/Studio'
out=live/'diagnostics/v12'
log=(build/'studio.log').read_text(encoding='utf-8-sig')
assert 'Exception' not in log
rows=np.asarray([[float(frame), *map(float,ws.split(',')), *map(float,extra.split(','))]
                 for frame,ws,extra in re.findall(r'MYLG studio (\d+) (\S+) (\S+)',log)])
assert rows.shape==(330,26) and np.isfinite(rows).all()
assert np.array_equal(rows[:,0],np.arange(330))
w=rows[:,1:21]
assert w.min()>=0 and w.max()<=1 and w[:,:5].sum(axis=1).max()<=1.001
for n in range(5):
    assert w[n*27+12,:5].argmax()==n and w[n*27+12,n]>.30
assert w[145,9]>.85 and w[145,10]==0 and w[168,10]>.85 and w[168,9]==0
assert w[188,15:17].min()>.4
assert w[213,5]>.2 and w[213,17]>.2
assert w[244,18]>.4 and w[244,19]>.1
assert w[252,8]>.99 and not w[252,17:].any()
assert not w[-1].any()
assert rows[:,21:23].min()<-.75 and rows[:,21:23].max()>.75
assert np.abs(rows[-1,21:23]).max()<.01
peaks=np.abs(rows[:,23:]).max(axis=0)
assert 1<peaks[0]<1.4 and .5<peaks[1]<2.41 and peaks[2]>3
print('PASS five mouth shapes, brows, smile, surprise, blink overrides, lean and reset')
print('PASS wind, clothing spring, fringe X peak mm',peaks)
np.savetxt(out/'studio.csv',rows,fmt='%.4f',delimiter=',',comments='',header='frame,A,I,U,E,O,smile,winkL,winkR,blink,raiseL,raiseR,lowerL,lowerR,worryL,worryR,frownL,frownR,laugh,wide,pupil,leanX,depth,wind_mm,spring_mm,fringeX_mm')
files=[path/f'frame-{i:03d}.png' for i in range(len(rows))]
assert all(p.stat().st_size>75000 for p in files)
for i in [0,12,39,66,93,120,145,168,188,213,244,252,276,301,329]:
    shutil.copy2(files[i],out/('studio-%03d.png'%i))
bpy.ops.wm.read_factory_settings(use_empty=True)
s=bpy.context.scene
seq=s.sequence_editor_create()
clip=seq.strips.new_image('MYLG 1.2',str(files[0]),1,1)
for f in files[1:]:
    clip.elements.append(f.name)
s.frame_start,s.frame_end=1,len(rows)
s.view_settings.view_transform='Standard'
r=s.render
r.resolution_x,r.resolution_y,r.resolution_percentage=1280,720,100
r.fps=30
r.image_settings.media_type='VIDEO'
r.image_settings.file_format='FFMPEG'
r.ffmpeg.format='MPEG4'
r.ffmpeg.codec='H264'
r.ffmpeg.constant_rate_factor='PERC_LOSSLESS'
r.use_file_extension=False
r.filepath=str(out/'MYLG-1.2.mp4')
bpy.ops.render.render(animation=True)
print('PASS 330 Unity frames encoded')
