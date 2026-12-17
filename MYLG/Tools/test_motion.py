"""Check a Unity --motion-review run and encode the actual Unity frames."""
from pathlib import Path
import re
import shutil
import bpy
import numpy as np

project = Path(__file__).resolve().parents[1]
build = project / 'Build/Windows'
frames = build / 'MYLG_Data/Motion'
out = project / 'diagnostics/v12'
out.mkdir(exist_ok=True)
log = (build/'motion.log').read_text(encoding='utf-8-sig')
assert 'OC motion: joints=19' in log and 'Exception' not in log
hair = np.array(re.findall(r'OC hair (\d+) upper=(\S+) root=(\S+)',log),float)
assert hair.shape == (330,3) and np.array_equal(hair[:,0],np.arange(330))
print('Upper hair and root peaks (mm)',hair[:,1:].max(axis=0))
assert 1 < hair[:,1].max() < 3 and hair[:,2].max() < .01
assert hair[24:33,1].max() > .25 and hair[-1,1] < .05
np.savetxt(out/'upper.csv',hair,delimiter=',',fmt='%.4f',
           header='frame,upper_mm,root_mm',comments='')
tip = np.array(re.findall(r'OC fringe (\d+) tip=(\S+)',log),float)
assert tip.shape == (330,2) and np.array_equal(tip[:,0],hair[:,0])
assert 9 < tip[23:27,1].max() <= tip[:,1].max() < 15.5
assert tip[32:36,1].max() > 1.5 and tip[-1,1] < .15
tufts = np.array(re.findall(
    r'MYLG tufts (\d+) center=(\S+) left=(\S+) brow=(\S+) sweep=(\S+)',log),float)
assert tufts.shape == (330,5) and np.array_equal(tufts[:,0],tip[:,0])
# After a stop the shorter locks reverse while the centre still trails.
assert tufts[28,1] < -5 and tufts[28,3] > 1
for i in range(1,5):
    assert abs(tufts[:,i]).max() > 5 and abs(tufts[-1,i]) < .15
    for j in range(1,i):
        assert abs(tufts[:,i]-tufts[:,j]).max() > 3
(out/'fringe-split').mkdir(exist_ok=True)
np.savetxt(out/'fringe-split'/'tufts.csv',tufts,delimiter=',',fmt='%.4f',
           header='frame,center_x_mm,left_x_mm,brow_x_mm,sweep_x_mm',comments='')
print('PASS: independent lock travel and staggered rebound',tufts[28])
np.savetxt(out/'fringe-tip.csv',tip,delimiter=',',fmt='%.4f',
           header='frame,tip_mm',comments='')
print('PASS: central fringe stop, rebound and reset. Peak mm',tip[:,1].max())
rows = np.array(re.findall(
    r'OC dynamics (\d+) gap=(\S+) swing=(\S+) fringe=(\S+) ends=(\S+) contact=(\S+)', log), float)
assert rows.shape == (330,6) and np.array_equal(rows[:,0], np.arange(330))
assert np.isfinite(rows).all()
print('Motion peaks [gap mm, swing deg, fringe mm, tips mm, contact mm]', rows[:,1:].max(axis=0))
assert rows[:,1].max() < .01
assert 2 < rows[:,2].max() < 31
assert rows[:,3].max() > .5 and rows[:,4].max() > 3 and rows[:,5].max() > 1
assert rows[:12,1:].max() < .01 and rows[-1,1:].max() < .25
assert rows[24:36,2].max() > .5 and rows[78:85,4].max() > .25
body = np.array(re.findall(
    r'OC body (\d+) pitch=(\S+) yaw=(\S+) roll=(\S+) headError=(\S+)',log),float)
assert body.shape == (330,5) and np.array_equal(body[:,0],rows[:,0])
assert np.isfinite(body).all() and body[:,4].max() < .1
assert 2 < body[:,1].max() < 4 and 3 < body[:,3].max() < 5
assert 0 < body[23,2] < body[35,2] < 8 and body[63,2] < -5
assert np.abs(body[:12,1:]).max() < .01 and np.abs(body[-1,1:]).max() < .1
print('PASS: lagged torso and tracked head, peaks in degrees',np.abs(body[:,1:]).max(axis=0))
np.savetxt(out/'body.csv',body,delimiter=',',fmt='%.4f',
           header='frame,pitch,yaw,roll,head_error',comments='')
