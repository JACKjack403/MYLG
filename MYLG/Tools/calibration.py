"""Device-specific calibration. Only aggregate parameters are persisted."""
import json
import math
import os
from pathlib import Path
import tempfile

import numpy as np
from studio import features


def gaze_pair(b):
    return (.5 * (b['eyeLookOutLeft'] - b['eyeLookInLeft']
                  + b['eyeLookInRight'] - b['eyeLookOutRight']),
            .5 * (b['eyeLookUpLeft'] + b['eyeLookUpRight']
                  - b['eyeLookDownLeft'] - b['eyeLookDownRight']))


def valid(p):
    if not isinstance(p, dict) or p.get('version') != 1:
        return False
    for key, shape in [('floor',(4,)), ('peak',(4,)), ('gaze',(2,)), ('head',(3,3))]:
        a = np.asarray(p.get(key))
        if a.shape != shape or a.dtype.kind not in 'fiu' or not np.isfinite(a).all() or np.max(abs(a)) > 1.05:
            return False
    if 'expressionFloor' in p:
        floor = np.asarray(p['expressionFloor'])
        if floor.shape != (11,) or floor.dtype.kind not in 'fiu' or not np.isfinite(floor).all() or floor.min()<0 or floor.max()>1:
            return False
    r = np.asarray(p['head'])
    if not np.allclose(r @ r.T, np.eye(3), atol=.05) or np.linalg.det(r) < .95:
        return False
    return (all(0 <= l < h <= 1 and h-l >= .01 for l,h in zip(p['floor'], p['peak']))
            and type(p.get('speech')) in (int,float) and p['floor'][2] < p['speech'] < p['peak'][2])


def save(path, profile):
    if not valid(profile):
        raise ValueError('Invalid calibration')
    path.parent.mkdir(parents=True, exist_ok=True)
    tmp = None
    try:
        with tempfile.NamedTemporaryFile(dir=path.parent, delete=False, mode='w', encoding='utf8') as f:
            tmp = Path(f.name)
            json.dump(profile, f, allow_nan=False)
            f.flush()
            os.fsync(f.fileno())
        os.replace(tmp, path)
    finally:
        if tmp is not None:
            tmp.unlink(missing_ok=True)


def mouth_curve(jaw, gain):
    # Increase small openings most. The closed position and the maximum
    # stay fixed, and there is no hard clipping during ordinary speech.
    return gain*jaw/(1 + (gain-1)*jaw)


def remap(p, values, gain=3.):
    if not p:
        left, right, jaw, smile = values
        return left, right, mouth_curve(jaw, gain), smile
    low, high = p['floor'], p['peak']
    left, right, jaw, smile = [min(1., max(0., (v-l)/(h-l)))
                               for v,l,h in zip(values, low, high)]
    # Bend the jaw curve at normal speech, leaving room for a wide mouth.
    knee = (p['speech']-low[2])/(high[2]-low[2])
    level = max(.40, min(.65, knee))
    jaw = level*jaw/knee if jaw <= knee else level + (1-level)*(jaw-knee)/(1-knee)
    jaw = mouth_curve(jaw, gain)
    # Partially compensate for Unity's smile attenuation during speech.
    smile = min(1., smile**.85 * (1 + .55*jaw))
    return left*left*(3-2*left), right*right*(3-2*right), jaw, smile


