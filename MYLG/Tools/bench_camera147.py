"""Alternate camera callback microbenchmarks, without a camera or sensor polling."""
import argparse
import csv
from pathlib import Path
import subprocess
import tempfile


def main():
    here = Path(__file__).resolve().parents[1]
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('reference', type=Path, help='v1.4.6 MYLG directory')
    parser.add_argument('output', type=Path)
    args = parser.parse_args()
    clang = here/'diagnostics/toolchain/bin/clang++.exe'
    flags = '-std=c++20 -O2 -static -DNOMINMAX -DUNICODE -D_UNICODE -ffp-contract=off'.split()
    libs = '-lole32 -loleaut32 -lstrmiids -luuid -lwindowscodecs -lcrypt32 -lmfplat -lmfreadwrite -lmfuuid'.split()
    with tempfile.TemporaryDirectory() as folder:
        exes = {}
        for version, root in [('1.4.6', args.reference.resolve()), ('1.4.7', here)]:
            exe = exes[version] = Path(folder)/(version+'.exe')
            defs = ['-DREFERENCE146'] if version=='1.4.6' else []
            subprocess.run([clang, *flags, *defs, '-I', root/'native', here/'native/tests/CameraCost.cpp',
                            *libs, '-o', exe], check=True)
        with args.output.open('x', newline='', encoding='utf-8') as f:
            writer = csv.writer(f)
            writer.writerow(('Round','Version','Frames','Checksum','MicrosecondsPerFrame'))
            checksum = None
            for i in range(8):
                for version in list(exes)[::(-1 if i%2 else 1)]:
                    result = subprocess.check_output([exes[version]], timeout=10, text=True)
                    value, cost = result.split()
                    if checksum is not None and value != checksum:
                        raise RuntimeError('Unexpected RGB checksum')
                    checksum = value
                    writer.writerow((i+1,version,2048,value,float(cost)))
                    print(i+1,version,cost)


if __name__ == '__main__':
    main()
