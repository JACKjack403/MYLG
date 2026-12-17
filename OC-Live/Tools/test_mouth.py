"""Blender background check and paired Unity review of identical speech inputs."""
from pathlib import Path
import csv
import math
import subprocess
import sys
import bpy

project = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(project/'Tools'))
from calibration import mouth_curve

build = project/'Build/Windows'
out = project/'diagnostics/v12/mylg'
out.mkdir(exist_ok=True, parents=True)
# Synthetic openings after neutral correction and the normal-speech knee.
# Each tuple gives frame, duration and normalized peak. No camera input.
beats = [(8,9,.09),(18,8,.16),(27,11,.25),(40,12,.4),(53,8,.16),
         (63,10,.32),(74,9,.12),(85,16,.72),(102,9,.24)]
values = []
prev = new = 0.
for i in range(120):
    v = sum(peak*math.sin(math.pi*(i-start)/duration)**2 for start,duration,peak in beats
            if start <= i < start+duration)
    prev += (v-prev)*(1-math.exp(-24/30))
    new += (mouth_curve(v,3)-new)*(1-math.exp(-24/30))
    values.append((i, v, prev*.8, new))
assert values[46][3] > 2*values[46][2] and values[-1][3] < .005
with (out/'mouth.csv').open('w', newline='') as f:
    writer = csv.writer(f)
    writer.writerow(['frame','input','previous','MYLG'])
    writer.writerows(values)
samples = ','.join(f'{row[k]:.6f}' for k in [2,3] for row in values)
startup = subprocess.STARTUPINFO()
startup.dwFlags |= subprocess.STARTF_USESHOWWINDOW
startup.wShowWindow = subprocess.SW_HIDE
subprocess.run([str(build/'MYLG.exe'), '--mode','quality','-screen-width','1920','-screen-height','1080',
                '--mouth-review',samples,'-logFile',str(out/'speech.log')], cwd=build,
               startupinfo=startup, creationflags=subprocess.CREATE_NO_WINDOW, check=True, timeout=80)
assert 'Exception' not in (out/'speech.log').read_text(encoding='utf8')
bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene
seq = scene.sequence_editor_create()
n = len(values)
for side, label in enumerate(('Previous','MYLG')):
    paths = [build/'MYLG_Data/Mouth'/f'frame-{j:03d}.png' for j in range(n*side,n*(side+1))]
    assert all(p.is_file() and p.stat().st_size>10000 for p in paths)
    strip = seq.strips.new_image(label,str(paths[0]),side+1,1)
    for path in paths[1:]:
        strip.elements.append(path.name)
    strip.crop.min_x = strip.crop.max_x = 640
    strip.transform.offset_x = -320 if side==0 else 320
    strip.transform.offset_y = -60
    strip.blend_type = 'ALPHA_OVER'
scene.frame_start, scene.frame_end = 1,n
scene.view_settings.view_transform = 'Standard'
render = scene.render
render.resolution_x,render.resolution_y,render.resolution_percentage = 1280,560,100
render.fps = 30
render.image_settings.media_type = 'VIDEO'
render.image_settings.file_format = 'FFMPEG'
render.ffmpeg.format = 'MPEG4'
render.ffmpeg.codec = 'H264'
render.ffmpeg.constant_rate_factor = 'PERC_LOSSLESS'
render.use_file_extension = False
render.filepath = str(out/'Mouth-compare.mp4')
bpy.ops.render.render(animation=True)
print('PASS: 120 paired frames, normal speech gain and neutral reset')