class Guide:
    # Neutral, three blinks, optional left/right winks, speech, wide jaw, smile.
    durations = (3., 4., 2., 2., 4., 2.5, 3.5)

    def __init__(self):
        self.step = 0
        self.data = {}
        self.restart()

    def restart(self, retry=False):
        self.elapsed = 0.
        self.last = None
        self.samples = []
        self.expression_samples = []
        self.retry = retry
        self.peaks = []
        self.closed = False

    @property
    def blinks(self):
        return len(self.peaks)

    def advance(self):
        self.step += 1
        self.restart()

    def feed(self, now, values, eyes, head):
        if self.last is not None:
            self.elapsed += min(.1, now-self.last)
        self.last = now
        if self.elapsed < .35:
            return
        if self.step == 1:
            diff = min(values[i]-self.data['floor'][i] for i in (0, 1))
            if diff > .15 and not self.closed:
                self.peaks.append(values[:2])
                self.closed = True
            if self.closed:
                self.peaks[-1] = tuple(max(a,b) for a,b in zip(self.peaks[-1], values[:2]))
            if diff < .07:
                self.closed = False
            # Keep completed blinks even when a short blink was missed at 15 Hz.
            if self.elapsed >= self.durations[1] and self.blinks < 3:
                self.elapsed = self.durations[1]
                self.retry = True
                return
        else:
            self.samples.append((*values, *eyes, *head.ravel()))
        if self.elapsed < self.durations[self.step]:
            return
        if (self.step != 1 and len(self.samples) < 10) or not self.finish_step():
            self.restart(retry=True)
        elif self.step == 6:
            return self.data
        else:
            self.advance()

    def finish_step(self):
        a = np.array(self.samples)
        p = self.data
        if self.step == 0:
            mid = np.median(a, axis=0)
            if max(mid[:2]) > .52 or mid[2] > .20 or mid[3] > .55:
                return False
            # Pick a real rotation near the median to preserve orthogonality.
            r = a[:, 6:]
            best = np.argmin(np.linalg.norm(r-mid[6:], axis=1))
            noise = np.median(np.abs(a[:, :4]-mid[:4]), axis=0)
            low = mid[:4] + np.minimum([.08,.08,.035,.08], 3*noise + [.025,.025,.008,.025])
            if self.expression_samples:
                p['expressionFloor'] = np.median(self.expression_samples,axis=0).clip(0,1).tolist()
            p.update(version=1, floor=low.tolist(), peak=[0.]*4,
                     gaze=mid[4:6].tolist(), head=r[best].reshape(3,3).tolist())
        elif self.step == 1:
            if self.blinks < 3:
                return False
            for i in (0, 1):
                low = p['floor'][i]
                peak = np.median([pair[i] for pair in self.peaks])
                p['peak'][i] = float(low + .85*(peak-low))
        elif self.step in (2, 3):
            i = self.step-2
            winks = a[a[:, i]-a[:, 1-i] > .12, i]
            if len(winks) < 2 or np.max(winks) < p['floor'][i]+.15:
                return False
            low = p['floor'][i]
            peak = low + .88*(np.percentile(winks, 90)-low)
            p['peak'][i] = float(.7*p['peak'][i] + .3*peak)
        elif self.step == 4:
            speech = float(np.percentile(a[:, 2], 82))
            if speech < p['floor'][2]+.015:
                return False
            p['speech'] = speech
        elif self.step == 5:
            low = p['floor'][2]
            peak = float(np.percentile(a[:, 2], 90))
            if peak < low+.10:
                return False
            p['peak'][2] = peak
            p['speech'] = min(p['speech'], low + .75*(peak-low))
        else:
            peak = float(np.percentile(a[:, 3], 85))
            if peak < p['floor'][3]+.07:
                return False
            p['peak'][3] = peak
        return True


class Calibration:
    def __init__(self, path, mouth_level=4):
        self.path = path
        self.mouth_level = mouth_level
        self.profile = self.guide = None
        self.status = 'default'
        self.monitor = False
        self.reporting = True
        self.next_report = 0
        self.report = print
        if path and path.exists():
            try:
                profile = json.loads(path.read_text(encoding='utf8'))
                if not valid(profile):
                    raise ValueError
                self.profile = profile
                self.status = 'loaded'
            except (OSError, ValueError, TypeError, OverflowError):
                self.status = 'invalid'

    def command(self, cmd):
        self.next_report = 0
        if cmd in (b'Q', b'U'):
            self.reporting = cmd == b'U'
            return
        if b'0' <= cmd <= b'8':
            self.mouth_level = int(cmd)
        elif cmd == b'M':
            self.monitor = True
        elif cmd in (b'N', b'X'):
            self.monitor = cmd == b'X'
            if self.guide:
                self.guide = None
                self.status = 'cancelled'
        elif cmd == b'C' and self.path:
            self.monitor = True
            self.guide = Guide()
            self.status = 'running'
        elif cmd == b'S' and self.guide and self.guide.step in (2,3):
            self.guide.advance()
        elif cmd == b'R' and self.path and not self.guide:
            try:
                self.path.unlink(missing_ok=True)
                self.profile = None
                self.status = 'reset'
            except OSError:
                self.status = 'error'

    def tick(self, now, b, head, received):
        values = ((b['eyeBlinkLeft'], b['eyeBlinkRight'], b['jawOpen'],
                   .5*(b['mouthSmileLeft']+b['mouthSmileRight'])) if b else (0.,)*4)
        if self.guide:
            if not b or not received:
                self.guide.last = None
            else:
                if self.guide.step==0 and self.guide.elapsed>=.35:
                    self.guide.expression_samples.append(features(b))
                result = self.guide.feed(now, values, gaze_pair(b), head)
                if result:
                    try:
                        save(self.path, result)
                        self.profile = result
                        self.status = 'saved'
                    except (ValueError, OSError):
                        self.status = 'error'
                    self.guide = None
                    self.next_report = 0
        output = remap(self.profile, values, 1 + self.mouth_level*.5)
        if self.reporting and self.path and now >= self.next_report:
            g = self.guide
            step = g.step if g else -1
            left = math.ceil(g.durations[step]-g.elapsed) if g else 0
            progress = round((sum(g.durations[:step])+g.elapsed)*100/sum(g.durations)) if g else 0
            self.report('CAL', self.status, int(bool(self.profile)), int(bool(b)), int(received),
                  step, left, progress, int(bool(g and g.retry)), g.blinks if g else 0,
                  *(round(100*v) for v in (values if g else output)), flush=True)
            self.next_report = now + (.08 if self.monitor else .5)
        return output
