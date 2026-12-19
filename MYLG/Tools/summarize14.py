"""Validate the paired CPU, motion and GPU comparison and write per-case means."""
from pathlib import Path
import csv
import re
import statistics
import sys

folder = Path(__file__).resolve().parents[1]/'diagnostics/v14'

def rows(path):
    with path.open(encoding='utf-8-sig',newline='') as tab:
        return list(csv.DictReader(tab))

def summarize(name):
    data = rows(folder/(name+'.csv'))
    groups = {}
    for row in data:
        case = row['Version']
        tag = (case, row['Mode'], int(row['Hz']))
        sample = groups.setdefault(tag,{})
        i = int(row['Round'])
        if i in sample:
            raise ValueError('Duplicate test record')
        path = folder / f"{name}-{i}-{tag[1]}-{case}.log"
        contents = path.read_text(encoding='utf-8-sig')
        version = case if case in ('12','13') else '14'
        if not re.search(r'MYLG 1\.'+version[1]+r'(?:\.[1-3])? portrait=',contents) or 'Exception' in contents:
            raise ValueError(path)
        stamps = [(float(t),int(n)) for t,n in re.findall(r"t=([0-9.]+) fps=[0-9.]+ udp=([0-9]+)",contents) if float(t)>=6]
        if len(stamps)<3 or int(row['GPUSamples'])<6:
            raise ValueError('Short sample '+path.name)
        a,b = stamps[0],stamps[-1]
        sample[i] = {k:float(row[k]) for k in ('TotalCPUPercent','PlayerCPUmsSec','CaptureCPUmsSec','LauncherCPUmsSec',
            'TotalWSMiB','TotalPrivateMiB','PlayerGPU3D','PlayerVRAMMiB','PlayerThreads','FPS')}
        sample[i]['ReceivedHz'] = (b[1]-a[1])/(b[0]-a[0])
    out=[]
    if not groups or len({tuple(sorted(v)) for v in groups.values()})!=1:
        raise ValueError('Missing comparison pair')
    for (case,mode,hz),g in groups.items():
        row=dict(Version=case,Mode=mode,Hz=hz,Rounds=len(g))
        for key in next(iter(g.values())):
            row[key]=round(statistics.mean(r[key] for r in g.values()),5)
        print(row)
        out.append(row)
    with (folder/(name+'-summary.csv')).open('w',newline='',encoding='utf8') as dst:
        writer=csv.DictWriter(dst,fieldnames=list(out[0]))
        writer.writeheader()
        writer.writerows(out)

if __name__=='__main__':
    for item in sys.argv[1:] or ['baseline','isolate','highrate']:
        summarize(item)