np.savetxt(out/'motion.csv', rows, delimiter=',', fmt='%.4f',
           header='frame,gap_mm,swing_deg,fringe_mm,ends_mm,contact_mm', comments='')
shutil.copyfile(build/'motion.log',out/'motion.log')
paths = [frames/f'frame-{i:03d}.png' for i in range(len(rows))]
assert all(p.is_file() and p.stat().st_size>10000 for p in paths)
assert all(a.stat().st_mtime_ns <= b.stat().st_mtime_ns for a,b in zip(paths,paths[1:]))
for i in (0,23,35,96,103,131,173,241,273,329):
    shutil.copyfile(paths[i],out/paths[i].name)
print('PASS: pinned stud, moving hair, stop response, contacts and neutral reset')

bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene
strip = scene.sequence_editor_create().strips.new_image('MYLG',str(paths[0]),1,1)
for path in paths[1:]:
    strip.elements.append(path.name)
scene.frame_start = 1
scene.frame_end = len(paths)
scene.view_settings.view_transform = 'Standard'
r = scene.render
r.resolution_x, r.resolution_y, r.resolution_percentage = 960,540,100
r.fps = 30
r.image_settings.media_type = 'VIDEO'
r.image_settings.file_format = 'FFMPEG'
r.ffmpeg.format = 'MPEG4'
r.ffmpeg.codec = 'H264'
r.ffmpeg.constant_rate_factor = 'PERC_LOSSLESS'
r.use_file_extension = False
r.filepath = str(out/'A-body.mp4')
bpy.ops.render.render(animation=True)

# Both clips are rendered with the same head input and frame times.
previous = project/'diagnostics/v11/A-body.mp4'
if previous.is_file():
    old = scene.sequence_editor.strips.new_movie('Previous A',str(previous),2,1)
    assert old.frame_duration == len(paths)
    r.resolution_x = 1080
    for video, offset in [(old,-270),(strip,270)]:
        video.crop.min_x = video.crop.max_x = 210
        video.transform.offset_x = offset
        video.blend_type = 'ALPHA_OVER'
    r.filepath = str(out/'A-compare.mp4')
    bpy.ops.render.render(animation=True)

log = (build/'expression.log').read_text(encoding='utf-8-sig')
assert 'Exception' not in log
data = np.array(re.findall(
    r'OC expression (\d+) breath=(\S+) idle=(\S+) x=(\S+) y=(\S+) blink=(\S+)',log), float)
assert data.shape == (450,6) and np.array_equal(data[:,0],np.arange(450))
assert np.isfinite(data).all() and 1.55 < np.ptp(data[:,1]) < 1.65
assert not data[:329,2].any() and data[347:414,2].min() == 1
assert np.all(np.diff(data[413:423,2]) < 0) and not data[422:,2].any()
assert np.abs(data[240:329,3:]).max() == 0
assert data[347:414,5].max() > .98 and np.abs(data[347:414,3:5]).max() > .05
assert len(set(map(tuple,data[10:180:18,3:5]))) == 9
np.savetxt(out/'expression.csv',data,delimiter=',',fmt='%.4f',
           header='frame,breath_mm,idle,x,y,blink',comments='')
shutil.copyfile(build/'expression.log',out/'expression.log')
paths = [build/'MYLG_Data/Expressions'/f'frame-{i:03d}.png' for i in range(len(data))]
assert all(p.is_file() and p.stat().st_size>10000 for p in paths)
scene.sequence_editor_clear()
strip = scene.sequence_editor_create().strips.new_image('Gaze and idle',str(paths[0]),1,1)
for path in paths[1:]:
    strip.elements.append(path.name)
scene.frame_end = len(paths)
r.resolution_x = 960
r.filepath = str(out/'Gaze-idle.mp4')
bpy.ops.render.render(animation=True)
print('PASS: breath, nine gaze positions, blink, tracking loss and handoff')
