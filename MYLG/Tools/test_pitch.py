"""Offline pitch regression. Run with the character closed and no camera."""
import math
from pathlib import Path
import shutil
import socket
import struct
import subprocess
import time

import cv2
import numpy as np
from capture import pack_pose

live=Path(__file__).resolve().parents[1]
build=live/'Build/Windows'
out=live/'diagnostics/v12/forehead'
out.mkdir(parents=True,exist_ok=True)

def rotation(degrees):
    a=math.radians(degrees)
    c,s=math.cos(a),math.sin(a)
    return np.array([[1,0,0],[0,c,-s],[0,s,c]])

def packet(degrees):
    neutral=rotation(7)
    head=rotation(degrees)@neutral
    buf,yaw=pack_pose(head,neutral,(0,0,0,0))
    pitch,turn,roll=struct.unpack_from('<3f',buf)
    assert abs(pitch-degrees)<.001 and abs(turn)+abs(yaw)+abs(roll)<.001
    return buf+bytes(60)

def start(flags,log):
    startup=subprocess.STARTUPINFO()
    startup.dwFlags |= subprocess.STARTF_USESHOWWINDOW
    startup.wShowWindow=subprocess.SW_HIDE
    return subprocess.Popen([str(build/'MYLG.exe'),*flags,'--mode','quality',
        '-screen-width','1920','-screen-height','1080','-logFile',str(log)],
        startupinfo=startup,cwd=build,creationflags=subprocess.CREATE_NO_WINDOW)

def read(p):
    a=cv2.imread(str(p))
    assert a is not None and a.shape==(1080,1920,3)
    # The space under the jaw has a different background in the two modes.
    return a[315:550,840:1080].astype('f')

if __name__=='__main__':
    with socket.socket(socket.AF_INET,socket.SOCK_DGRAM) as check:
        check.bind(('127.0.0.1',39540))
    # The lighting review sets the rig to 0, +18 (chin down), -18 (chin up).
    assert start(['--lighting-review'],out/'angles.log').wait(timeout=40)==0
    ref=[read(build/'MYLG_Data'/f'Portrait-{n}.png') for n in range(3)]
    for name,angle,idx in [('center',0,0),('up',-18,2),('down',18,1)]:
        buf=packet(angle)
        log=out/(name+'.log')
        with socket.socket(socket.AF_INET,socket.SOCK_DGRAM) as udp:
            process=start(['--snapshot','--no-breath','--no-wind','--no-idle'],log)
            end=time.monotonic()+25
            while process.poll() is None and time.monotonic()<end:
                udp.sendto(buf,('127.0.0.1',39540))
                time.sleep(1/60)
            assert process.wait(timeout=10)==0
        assert 'Exception' not in log.read_text(encoding='utf-8-sig')
        path=out/(name+'.png')
        shutil.copyfile(build/'MYLG_Data/MYLG.png',path)
        image=read(path)
        # A held pose and the short fixed review settle at slightly different
        # neck heights. Allow up to two pixels for that residual translation.
        errors=[min(float(np.abs(image[2:-2]-a[2+j:len(a)-2+j]).mean())
                    for j in range(-2,3)) for a in ref]
        print(name,angle,'mean RGB difference from neutral/down/up',np.round(errors,2))
        assert np.argmin(errors)==idx and errors[idx]<3,errors
    print('PASS: calibrated pitch -> 88-byte packet -> Unity up, neutral and down')
