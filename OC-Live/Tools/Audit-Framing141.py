"""Measure visible MYLG head clearance in unscaled Unity review PNGs.

  python Tools/Audit-Framing141.py FRAME_DIR --csv margins.csv
  python Tools/Audit-Framing141.py FRAME_DIR --background green --min-gap 4

Margins count untouched rows/columns. Zero means visible contact with that
edge. Shoulders at the bottom are expected. No image is modified. Use a clean
directory without overlays. A silhouette cannot prove what was outside the
original render. To check a narrower centered output, supply --center-width.
"""
import argparse
import csv
import os
from pathlib import Path
import sys

os.environ.setdefault('OPENBLAS_NUM_THREADS', '1')
import cv2
import numpy as np


# Unity Gamma RGB (.35, .415, .52), or the live chroma key. OpenCV reads BGR.
BACKGROUNDS = {'blue': (133, 106, 89), 'green': (0, 255, 0)}
EDGES = ('top', 'left', 'right')
FIELDS = ('file', 'width', 'height', 'checked_width', 'background',
          *EDGES, 'top_x', 'left_y', 'right_y', 'raw_left', 'raw_right',
          'touch', 'status', 'error')


def silhouette(image, background, tolerance):
    # Never assume a particular corner is clear. Use all three relevant edges.
    border = np.concatenate((image[0], image[:, 0], image[:, -1])).astype(np.int16)
    choices = BACKGROUNDS if background == 'auto' else {background: BACKGROUNDS[background]}
    scores = {name: np.count_nonzero(np.max(np.abs(border - bgr), axis=1) <= tolerance)
              for name, bgr in choices.items()}
    name = max(scores, key=scores.get)
    if not scores[name]:
        # At very high zoom an avatar could touch all three edges at once.
        scores = {key: cv2.countNonZero(cv2.inRange(image, bgr, bgr)) for key, bgr in choices.items()}
        name = max(scores, key=scores.get)
        if not scores[name]:
            raise ValueError('expected blue-gray or green background not found')
    color = BACKGROUNDS[name]
    low = tuple(max(0, c - tolerance) for c in color)
    high = tuple(min(255, c + tolerance) for c in color)
    fg = cv2.bitwise_not(cv2.inRange(image, low, high))
    if cv2.countNonZero(fg) < fg.size * .01:
        raise ValueError('no visible portrait or foreground too small')
    return name, fg


def side_margin(image, mask, rows, guard):
    """Work inward from one side. Keep even one-pixel tips and detached wisps."""
    h, w = mask.shape
    distance = mask.argmax(axis=1)[rows]
    # Keep the complete upper silhouette, including dark outlines. Below it,
    # discard only confident warm skin/cardigan edges. Silver and blue strands,
    # gaps and ambiguous dark tips still count. Never join across a gap.
    valid = np.ones(len(rows), dtype=bool)
    lower = rows >= h * guard
    if lower.any():
        y = rows[lower, None]
        x = distance[lower, None] + np.arange(max(10, round(h * .03)))
        inside = x < w
        x = np.minimum(x, w - 1)
        run = np.logical_and.accumulate((mask[y, x] != 0) & inside, axis=1)
        b, _, r = image[y, x].astype(np.int16).transpose(2, 0, 1)
        warm = ((r - b >= 6) & run).sum(axis=1)
        cool = (b >= r - 3) & (b >= 125) & run
        valid[lower] = ~(~cool[:, :3].any(axis=1) & (warm >= 2) & (warm > cool.sum(axis=1)))
    best = int(np.argmin(np.where(valid, distance, w)))
    return int(distance[best]), int(rows[best]), int(distance.min())


