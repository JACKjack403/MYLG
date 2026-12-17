"""Match per-frame gameplay and total NVIDIA telemetry to the active OBS sampling periods."""
import csv
from datetime import datetime
from math import ceil
from pathlib import Path
from statistics import mean
import sys

here = Path(__file__).resolve().parents[1] / 'diagnostics/v14'
name = sys.argv[1] if len(sys.argv)>1 else 'race'

def read(file):
    with file.open(encoding='utf-8-sig') as src:
        return list(csv.DictReader(src))

game = read(here / f'game-{name}.csv')
runs = read(here / f'obs-{name}/results.csv')
with (here / f'power-{name}.csv').open(encoding='utf-8-sig') as file:
    # The process can terminate with a partially flushed last line.
    lines = file.readlines()
    if lines and not lines[-1].endswith('\n'):
        lines.pop()
    power = [(datetime.strptime(t, '%Y/%m/%d %H:%M:%S.%f').timestamp()*1000, float(w), float(clock), float(util))
             for t,w,clock,util,_ in csv.reader(lines) if t.strip()]

def group(label,run,start,end,perf=None):
    sample = [f for f in game if start<=int(f['unix_ms'])<=end and f['warmup']=='0']
    dt = sorted((float(f['frame_ms']) for f in sample), reverse=True)
    pwr = [s for s in power if start<=s[0]<=end]
    assert len(dt)>300 and len(pwr)>=5, (label,len(dt),len(pwr))
    r = dict(variant=label,run=run,frames=len(dt),fps=1000/mean(dt),
             low1=1000/mean(dt[:ceil(len(dt)/100)]),p99ms=dt[len(dt)//100],
             game_gpu_ms=mean(float(f['gpu_ms']) for f in sample if float(f['gpu_ms'])>=0),
             mean_board_W=mean(s[1] for s in pwr),mhz=mean(s[2] for s in pwr),
             card_pct=mean(s[3] for s in pwr),samples=len(pwr))
    if perf:
        for key in ('PlayerFPS','Player3DPct','OBS3DPct','PlayerVRAMMiB','OBSVRAMMiB',
                    'RenderLag','EncodeLag','VisibleSamples','CheckedSamples','DecodedFrames','PlayerCPUmsSec',
                    'CaptureCPUmsSec','OBSCPUmsSec','PlayerWSMiB','CaptureWSMiB','OBSWSMiB'):
            if key in perf: r[key]=float(perf[key])
        r['app_cpu_pct']=(r['PlayerCPUmsSec']+r['CaptureCPUmsSec'])/160
        r['sum_cpu_pct']=r['app_cpu_pct']+r['OBSCPUmsSec']/160
        r['sum_3d_pct']=r['Player3DPct']+r['OBS3DPct']
    return {k:round(v,4) if type(v)==float else v for k,v in r.items()}

t0 = int(game[0]['unix_ms'])
data = [group('game',0,t0+5500,t0+15500)]
for item in runs:
    data.append(group(item['Variant'],item['Round'],int(item['start_unix_ms']),int(item['end_unix_ms']),item))
with (here/f'game-{name}-summary.csv').open('w',newline='',encoding='utf8') as dest:
    writer=csv.DictWriter(dest,fieldnames=list(data[-1]))
    writer.writeheader()
    writer.writerows(data)
for mode in dict.fromkeys(r['variant'] for r in data):
    rows=[r for r in data if r['variant']==mode]
    print(mode,{key:round(mean(float(r[key]) for r in rows),3) for key in rows[0] if key not in ('variant','run')})

