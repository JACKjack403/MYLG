"""Create a disposable, video-only OBS configuration in the private portable copy."""
from pathlib import Path
import json, sys

project = Path(__file__).resolve().parents[1]
portable = project/'diagnostics/obs-portable'
folder = portable/'config/obs-studio'
profile = folder/'basic/profiles/Eco'
scenes = folder/'basic/scenes'
out = project/'diagnostics/recordings'
for d in (profile, scenes, out):
    d.mkdir(exist_ok=True,parents=True)
assert (portable/'bin/64bit/obs64.exe').is_file()
(portable/'portable_mode.txt').touch()
config = """[General]
FirstRun=false
EnableAutoUpdates=false
Pre19Defaults=false
Pre21Defaults=false
Pre23Defaults=false
Pre24.1Defaults=false
LastVersion=553648131
Language=en-US
[Basic]
Profile=Eco
ProfileDir=Eco
SceneCollection=Eco
SceneCollectionFile=Eco
[BasicWindow]
PreviewEnabled=true
WarnBeforeStoppingRecord=false
WarnBeforeStartingRecord=false
RecordWhenStreaming=false
SysTrayEnabled=false
[OBSWebSocket]
ServerEnabled=false
FirstLoad=false
"""
for name in ('global.ini','user.ini'):
    (folder/name).write_text(config,encoding='utf-8')
(profile/'basic.ini').write_text(f"""[General]
Name=Eco
[Video]
BaseCX=1920
BaseCY=1080
OutputCX=1920
OutputCY=1080
FPSType=0
FPSCommon=60
ColorFormat=NV12
ColorSpace=709
ColorRange=Partial
[Output]
Mode=Simple
[SimpleOutput]
FilePath={out.as_posix()}
RecFormat2=mkv
RecQuality=Stream
StreamEncoder=nvenc
RecEncoder=nvenc
VBitrate=6000
ABitrate=160
NVENCPreset2=p5
""",encoding='utf-8')
title = ''
if '--unity' in sys.argv:
    title = 'MYLG:UnityWndClass:MYLG.exe'
else:
    cls = (project/'Build/Preview/window-class.txt').read_text(encoding='utf-8-sig')
    title = f'MYLG Preview:{cls}:MYLGPreview.exe'
src = dict(id='window_capture',name='MYLG',settings=dict(window=title,method=2 if '--unity' in sys.argv else 1,
           priority=2,client_area=True,cursor=False),
           filters=[dict(id='chroma_key_filter_v2',name='Green key',settings=dict(
               key_color_type='green',similarity=350,smoothness=70,spill=80))])
items = [dict(name='MYLG',id=1,visible=True,alignment=5,pos=dict(x=480.,y=540.),
              scale=dict(x=1.,y=1.),rot=0.)]
if '--unity' in sys.argv:
    items[0].update(crop_left=230, crop_right=230, pos=dict(x=710.,y=540.))
scene = dict(name='Eco',id='scene',settings=dict(items=items,id_counter=1))
test = dict(name='Eco',current_scene='Eco',current_program_scene='Eco',
            sources=[src,scene],scene_order=[dict(name='Eco')])
# Export a separate user-importable scene without the benchmark's stop timer.
user_scene = 'MYLG-Unity' if '--unity' in sys.argv else 'MYLG-Preview'
(project/(user_scene+'.json')).write_text(json.dumps(dict(test,name=user_scene),indent=2),encoding='utf8')
lua = portable/'end_recording.lua'
lua.write_text("""obs=obslua
function stop()
    if obs.obs_frontend_recording_active() then
        obs.obs_frontend_recording_stop()
    end
    obs.timer_remove(stop)
end
function begin_test()
    obs.timer_remove(begin_test)
    obs.obs_frontend_recording_start()
    obs.timer_add(stop, 60000)
end
function script_load(settings)
    obs.timer_add(begin_test, 5000)
end
""")
test['modules']={'scripts-tool':[dict(path=lua.as_posix(),settings={})]}
(scenes/'Eco.json').write_text(json.dumps(test,indent=2),encoding='utf8')
