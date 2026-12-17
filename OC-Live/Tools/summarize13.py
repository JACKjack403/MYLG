"""Summarize completed runs and reject missing/duplicate rounds or missing pose data."""
from pathlib import Path
import csv
import re
import statistics as stats
import sys

root = Path(__file__).resolve().parents[1] / 'diagnostics' / 'v13'
metrics = ('TotalCPUPercent', 'PlayerGPU3D', 'PlayerVRAMMiB', 'TotalWSMiB', 'TotalPrivateMiB',
           'FPS', 'ReceivedHz', 'LauncherCPUmsSec', 'PlayerCPUmsSec', 'CaptureCPUmsSec',
           'LauncherWSMiB', 'PlayerWSMiB', 'CaptureWSMiB', 'CaptureThreads')
names = {'quality': '1080p', 'balanced': '720p', 'eco': '540p'}


def read(path):
    with path.open(encoding='utf-8-sig', newline='') as file:
        items = list(csv.DictReader(file))
    groups = {}
    for r in items:
        tag = (r['Mode'], int(r['Hz']))
        key = (int(r['Version']), int(r['Round']))
        if key in groups.setdefault(tag, {}):
            raise ValueError('Duplicate round')
        log = root / f"{path.stem}-{key[1]}-{tag[0]}-{key[0]}.log"
        data = log.read_text(encoding='utf-8-sig')
        if 'Exception' in data or f'MYLG 1.{key[0] % 10} portrait=' not in data:
            raise ValueError(log.name)
        timestamps = [(float(t), int(n)) for t,n in re.findall(r't=([\d.]+) fps=[\d.]+ udp=(\d+)', data)
                      if float(t) >= 6]
        if len(timestamps)<3 or not all(b[1]>a[1] for a,b in zip(timestamps,timestamps[1:])):
            raise ValueError('Too few motion samples in ' + log.name)
        t0, n0 = timestamps[0]
        t1, n1 = timestamps[-1]
        r['ReceivedHz'] = (n1-n0)/(t1-t0)
        groups[tag][key] = {m:float(r[m]) for m in metrics}
    return groups


def summarize(filename):
    rows=[]
    for (mode,hz),g in read(root / filename).items():
        rounds = sorted(set(k[1] for k in g))
        if set(g) != {(v,i) for v in (12,13) for i in rounds}:
            raise ValueError('Incomplete version pair')
        print(names[mode],hz,'Hz',len(rounds),'pairs')
        for m in metrics:
            old,new = ([g[(v,i)][m] for i in rounds] for v in (12,13))
            a,b=stats.median(old),stats.median(new)
            count = sum(y<x for x,y in zip(old,new))
            print(f'{m:19s} {a:8.3f} -> {b:8.3f}   lower in {count}/{len(rounds)}   '
                  f'range {min(old):.3f}-{max(old):.3f} / {min(new):.3f}-{max(new):.3f}')
            rows.append(dict(mode=mode,hz=hz,metric=m,pairs=len(rounds),lower=count,
                             median12=round(a,5),median13=round(b,5),difference=round(b-a,5),
                             min12=min(old),max12=max(old),min13=min(new),max13=max(new),
                             mean12=round(stats.mean(old),5),mean13=round(stats.mean(new),5)))
    if not rows:
        raise ValueError('No complete runs')
    with (root/(Path(filename).stem+'-summary.csv')).open('w',encoding='utf-8',newline='') as out:
        writer=csv.DictWriter(out,fieldnames=list(rows[0]))
        writer.writeheader()
        writer.writerows(rows)


if __name__=='__main__':
    for name in sys.argv[1:] or ['comparison.csv']:
        summarize(name)
