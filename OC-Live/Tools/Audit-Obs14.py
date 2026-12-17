r"""Audit existing MYLG 1.4 recordings offline, excluding isolated overlay text.

    .\.venv\Scripts\python.exe -B Tools\Audit-Obs14.py pilot race

No capture device, OBS instance, player or playback window is used. Coordinates
refer to the 1920x1080 recording. Only the centered, bottom-aligned WGC input
region is inspected. The frame figures in the source results.csv are retained.
"""
import argparse
import csv
import os
from pathlib import Path
import re
import statistics as stats
import sys

os.environ["OPENBLAS_NUM_THREADS"] = "1"
import cv2

cv2.setNumThreads(1)
ROOT = Path(__file__).resolve().parents[1] / "diagnostics/v14"
BLACK_CUTOFF = (53, 53, 53)
WHITE = (255, 255, 255)


def check(condition, message):
    if not condition:
        raise ValueError(message)


def inspect(run, row):
    variant, mode, cycle = row["Variant"], row["Mode"], row["Round"]
    folder = ROOT / ("obs-" + run) / f"{cycle}-{mode}-{variant}"
    check(folder.resolve().is_relative_to(ROOT), "Unexpected input path")
    files = list(folder.glob("*.mkv"))
    check(len(files) == 1, f"Expected one MKV in {folder}")
    w, h = int(row["Width"]), int(row["Height"])
    left, upper = (1920-w)//2, 1080-h
    for name in ("started.txt", "ending.txt"):
        check((folder/name).read_text().strip() == f"{w}x{h}", f"Unexpected source size in {folder}")
    cap = cv2.VideoCapture(str(files[0]), cv2.CAP_FFMPEG)
    check(cap.isOpened(), f"Cannot decode {files[0]}")
    fps = cap.get(cv2.CAP_PROP_FPS)
    check(abs(fps-60) < .1, "Expected 60 fps")
    stride = round(fps*.2)
    centers, tops, changes, areas, side_gaps = [], [], [], [], []
    total = detected_osd = corner_overlap = max_green = 0
    previous = None
    try:
        while True:
            ok, frame = cap.read()
            if not ok:
                break
            check(frame.shape == (1080, 1920, 3), "Unexpected canvas size")
            region = frame[upper:, left:left+w]
            total += 1
            green = cv2.inRange(region, (0, 161, 0), (79, 255, 79))
            max_green = max(max_green, cv2.countNonZero(green))

            # Detect the orange/blue telemetry text in the corner independently.
            # A bounding-box overlap is a warning, not proof of an occluded pixel.
            corner = region[:85, :216]
            orange = cv2.inRange(corner, (0, 65, 170), (105, 195, 255))
            cyan = cv2.inRange(corner, (135, 55, 0), (255, 193, 105))
            osd = cv2.countNonZero(orange) >= 28 and cv2.countNonZero(cyan) >= 28
            detected_osd += int(osd)

            # Keep only the largest connected bright silhouette, so individual
            # text glyphs cannot determine the portrait's top or center.
            binary = cv2.inRange(region, BLACK_CUTOFF, WHITE)
            n, labels, boxes, _ = cv2.connectedComponentsWithStats(binary, connectivity=8)
            if n < 2:
                continue
            index = 1 + int(boxes[1:, cv2.CC_STAT_AREA].argmax())
            x, y, width, height, area = map(int, boxes[index])
            if area < h*h*.045 or y > h*.45 or height < h*.45:
                continue
            body = cv2.compare(labels, index, cv2.CMP_EQ)
            head = cv2.moments(body[:int(h*.45)], binaryImage=True)
            if not head["m00"]:
                continue
            corner_overlap += int(osd and cv2.countNonZero(body[:85,:216]) > 0)
            tops.append(upper+y)
            centers.append(left + head["m10"]/head["m00"])
            areas.append(area)
            side_gaps.append(min(x, w-x-width))
            if (total-1) % stride == 0:
                gray = cv2.cvtColor(region, cv2.COLOR_BGR2GRAY)
                if previous is not None:
                    last_gray, last_body = previous
                    union = cv2.bitwise_or(last_body, body)
                    diff = cv2.compare(cv2.absdiff(gray, last_gray), 18, cv2.CMP_GT)
                    changed = cv2.countNonZero(cv2.bitwise_and(diff, union))
                    changes.append(changed / cv2.countNonZero(union))
                previous = (gray, body)
    finally:
        cap.release()
    check(total == int(row["DecodedFrames"]), f"Recording frame count changed in {folder}")
    check(centers and changes, f"No visible moving portrait in {folder}")
    span = max(centers)-min(centers)
    change = stats.median(changes)
    visible = len(tops)
    passed = (visible >= .98*total and max_green/(w*h)<.002 and span>3 and change>.0008
              and min(side_gaps)>0 and float(row["PacketHz"])>=20)
    return dict(Run=run, Round=cycle, Mode=mode, Variant=variant, Width=w, Height=h,
                VideoFrames=total, VisibleFrames=visible, TopMinY=min(tops),
                TopMedianY=stats.median(tops), TopMaxY=max(tops),
                HeadCenterMedianX=round(stats.median(centers),2), HeadRangePx=round(span,2),
                MinSideGapPx=min(side_gaps), MedianForegroundPx=stats.median(areas),
                ChangeSamples=len(changes), MedianChangedPct=round(100*change,3),
                MaxGreenPixels=max_green, OverlayFrames=detected_osd,
                OverlayBoxOverlapFrames=corner_overlap, PacketHz=row["PacketHz"],
                PlayerFPS=row["PlayerFPS"], RenderLag=row["RenderLag"], EncodeLag=row["EncodeLag"],
                MotionVisiblePass=int(passed), File=files[0].relative_to(ROOT).as_posix())


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("runs", nargs="*", default=["pilot", "race"])
    runs = parser.parse_args().runs
    rows = []
    for run in runs:
        check(re.fullmatch(r"[\w-]+", run), "Invalid run name")
        with (ROOT/f"obs-{run}/results.csv").open(encoding="utf-8-sig", newline="") as data:
            for source in csv.DictReader(data):
                item = inspect(run, source)
                rows.append(item)
                print(run, item["Round"], item["Variant"], "frames", item["VisibleFrames"],
                      "/", item["VideoFrames"], "top", item["TopMedianY"], "head span",
                      item["HeadRangePx"], "OSD", item["OverlayFrames"], "corner overlap",
                      item["OverlayBoxOverlapFrames"], flush=True)
    check(rows, "Missing recordings")
    with (ROOT/"obs-audit.csv").open("w", encoding="utf-8", newline="") as target:
        writer = csv.DictWriter(target, fieldnames=rows[0])
        writer.writeheader()
        writer.writerows(rows)
    if not all(r["MotionVisiblePass"] for r in rows):
        print("Review failed rows in obs-audit.csv", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
