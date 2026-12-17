"""Estimate overlay glyph clearance on the existing 720p pilot and race files.

No app is launched. Use the union of visible glyphs in the empty left margin of
the wide recordings, and a bright connected hair silhouette in the corresponding
top-left part of the narrow source. This is a screen-space estimate for these
recordings and this specific telemetry layout, not a guarantee for other overlays.
"""
import csv
import os
from pathlib import Path

os.environ["OPENBLAS_NUM_THREADS"] = "1"
import cv2
import numpy as np

cv2.setNumThreads(1)
root = Path(__file__).resolve().parents[1]/"diagnostics/v14"


def frames(row):
    path = (root/row["File"]).resolve()
    if not path.is_relative_to(root) or not path.is_file() or path.suffix != ".mkv":
        raise ValueError(path)
    video = cv2.VideoCapture(str(path), cv2.CAP_FFMPEG)
    count = 0
    try:
        while True:
            ok, image = video.read()
            if not ok:
                break
            count += 1
            yield image
    finally:
        video.release()
    if count != int(row["VideoFrames"]):
        raise ValueError("Partial decoding")


def main():
    with (root/"obs-audit.csv").open(encoding="utf-8") as f:
        rows = [r for r in csv.DictReader(f) if r["Height"] == "720"]
    probe = np.zeros((180,360), dtype=np.uint8)
    wide_count = 0
    for row in rows:
        if row["Width"] == "1280":
            for frame in frames(row):
                wide_count += 1
                rgb = frame[360:445,320:536]
                # All telemetry colors on a black background. Ignore faint
                # compression noise, then add a two-pixel margin below.
                glyphs = cv2.bitwise_not(cv2.inRange(rgb,(0,0,0),(50,50,50)))
                cv2.bitwise_or(probe[:85,:216],glyphs,dst=probe[:85,:216])
    if not wide_count or cv2.countNonZero(probe) < 250:
        raise ValueError("No usable overlay template")
    probe = cv2.dilate(probe,np.ones((5,5),dtype=np.uint8))
    distance = cv2.distanceTransform(cv2.bitwise_not(probe),cv2.DIST_L2,cv2.DIST_MASK_PRECISE)
    records = []
    for row in rows:
        if row["Width"] != "672":
            continue
        gaps = []
        for frame in frames(row):
            # Same pixel scale and bottom-center alignment as the wide clip.
            corner = frame[360:540,624:984]
            binary = cv2.inRange(corner,(53,53,53),(255,255,255))
            n, labels, boxes, _ = cv2.connectedComponentsWithStats(binary,connectivity=8)
            if n < 2:
                raise ValueError("Missing portrait")
            index = 1+int(boxes[1:,cv2.CC_STAT_AREA].argmax())
            if boxes[index,cv2.CC_STAT_AREA] < 1000:
                raise ValueError("No substantial hair region in corner")
            mask = cv2.compare(labels,index,cv2.CMP_EQ)
            gaps.append(cv2.minMaxLoc(distance,mask=mask)[0])
        result = dict(Run=row["Run"],Round=row["Round"],Frames=len(gaps),
                      TemplateFrames=wide_count, GlyphPaddingPx=2,
                      MinGapPx=round(min(gaps),2), ClosestFrame=int(np.argmin(gaps)),
                      MaskOverlapFrames=sum(g<=0 for g in gaps))
        records.append(result)
        print(result,flush=True)
    with (root/"obs-overlay.csv").open("w",encoding="utf-8",newline="") as f:
        writer=csv.DictWriter(f,fieldnames=records[0])
        writer.writeheader()
        writer.writerows(records)


if __name__=="__main__":
    main()
