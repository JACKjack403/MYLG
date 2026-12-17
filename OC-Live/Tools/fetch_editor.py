"""Resume a signed Unity Windows editor download in independently checked ranges."""
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
from urllib.request import urlopen, Request
import os, time, shutil, hashlib, base64

root = Path('D:/Unity/Installers')
total = 4207776656
step = 80000000
start = 2356000000
source = root / 'UnitySetup64-6000.3.30f1.exe'
url = 'https://download.unity3d.com/download_unity/2fdaaa454674/Windows64EditorInstaller/' + source.name
destination = root / 'Verified-6000.3.30f1.exe'
assert not destination.exists() and source.is_file()


def fetch(k):
    target = root / ('tail%d.part' % k)
    left = start + k * step
    right = min(left + step, total) - 1
    for n in range(100):
        pos = left + (target.stat().st_size if target.exists() else 0)
        if pos == right+1:
            print('finished', k, flush=True)
            return target
        if pos > right:
            raise RuntimeError(target)
        req = Request(url, headers={'Range': 'bytes=%d-%d' % (pos,right)})
        try:
            with urlopen(req, timeout=55) as r:
                if r.status != 206 or r.headers.get('Content-Range') != 'bytes %d-%d/%d' % (pos,right,total):
                    raise RuntimeError(str(r.headers))
                with target.open('ab') as f:
                    shutil.copyfileobj(r, f, 128*1024)
        except OSError as e:
            print('retry', k, e, flush=True)
            time.sleep(min(20, n+1))
    raise RuntimeError('timeout')


with ThreadPoolExecutor(5) as pool:
    chunks = list(pool.map(fetch, range(24)))
temp = root / 'assembled.partial'
if source.stat().st_size < start:
    raise RuntimeError('Prefix still downloading, rerun when 2356000000 bytes are available')
with temp.open('wb') as out, source.open('rb') as orig:
    left = start
    while left:
        data = orig.read(min(left,2**20))
        if not data:
            raise IOError('Short initial download')
        out.write(data)
        left -= len(data)
    for chunk in chunks:
        with chunk.open('rb') as src:
            shutil.copyfileobj(src,out,2**20)
with temp.open('rb') as f:
    digest = base64.b64encode(hashlib.file_digest(f,'md5').digest())
if digest != b'Hb47GintyW60Qzye7nqYiQ==' or temp.stat().st_size != total:
    raise ValueError(digest)
os.rename(temp,destination)
print('Unity release checksum OK', flush=True)
