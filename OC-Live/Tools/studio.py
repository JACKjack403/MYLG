"""Live 1.2 features. One landmarker result, no images or audio retained."""
import math
import statistics

def features(b):
    def pair(key):
        return .5 * (b.get(key+'Left', 0.) + b.get(key+'Right', 0.))
    return (b.get('mouthFunnel',0.), b.get('mouthPucker',0.), pair('mouthStretch'),
            b.get('mouthClose',0.), b.get('browInnerUp',0.),
            b.get('browOuterUpLeft',0.), b.get('browOuterUpRight',0.),
            b.get('browDownLeft',0.), b.get('browDownRight',0.),
            max(pair('eyeSquint'), pair('cheekSquint')), pair('eyeWide'))

def pose_origin(matrix):
    # Metric face pose (camera coordinates). X is mirrored for the portrait.
    x, z = float(matrix[0,3]), -float(matrix[2,3])
    return (-x/z, math.log(z)) if z > .01 and math.isfinite(x+z) else None

class Studio:
    dead = (.035,.055,.025,.06,.055,.055,.055,.05,.05,.06,.045)
    span = (.38,.50,.21,.36,.46,.42,.42,.36,.36,.39,.32)

    def __init__(self, hz, profile=None):
        self.center = (profile or {}).get('expressionFloor')
        self.origin = None
        self.samples = []
        self.count = max(6, round(.6*hz))

    def read(self, b, matrix, yaw):
        raw = features(b)
        where = pose_origin(matrix)
        if self.origin is None and where:
            self.samples.append((*where, *raw))
            if len(self.samples) >= self.count:
                med = [statistics.median(col) for col in zip(*self.samples)]
                self.origin = med[:2]
                if self.center is None:
                    self.center = [min(x, .30) for x in med[2:]]
                self.samples.clear()
        if self.center is None:
            return (0.,)*13
        out = [min(1.,max(0.,(x-c-d)/s)) for x,c,d,s in zip(raw,self.center,self.dead,self.span)]
        def axis(x, dead, span):
            return math.copysign(min(1., max(0.,abs(x)-dead)/span), x)
        x = depth = 0.
        if self.origin and where:
            x = axis(where[0]-self.origin[0],.017,.125)
            depth = axis(self.origin[1]-where[1],.045,.21)
            # Large head turns degrade translation estimates.
            depth *= max(0.,min(1.,(30- abs(yaw))/12))
        return (*out, x, depth)

