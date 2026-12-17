"""Short snapshot launches to check graphics initialization and shutdown."""
from pathlib import Path
import argparse, csv, subprocess

root = Path(__file__).resolve().parents[1]
p = argparse.ArgumentParser()
p.add_argument("name")
p.add_argument("--rounds",type=int,default=3)
p.add_argument("--cases",nargs="+",default=['13','14','stock','d11'])
args=p.parse_args()
opts = {'13':[], '14':[], 'stock':['--stock-render'], 'd11':['-force-d3d11'], 'd11old':['-force-d3d11'],
        'full':['--full-resolve'], 'single':['-force-gfx-direct'], 'narrow':['--narrow']}
info = subprocess.STARTUPINFO()
info.dwFlags|=subprocess.STARTF_USESHOWWINDOW
info.wShowWindow=subprocess.SW_HIDE
with (root/'diagnostics/v14'/f'exit-{args.name}.csv').open('x',newline='',encoding='utf8') as f:
    report = csv.writer(f)
    report.writerow(['round','variant','device','stock','shutdown','exit_code'])
    for i in range(args.rounds):
        for v in args.cases[::(-1 if i%2 else 1)]:
            build = root/'diagnostics/compare14'/('load13' if v in ('13','d11old') else 'load14')/'Build/Windows'
            log = build/f'exit-{args.name}-{i}-{v}.log'
            item=subprocess.run([str(build/'MYLG.exe'),'--snapshot','--no-breath','--no-wind','--no-idle','--mode','quality',
                '-screen-width','992' if v=='narrow' else '1920','-screen-height','1080','-logFile',str(log), *opts[v]],
                startupinfo=info,cwd=build,timeout=30,creationflags=subprocess.CREATE_NO_WINDOW)
            data=log.read_text(encoding='utf-8-sig',errors='replace')
            line=[i+1,v,'d3d12' if 'Direct3D 12' in data else ('d3d11' if 'Direct3D 11' in data else 'unknown'),
                  'stock=True' in data, 'Input System module state changed to: Shutdown.' in data,hex(item.returncode&0xffffffff)]
            print(line,flush=True)
            report.writerow(line)
            f.flush()
