"""Offline tests. No access to camera devices or personal calibration files."""
import contextlib
import io
from pathlib import Path
import sys
import tempfile
from unittest.mock import patch

import numpy as np
from calibration import Calibration, remap, valid


def sample(g=None):
    step = g.step if g else 0
    t = g.elapsed if g else 0
    closed = step == 1 and any(start <= t < start+.18 for start in (.75, 1.85, 3.05))
    jaw = .02
    if step == 4:
        jaw = .10 + .055*np.sin(t*9)
    if step == 5:
        jaw = .64
    if step == 6:
        jaw = .13
    return dict(eyeBlinkLeft=.77 if closed or step==2 else .065,
                eyeBlinkRight=.68 if closed or step==3 else .045,
                mouthSmileLeft=.54 if step==6 else .03, mouthSmileRight=.62 if step==6 else .05,
                jawOpen=jaw, eyeLookOutLeft=.10, eyeLookInRight=.10, eyeLookOutRight=0.,
                eyeLookInLeft=0., eyeLookUpLeft=0., eyeLookUpRight=0.,
                eyeLookDownLeft=.08, eyeLookDownRight=.08)


def exercise(c, hz, skip=False):
    c.command(b'C')
    for n in range(hz*27):
        if not c.guide:
            return
        if skip and c.guide.step in (2,3):
            c.command(b'S')
        c.tick(n/hz, sample(c.guide), np.eye(3), True)
    raise AssertionError(('stuck', c.guide.step))


def tests(root):
    for hz in (15, 20, 30, 60):
        path = root / str(hz) / 'camera.json'
        c = Calibration(path)
        exercise(c, hz, skip=hz==20)
        assert c.status == 'saved' and valid(c.profile)
        old = path.read_bytes()
        c = Calibration(path)
        assert c.status == 'loaded' and c.profile['gaze'] == [.1, -.08]
        assert set(c.profile) == {'version', 'head', 'gaze', 'floor', 'peak', 'speech', 'expressionFloor'}
        assert len(c.profile['expressionFloor']) == 11
        legacy = dict(c.profile)
        legacy.pop('expressionFloor')
        assert valid(legacy) and not valid(dict(legacy, expressionFloor=[1]))
        assert not Calibration(path.with_name('other.json')).profile
        assert remap(c.profile, (.065, .045, .02, .04)) == (0,0,0,0)
        assert remap(c.profile, (.77,.68,.64,.58)) == (1,1,1,1)
        assert remap(c.profile, (.77,.04,.08,.26))[0:2] == (1,0)
        assert remap(c.profile, (.07,.04,.08,.26))[2] > .12
        assert remap(c.profile, (.07,.04,.13,.26))[3] > .35
        curve = [remap(c.profile, (0,0,j,0))[2] for j in np.linspace(0,1,101)]
        assert np.min(np.diff(curve)) >= 0
        for level in range(9):
            c.command(str(level).encode())
            assert c.mouth_level == level
            assert c.tick(0, sample(), np.eye(3), True)[2] == 0
            assert remap(c.profile, (0,0,.64,0), 1+level*.5)[2] == 1
            speech = remap(c.profile, (0,0,c.profile['speech'],0), 1+level*.5)[2]
            if level:
                assert speech > previous
            if level == 4:
                assert .66 <= speech <= .85
            previous = speech
        assert old == path.read_bytes()
        c.command(b'C')
        c.tick(0, sample(), np.eye(3), True)
        for n in range(hz*8):
            c.tick(n/hz, None if n%2 else sample(), np.eye(3), bool(n%2))
        assert c.guide.elapsed == 0
        for n in range(hz*8):
            c.tick(8+n/hz, sample(), np.eye(3), True)
        assert c.guide.step == 1 and c.guide.retry
        for j in range(3):
            blink = sample()
            blink.update(eyeBlinkLeft=.72, eyeBlinkRight=.66)
            c.tick(16+j, blink, np.eye(3), True)
            c.tick(16+j+.3, sample(), np.eye(3), True)
        assert c.guide.step == 2
        c.command(b'X')
        assert c.guide is None and path.read_bytes() == old
        with patch('calibration.os.replace', side_effect=PermissionError):
            exercise(c, hz)
        assert c.status == 'error' and path.read_bytes() == old and list(path.parent.iterdir()) == [path]
        c.command(b'R')
        assert not c.profile and not path.exists()
        for bad in ('{', 'null', '{"version":1}', '{"floor":[0]}'):
            path.write_text(bad)
            assert Calibration(path).status == 'invalid'


def integration(video):
    """Use a real sample clip and replace only the input scores for a WPF review."""
    import capture
    original = Calibration.tick

    def feed(c, now, b, head, received):
        if b:
            b.update(sample(c.guide))
            if c.profile and not c.guide:
                b['jawOpen'] = .13  # Constant input for the live mouth slider.
        return original(c, now, b, head, received)

    sys.argv = ['capture.py','--video',str(video),'--port',sys.argv[1],*sys.argv[3:]]
    with patch.object(Calibration, 'tick', feed):
        capture.run()


if __name__ == '__main__':
    with tempfile.TemporaryDirectory() as t, contextlib.redirect_stdout(io.StringIO()):
        tests(Path(t))
    print('PASS: all rates, optional winks, speech, smiles, blink curve, saved neutral and gaze')
    print('PASS: separated devices, reload, invalid file, missing face/receiver, retry, cancel, write failure, reset')
