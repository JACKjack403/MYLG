"""Private OBS fixture and recording verifier. Never opens a camera or the desktop."""
import ctypes as c
from ctypes import wintypes as wt
import json
import math
import os
from pathlib import Path
import re
import shutil
import socket
import struct
import sys
import time

live = Path(__file__).resolve().parents[1]
portable = live / "diagnostics/obs-portable"
source = live.parents[1] / "OC-Live/diagnostics/obs-portable"
marker = portable / "MYLG_Obs14_fixture.txt"
obs = portable / "bin/64bit/obs64.exe"


def check(ok, message):
    if not ok:
        raise RuntimeError(message)


def stage():
    check(portable.resolve() == portable and portable != source, "Unsafe portable location")
    if not portable.exists():
        portable.mkdir()
        # Only the runtime. Never copy config, prior profiles or logs.
        for name in ("bin", "data", "obs-plugins"):
            shutil.copytree(source/name, portable/name, ignore=shutil.ignore_patterns("*.log", "*.pdb"))
        (portable/"portable_mode.txt").touch()
        marker.write_text("Obs14 test only", encoding="ascii")
    check(marker.is_file() and obs.is_file() and (portable/"portable_mode.txt").is_file(),
          "Refusing to use an unrelated or incomplete OBS directory")
    # OBS 33 validates the complete core plugin roster during startup. Use the
    # bundled modules, but create no audio, camera or desktop source.
    for module in (source/"core").iterdir():
        if module.is_dir() and not (portable/"core"/module.name).exists():
            shutil.copytree(module, portable/"core"/module.name,
                            ignore=shutil.ignore_patterns("*.log", "*.pdb"))


def setup(out, width, height, seconds, warmup):
    stage()
    folder = portable/"config/obs-studio"
    profile = folder/"basic/profiles/Obs14"
    scenes = folder/"basic/scenes"
    for d in (profile, scenes):
        check(d.resolve().is_relative_to(portable), "Portable config is redirected")
        d.mkdir(parents=True, exist_ok=True)
    settings = """[General]
FirstRun=false
EnableAutoUpdates=false
Pre19Defaults=false
Pre21Defaults=false
Pre23Defaults=false
Pre24.1Defaults=false
LastVersion=553648131
Language=en-US
[Basic]
Profile=Obs14
ProfileDir=Obs14
SceneCollection=Obs14
SceneCollectionFile=Obs14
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
    for file in ("global.ini", "user.ini"):
        (folder/file).write_text(settings, encoding="utf-8")
    (profile/"basic.ini").write_text(f"""[General]
Name=Obs14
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
NVENCPreset2=p5
""", encoding="utf-8")
    # Top-left alignment and integer offsets keep every portrait pixel at
    # the same destination coordinate for both widths. No crop or rescaling.
    src = dict(id="window_capture", name="MYLG", mixers=0, muted=True,
               settings=dict(window="MYLG:UnityWndClass:MYLG.exe", method=2, priority=0,
                             client_area=True, cursor=False, capture_audio=False),
               filters=[dict(id="chroma_key_filter_v2", name="Key",
                             settings=dict(key_color_type="green", similarity=350, smoothness=70, spill=80))])
    item = dict(name="MYLG", id=1, visible=True, align=5, pos=dict(x=(1920-width)//2, y=1080-height),
                scale=dict(x=1., y=1.), rot=0.)
    scene = dict(name="Portrait", id="scene", settings=dict(id_counter=1, items=[item]))
    lua = out/"record.lua"
    lua.write_text(f"""obs=obslua
root=[=[{out.as_posix()}/]=]
function marker(name)
    local src=obs.obs_get_source_by_name("MYLG")
    local w,h=0,0
    if src~=nil then
        w,h=obs.obs_source_get_width(src),obs.obs_source_get_height(src)
        obs.obs_source_release(src)
    end
    local f=assert(io.open(root..name..".txt","w"))
    f:write(string.format("%dx%d",w,h))
    f:close()
    return w=={width} and h=={height}
end
function finish()
    obs.timer_remove(finish)
    marker("ending")
    obs.obs_frontend_recording_stop()
end
function began()
    if obs.obs_frontend_recording_active() then
        obs.timer_remove(began)
        marker("started")
        obs.timer_add(finish,{seconds*1000})
    end
end
function start()
    obs.timer_remove(start)
    if not marker("preflight") then
        marker("invalid-window")
        return
    end
    obs.obs_frontend_recording_start()
    obs.timer_add(began,100)
end
function script_load(settings)
    obs.timer_add(start,{warmup*1000})
