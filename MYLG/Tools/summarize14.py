"""Validate the paired CPU and motion comparison and write per-case means."""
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
    versions = {row['Version'] for row in data}
    paired = versions in ({'144', '145'}, {'145', '146'}, {'146', '147'})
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
        if not re.search(r'MYLG 1\.'+version[1]+r'(?:\.[1-5])? portrait=',contents) or 'Exception' in contents:
            raise ValueError(path)
        stamps = [(float(t),int(n)) for t,n in re.findall(r"t=([0-9.]+) fps=[0-9.]+ udp=([0-9]+)",contents) if float(t)>=6]
        if len(stamps)<3 or float(row['Seconds'])<6:
            raise ValueError('Short sample '+path.name)
        a,b = stamps[0],stamps[-1]
        if paired:
            # Late shutdown can include another Unity report after the tracker
            # has closed. Use common 3 s report boundaries for both players.
            stable = [point for point in stamps if 9 <= point[0] < 22]
            if '147' in versions:
                stable = [p for p in stamps if p[0] <= 6.5 + float(row['Seconds'])]
                if len(stable) < 3:
                    raise ValueError('Insufficient steady samples ' + path.name)
                a,b = stable[0],stable[-1]
            elif '146' in versions:
                # Both 1.4.5 and 1.4.6 use the unchanged 1.4.5 player.
                stable = [point for point in stamps if 6 <= point[0] < 16]
                if len(stable) < 3:
                    raise ValueError('Insufficient steady samples ' + path.name)
                a,b = stable[0],stable[-1]
            elif len(stable) == 5:
                a,b = stable[0],stable[-1]
            row.update(FromSec=a[0],FromPacket=a[1],ToSec=b[0],ToPacket=b[1],
                       ReceivedHz=round((b[1]-a[1])/(b[0]-a[0]),5))
        sample[i] = {k:float(row[k]) for k in ('TotalCPUPercent','PlayerCPUmsSec','CaptureCPUmsSec','LauncherCPUmsSec',
            'LauncherWSMiB','PlayerWSMiB','CaptureWSMiB','TotalWSMiB','TotalPrivateMiB',
            'PlayerThreads','FPS','TotalCPUmsSec')}
        sample[i]['ReceivedHz'] = (b[1]-a[1])/(b[0]-a[0])
    out=[]
    if not groups or len({tuple(sorted(v)) for v in groups.values()})!=1:
        raise ValueError('Missing comparison pair')
    if paired:
        for case,mode,hz in groups:
            if any((v,mode,hz) not in groups for v in versions):
                raise ValueError('Missing player in '+mode)
        with (folder/(name+'-runs.csv')).open('w',newline='',encoding='utf8') as dst:
            fields = [k for k in data[0] if k != 'PythonPids']
            writer = csv.DictWriter(dst,fields,extrasaction='ignore')
            writer.writeheader()
            for row in data:
                writer.writerow(dict(row,Version='1.4.'+row['Version'][-1]))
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
