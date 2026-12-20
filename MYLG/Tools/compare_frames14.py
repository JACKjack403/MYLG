"""Compare full or center-cropped MYLG Windows review captures without writing files.

Usage: python compare_frames14.py path/to/reference/Windows path/to/test/Windows
Exit 0 requires identical decoded RGB pixels and exact per-frame log lines.
"""
import argparse
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
import os
import re

os.environ["OPENCV_OPENCL_RUNTIME"]="disabled"
import cv2
import numpy as np


# Log name, image subdirectory, count, ordered records emitted for each frame.
# Lighting writes six images without emitting any per-frame records.
REVIEWS = (
    ("lighting", "", 6, ()),
    ("studio", "Studio", 330, ("MYLG studio",)),
    ("motion", "Motion", 330, ("OC hair", "OC fringe", "MYLG tufts", "OC body", "OC dynamics")),
    ("expression", "Expressions", 450, ("OC expression",)),
)
FIELDS = {
    "OC hair": "upper root",
    "OC fringe": "tip",
    "MYLG tufts": "center left brow sweep",
    "OC body": "pitch yaw roll headError",
    "OC dynamics": "gap swing fringe ends contact",
    "OC expression": "breath idle x y blink",
}
NUMBER = r"(-?\d+\.\d+)"
PATTERNS = {key: re.compile(" ".join(f"{field}={NUMBER}" for field in fields.split()))
            for key, fields in FIELDS.items()}
PATTERNS["MYLG studio"] = re.compile(",".join([NUMBER] * 20) + " " + ",".join([NUMBER] * 5))
PREFIXES = tuple(key + " " for key in PATTERNS)


def records(path, count, keys):
    lines = path.read_text(encoding="utf-8-sig").splitlines()
    if not any(line.startswith("OC mode=") for line in lines):
        raise ValueError(f"{path} has no review mode header")
    rows = [line for line in lines if line.startswith(PREFIXES)]
    expected = count * len(keys)
    if len(rows) != expected:
        raise ValueError(f"{path} expected {expected} state lines, found {len(rows)}")
    values = []
    for index, line in enumerate(rows):
        frame, kind = divmod(index, len(keys))
        key = keys[kind]
        prefix = f"{key} {frame} "
        match = PATTERNS[key].fullmatch(line.removeprefix(prefix))
        if not line.startswith(prefix) or not match:
            raise ValueError(f"{path} expected {prefix!r} with complete metrics, found {line!r}")
        values.append(tuple(map(float, match.groups())))
    return rows, values


def decode(data, path):
    if not data.startswith(b"\x89PNG\r\n\x1a\n"):
        raise ValueError(f"{path} is not a PNG")
    pixels = cv2.imdecode(np.frombuffer(data, np.uint8), cv2.IMREAD_UNCHANGED)
    if pixels is None or pixels.ndim != 3 or pixels.shape[2] != 3 or pixels.dtype != np.uint8:
        raise ValueError(f"{path} is not a readable RGB24 screenshot")
    return pixels


narrow = False

def image_diff(left, right):
    a, b = left.read_bytes(), right.read_bytes()
    first = decode(a, left)
    if a == b and not narrow:  # Equal encoded images still need one decode to detect corrupt captures.
        return first.shape[:2], 0, 0, True
    second = decode(b, right)
    if narrow:
        w={1920:992,1280:672,960:512}[first.shape[1]]
        trim=(first.shape[1]-w)//2
        first=first[:,trim:trim+w,:]
    if first.shape != second.shape:
        raise ValueError(f"{left.name} dimensions differ: {first.shape} vs {second.shape}")
    diff = cv2.absdiff(first, second)
    changed = np.count_nonzero(np.any(diff, axis=2))
    return first.shape[:2], changed, int(diff.max()), False


