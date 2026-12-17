"""Offline feature mapping tests, including the real tracker over loopback."""
from pathlib import Path
import socket
import struct
import subprocess
import sys

import numpy as np
from studio import Studio

for rate in (15,20,30,60):
    matrix=np.eye(4)
    matrix[2,3]=-50
    studio=Studio(rate)
    b=dict(mouthFunnel=.05,mouthPucker=.04,browOuterUpLeft=.09,browDownRight=.04)
    for i in range(rate):
        assert max(map(abs,studio.read(b,matrix,0)))==0
    matrix[0,3]=-9
    matrix[2,3]=-37
    b.update(mouthPucker=.8,browOuterUpLeft=.6,browDownRight=.5)
    out=studio.read(b,matrix,0)
    assert out[1]==out[5]==out[8]==out[11]==out[12]==1 and out[6]==out[7]==0
    assert studio.read(b,matrix,36)[12]==0
    matrix[0,3]=13
    matrix[2,3]=-68
    assert studio.read(b,matrix,0)[11:]==(-1,-1)
    matrix[2,3]=np.nan
    assert studio.read(b,matrix,0)[11:]==(0,0)
print('PASS: 4 rates, neutral, lips, independent brows, signed X/Z, rotation and invalid depth')
for flags in (['--studio'],['--studio','--no-gaze'],['--studio','--legacy']):
    with socket.socket(socket.AF_INET,socket.SOCK_DGRAM) as s:
        s.bind(('127.0.0.1',0))
        s.settimeout(1)
        cmd=[sys.executable,str(Path(__file__).with_name('test_capture.py')),str(s.getsockname()[1]),'36','--hz','30',*flags]
        subprocess.run(cmd,check=True,timeout=30)
        fmt='<7f' if '--legacy' in flags else '<22f'
        rows=np.array([struct.unpack(fmt,s.recv(256)) for i in range(36)])
        assert np.isfinite(rows).all()
        if rows.shape[1]==22:
            assert np.abs(rows[:,7:]).max()<=1 and rows[:,9:20].min()>=0
            if '--no-gaze' in flags:
                assert not rows[:,7:9].any()
            else:
                assert rows[:,7:9].any()
        print('PASS:',flags,len(rows),struct.calcsize(fmt),'bytes')