def measure(image, background='auto', tolerance=1, guard=.60, center_width=None):
    if image is None or image.ndim != 3 or image.shape[2] not in (3, 4) or image.dtype != np.uint8:
        raise ValueError('expected 8-bit RGB PNG')
    if image.shape[2] == 4:
        if image[:, :, 3].min() != 255:
            raise ValueError('use an opaque solid-color background')
        image = cv2.cvtColor(image, cv2.COLOR_BGRA2BGR)
    h, w = image.shape[:2]
    width = w if center_width is None else center_width
    if not 0 < width <= w or (w - width) % 2:
        raise ValueError('center width must fit with equal integer side margins')
    inset = (w - width) // 2
    image = image[:, inset:inset + width]
    name, mask = silhouette(image, background, tolerance)
    rows = np.flatnonzero(mask.any(axis=1))
    if rows[0] >= h * guard:
        raise ValueError('no head in the upper picture')
    top = int(rows[0])
    left, ly, raw_left = side_margin(image, mask, rows, guard)
    right, ry, raw_right = side_margin(image[:, ::-1], mask[:, ::-1], rows, guard)
    return dict(width=w, height=h, checked_width=width, background=name, top=top,
                left=left, right=right, top_x=int(mask[top].argmax()), left_y=ly,
                right_y=ry, raw_left=raw_left, raw_right=raw_right)


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument('directory', type=Path)
    ap.add_argument('--csv', type=Path, help='CSV path, default stdout')
    ap.add_argument('--pattern', default='*.png', help='recursive filename glob')
    ap.add_argument('--background', choices=['auto', *BACKGROUNDS], default='auto')
    ap.add_argument('--tolerance', type=int, default=1, help='max per-channel background difference (0-16)')
    ap.add_argument('--guard', type=float, default=.60, help='upper fraction checked without shoulder filtering, 1 for full silhouette')
    ap.add_argument('--center-width', type=int, help='audit a narrower, centered window in source pixels')
    ap.add_argument('--min-gap', type=int, default=1, help='minimum clear pixels on each edge')
    args = ap.parse_args()
    if not 0 <= args.tolerance <= 16 or not 0 < args.guard <= 1 or args.min_gap < 1:
        ap.error('expected tolerance 0-16, guard in (0,1] and min-gap >= 1')
    paths = sorted(p for p in args.directory.rglob(args.pattern) if p.is_file() and p.suffix.lower() == '.png')
    if not paths:
        ap.error('no matching PNG frames')
    if args.csv and args.csv.suffix.lower() != '.csv':
        ap.error('output must be a .csv file')
    cv2.setNumThreads(1)
    results = []
    for path in paths:
        row = {'file': path.relative_to(args.directory).as_posix()}
        try:
            pixels = cv2.imdecode(np.frombuffer(path.read_bytes(), np.uint8), cv2.IMREAD_UNCHANGED)
            row.update(measure(pixels, args.background, args.tolerance, args.guard, args.center_width))
            row['touch'] = '|'.join(key for key in EDGES if row[key] == 0)
            row['status'] = ('TOUCH' if row['touch'] else
                             'NEAR' if min(row[key] for key in EDGES) < args.min_gap else 'OK')
        except (ValueError, cv2.error, OSError) as error:
            row.update(status='INVALID', error=str(error))
        results.append(row)
    if args.csv:
        args.csv.parent.mkdir(parents=True, exist_ok=True)
    output = args.csv.open('w', newline='', encoding='utf-8-sig') if args.csv else sys.stdout
    try:
        writer = csv.DictWriter(output, fieldnames=FIELDS, lineterminator='\n')
        writer.writeheader()
        writer.writerows(results)
    finally:
        if args.csv:
            output.close()
    stream = sys.stdout if args.csv else sys.stderr
    counts = {k: sum(r['status'] == k for r in results) for k in ('OK', 'NEAR', 'TOUCH', 'INVALID')}
    valid = [r for r in results if r['status'] != 'INVALID']
    print(f'frames={len(results)} min_gap={args.min_gap}', *(f'{k}={v}' for k, v in counts.items()), file=stream)
    if valid:
        for edge in EDGES:
            worst = min(valid, key=lambda r: r[edge])
            hits = sum(r[edge] == 0 for r in valid)
            print(f'{edge} min={worst[edge]}px contacts={hits} frame={worst["file"]}', file=stream)
    for r in [r for r in results if r['status'] == 'INVALID'][:5]:
        print(f'INVALID {r["file"]} {r["error"]}', file=stream)
    return 2 if counts['INVALID'] else int(counts['OK'] != len(results))


if __name__ == '__main__':
    sys.exit(main())