end
""", encoding="utf-8")
    test = dict(name="Obs14", current_scene="Portrait", current_program_scene="Portrait",
                resolution=dict(x=1920,y=1080), sources=[src,scene], scene_order=[dict(name="Portrait")],
                modules={"scripts-tool":[dict(path=lua.as_posix(),settings={})]})
    config = json.dumps(test,indent=2)
    (out/"scene.json").write_text(config,encoding="utf-8")
    (scenes/"Obs14.json").write_text(config,encoding="utf-8")


def drive(pid):
    # Match the 88-byte studio protocol. The sender has no camera dependency.
    kernel=c.WinDLL("kernel32",use_last_error=True)
    kernel.OpenProcess.restype=wt.HANDLE
    kernel.WaitForSingleObject.argtypes=[wt.HANDLE,wt.DWORD]
    kernel.CloseHandle.argtypes=[wt.HANDLE]
    handle=kernel.OpenProcess(0x100000,False,pid)
    check(handle,"Player exited before motion")
    try:
        with socket.socket(socket.AF_INET,socket.SOCK_DGRAM) as udp:
            start=time.perf_counter()
            for i in range(3000):
                t=i/30
                time.sleep(max(0,start+t-time.perf_counter()))
                if kernel.WaitForSingleObject(handle,0)!=258:
                    return
                yaw=math.sin(t*3)
                nod=math.sin(t*2)
                blink=.93 if i%67<3 else 0.
                mouth=abs(math.sin(t*8))*.65
                udp.sendto(struct.pack("<22f", 12*nod,17*yaw,7*nod,blink,blink,mouth,.35,
                    .6*nod,-.2,max(.6*nod,0),0,max(-.6*nod,0),0,.12,.22,.48,0,0,.55,0,.6*nod,.77*yaw),
                    ("127.0.0.1",39540))
    finally:
        kernel.CloseHandle(handle)


def verify(out, width, height, seconds):
    os.environ["OPENCV_OPENCL_RUNTIME"]="disabled"
    import cv2
    import numpy as np
    cv2.setNumThreads(1)
    expected=f"{width}x{height}"
    for file in ("started.txt","ending.txt"):
        actual=(out/file).read_text().strip()
        check(actual==expected, f"WGC delivered {actual}, expected {expected}")
    log=(out/"obs.log").read_text(encoding="utf-8-sig",errors="replace")
    check("method chosen: WGC" in log and "executable: MYLG.exe" in log and
          "Recording Stop" in log and "obs-nvenc: 'simple_video_stream'" in log, "OBS setup or recording failed")
    check(not re.search(r"(monitor_capture|game_capture|wasapi_(?:input|output)_capture|dshow_input|Streaming Start)",log),
          "Unexpected OBS source or stream")
    clips=list(out.glob("*.mkv"))
    check(len(clips)==1,"Expected one local recording")
    video=cv2.VideoCapture(str(clips[0]))
    check(video.isOpened(),"Video decoder failed")
    fps=video.get(cv2.CAP_PROP_FPS)
    n=visible=green=0
    xs=[]; tops=[]; shifts=[]
    last=None
    try:
        while video.grab():
            n+=1
            if n%12:
                continue
            ok,img=video.retrieve()
            check(ok and img.shape==(1080,1920,3),"Recording dimensions")
            if last is None:
                cv2.imwrite(str(out/"sample.png"),img)
            crop=img[1080-height:,(1920-width)//2:(1920+width)//2]
            b,g,r=cv2.split(crop)
            green=max(green,float(((g>160)&(r<80)&(b<80)).mean()))
            y,x=np.where((r>110)&(b>96)&(g>90))
            if x.size>height**2*.045 and np.any(y<height*.45):
                visible+=1
                xs.append(float(x[y<height*.45].mean()+((1920-width)//2)))
                tops.append(int(y.min()+1080-height))
            gray=cv2.cvtColor(crop,cv2.COLOR_BGR2GRAY)
            if last is not None:
                shifts.append(float((cv2.absdiff(gray,last)>18).mean()))
            last=gray
    finally:
        video.release()
    check(abs(fps-60)<.1 and n>seconds*60*.9,"Short recording or unexpected fps")
    check(visible>=.98*(n//12) and green<.002,"Blank, wrong window or green screen left in scene")
    check(np.ptp(xs)>3 and np.median(shifts)>.0008,"Static or stale portrait")
    def count(pattern,default=None):
        m=re.search(pattern,log)
        if m:
            return int(m[1])
        check(default is not None, "Missing OBS count "+pattern)
        return default
    result=dict(DecodedFrames=n, VideoFPS=round(fps,2), VisibleSamples=visible, CheckedSamples=n//12,
                MaxGreenFraction=round(green,7), HeadRangePx=round(float(np.ptp(xs)),2),
                MedianHeadX=round(float(np.median(xs)),2), MedianTopY=round(float(np.median(tops)),2),
                MotionFraction=round(float(np.median(shifts)),6), OutputFrames=count(r"Total frames output: (\d+)"),
                DrawnFrames=count(r"Total drawn frames: (\d+)"),
                RenderLag=count(r"Number of lagged frames due to rendering lag/stalls: (\d+)",0),
                EncodeLag=count(r"number of skipped frames due to encoding lag: (\d+)",0))
    (out/"video.json").write_text(json.dumps(result,indent=2),encoding="utf-8")


if __name__=="__main__":
    task=sys.argv[1]
    if task=="stage":
        stage()
    elif task=="drive":
        drive(int(sys.argv[2]))
    else:
        run=Path(sys.argv[2]).resolve()
        check(run.is_relative_to(live/"diagnostics/v14") and run.relative_to(live/"diagnostics/v14").parts[0].startswith("obs-"),
              "Expected a private v14 OBS result path")
        {"setup":setup,"verify":verify}[task](run,*map(int,sys.argv[3:]))