def compare(roots, log, folder, count, keys, pool):
    dirs = [root / "MYLG_Data" / folder for root in roots]
    names = [f"frame-{i:03d}.png" if folder else f"Portrait-{i}.png" for i in range(count)]
    for directory in dirs:
        actual = {p.name for p in directory.glob("frame-*.png" if folder else "Portrait-*.png")}
        missing, extra = set(names) - actual, actual - set(names)
        if missing or extra:
            raise ValueError(f"{directory} missing {len(missing)} {sorted(missing)[:3]}, "
                             f"unexpected {len(extra)} {sorted(extra)[:3]}")

    (a, va), (b, vb) = [records(root / f"{log}.log", count, keys) for root in roots]
    changed = [i for i, (x, y) in enumerate(zip(a, b)) if x != y]
    state_max = max((abs(x - y) for i in changed for x, y in zip(va[i], vb[i])), default=0.0)
    if changed:
        print(f"  first state mismatch in {log}.log\n  ref: {a[changed[0]]}\n  new: {b[changed[0]]}")

    results = list(pool.map(image_diff, *[[directory / name for name in names] for directory in dirs]))
    sizes = {size for size, *_ in results}
    if len(sizes) != 1:
        raise ValueError(f"{log} has inconsistent frame sizes {sizes}")
    height, width = sizes.pop()
    different = [name for name, (_, pixels, _, _) in zip(names, results) if pixels]
    pixels = sum(item[1] for item in results)
    peak = max(item[2] for item in results)
    identical_bytes = sum(item[3] for item in results)
    if different:
        worst = max(range(count), key=lambda i: results[i][2])
        print(f"  first differing frame {different[0]}, peak error in {names[worst]}")
    print(f"{log:10} {width}x{height}  frames equal {count - len(different)}/{count} "
          f"(byte-identical PNGs {identical_bytes})  changed pixels {pixels}  max RGB delta {peak}/255")
    if keys:
        print(f"           state lines equal {len(a) - len(changed)}/{len(a)}  max numeric delta {state_max:.7g}")
    elif log == "lighting":
        print("           no per-frame lighting state lines emitted")
    return count - len(different), len(a) - len(changed), pixels, peak, state_max


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("reference", type=Path)
    parser.add_argument("candidate", type=Path)
    global narrow
    parser.add_argument('--narrow',action='store_true')
    parser.add_argument('--framing',action='store_true',help='Also compare 600 extreme framing stress frames at 30 FPS')
    args = parser.parse_args()
    narrow = args.narrow
    roots = args.reference, args.candidate
    summaries = []
    with ThreadPoolExecutor(max_workers=4) as pool:
        for review in REVIEWS:
            try:
                summaries.append(compare(roots, *review, pool))
            except (OSError, ValueError, cv2.error) as exc:
                print(f"FAIL {review[0]}: {exc}")
        if args.framing:
            if narrow:
                parser.error('Extreme framing has no narrow variant')
            def framing(root):
                lines = (root / 'framing.log').read_text(encoding='utf-8-sig').splitlines()
                rows = [line for line in lines if line.startswith('MYLG safe ')]
                if len(rows) != 600 or any(not row.startswith(f'MYLG safe {i} ') for i,row in enumerate(rows)):
                    raise ValueError(f'Incomplete framing review in {root}')
                return rows
            records_a, records_b = map(framing, roots)
            if records_a != records_b:
                raise ValueError('Framing state differs')
            summaries.append(compare(roots, 'framing', 'Framing30', 600, (), pool))
            print('           framing positions and margins equal 600/600')
    if len(summaries) != len(REVIEWS) + int(args.framing):
        print("FAIL incomplete or invalid capture")
        return 1
    frames, states, pixels, peaks, deltas = zip(*summaries)
    expected = 1716 if args.framing else 1116
    passed = sum(frames) == expected and sum(states) == 2430
    print(f"{'PASS' if passed else 'FAIL'}  frames equal {sum(frames)}/{expected}  "
          f"state lines equal {sum(states)}/2430  changed pixels {sum(pixels)}  "
          f"max RGB delta {max(peaks)}/255  max numeric delta {max(deltas):.7g}")
    return 0 if passed else 1


if __name__ == "__main__":
    raise SystemExit(main())
