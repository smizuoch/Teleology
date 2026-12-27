"""Conservative rectangle occlusion property tests. Run with Python 3 + NumPy.

The candidate calculation uses float32 math. The reference instead traces the
eight actual transformed mesh-box corners against the wall in world space
using float64. A rectangular wall's shadow volume is convex, so containing all
eight corners is sufficient to contain the entire box. This tests the geometric
predicate, not shader dispatch, camera integration or VRChat performance.
"""
from itertools import product
import json
import numpy as np

CORNERS = np.array(list(product((-1., 1.), repeat=3)))
SEED = 48261

def matvec(a, v):
    return (a @ v[..., None])[..., 0]

def wall_test(e, c, h, b):
    """Simulate the per-instance test using wall coordinates, all float32."""
    w = -e
    delta = c - e
    d, q = abs(delta[:, 2:3]), abs(w[:, 2:3])
    hz = h[:, 2:3]
    lhs = abs(q * delta[:, :2] - w[:, :2] * d) + q * h[:, :2] + abs(w[:, :2]) * hz
    rhs = (b - 0.01) * (d - hz)
    assert lhs.dtype == rhs.dtype == np.float32
    return ((w[:, 2] * delta[:, 2] > 0) & (q[:, 0] > 0.01) &
            ((d - hz)[:, 0] > q[:, 0] + 0.01) & (lhs < rhs).all(axis=1))

def ray_reference(o, axes, b, eye, transform, translation, pivot, half):
    o, axes, b, eye, transform, translation, pivot, half = (
        x.astype(np.float64) for x in (o, axes, b, eye, transform, translation, pivot, half))
    corners = pivot[:, None] + CORNERS * half[:, None]
    world = corners @ transform.transpose(0, 2, 1) + translation[:, None]
    ray = world - eye[:, None]
    normal = np.cross(axes[:, 0], axes[:, 1])
    denominator = (ray * normal[:, None]).sum(axis=2)
    numerator = ((o - eye) * normal).sum(axis=1)
    t = np.divide(numerator[:, None], denominator, out=np.zeros_like(denominator),
                  where=denominator != 0)
    hit = eye[:, None] + t[..., None] * ray
    uv = ((hit - o[:, None]) @ np.linalg.inv(axes))[:, :, :2]
    crossed = (t > 0) & (t < 1) & (abs(uv) < b[:, None]).all(axis=2)
    return crossed.all(axis=1), crossed.any(axis=1)

def random_frames(rng, count):
    a = rng.normal(size=(count, 3, 3))
    axes, _ = np.linalg.qr(a)
    axes[:, 2] = np.cross(axes[:, 0], axes[:, 1])
    return axes

def cases(rng, count):
    o = rng.uniform(-900, 900, (count, 3))
    axes = random_frames(rng, count)
    b = rng.uniform(.25, 9, (count, 2))
    eye_side = rng.choice([-1., 1.], count)
    eye_local = rng.uniform(-10, 10, (count, 3))
    eye_local[:, 2] = eye_side * rng.uniform(.012, 24, count)
    eye = o + matvec(axes.transpose(0, 2, 1), eye_local)
    target = rng.uniform(-12, 12, (count, 3))
    target[:, 2] = -eye_side * rng.uniform(-5, 20, count)
    n = count // 4
    edge_x = rng.choice([-1., 1.], n) * (b[:n, 0] + rng.uniform(-.02, .02, n))
    eye_local[:n, 2] = eye_side[:n] * rng.uniform(6., 20., n)
    eye[:n] = o[:n] + matvec(axes[:n].transpose(0, 2, 1), eye_local[:n])
    target[:n, 0] = edge_x + target[:n, 2] / eye_local[:n, 2] * (eye_local[:n, 0] - edge_x)
    pivot = rng.uniform(-1., 1., (count, 3))
    half = rng.uniform(.02, 1., (count, 3))
    half[:n] *= .004
    shear = np.broadcast_to(np.eye(3), (count, 3, 3)).copy()
    shear[:, 0, 1:] = rng.uniform(-.75, .75, (count, 2))
    transform = (random_frames(rng, count) @ shear) * rng.uniform(.02, 3., (count, 1, 3))
    transform[::3, :, 1] *= -1
    translation = o + matvec(axes.transpose(0, 2, 1), target) - matvec(transform, pivot)
    return tuple(x.astype('f4') for x in (o, axes, b, eye, transform, translation, pivot, half))

def controls():
    f = lambda data: np.asarray(data, dtype='f4')
    eye = f([[0, 0, 2], [0, 0, -2], [0, 0, 2], [0, 0, 2], [0, 0, 2],
             [0, 0, 2], [0, 0, 2], [0, 0, .009], [0, 0, 2], [0, 0, 2]])
    c = f([[0, 0, -2], [0, 0, 2], [1.9, 0, -2], [0, 0, 1], [0, 0, -.1],
           [0, 0, 2], [0, 0, 3], [0, 0, -2], [0, 2.1, -2], [1.999, 0, -2]])
    b = np.ones((len(c), 2), dtype='f4')
    h = np.full_like(c, .2)
    h[-1] *= .0001
    result = wall_test(eye, c, h, b)
    assert result.tolist() == [True, True] + [False] * 8, result
    assert wall_test(eye, c, np.zeros_like(h), b)[2], 'center-only negative control'
    return len(c)

def main():
    rng = np.random.default_rng(SEED)
    total = rejected = fully_hidden = partial = center_errors = positive = negative = 0
    for _ in range(50):
        data = cases(rng, 2048)
        o, axes, b, eye, transform, translation, pivot, half = data
        e = matvec(axes, eye - o)
        c = matvec(axes, matvec(transform, pivot) + translation - o)
        h = matvec(abs(axes @ transform), half)
        candidate = wall_test(e, c, h, b)
        exact, any_inside = ray_reference(*data)
        bad = np.flatnonzero(candidate & ~exact)
        if len(bad):
            raise AssertionError(f'false cull at sample {total + bad[0]}')
        total += len(eye)
        rejected += int(candidate.sum())
        positive += int((candidate & (e[:, 2] > 0)).sum())
        negative += int((candidate & (e[:, 2] < 0)).sum())
        fully_hidden += int(exact.sum())
        partial += int((any_inside & ~exact).sum())
        center_errors += int((wall_test(e, c, np.zeros_like(h), b) & ~exact).sum())
    assert min(positive, negative, center_errors, partial) > 1000
    print(json.dumps(dict(status='pass', seed=SEED, controls=controls(), samples=total,
                          fully_hidden=fully_hidden, partially_hidden_corners=partial,
                          rejected=rejected, rejected_positive_side=positive,
                          rejected_negative_side=negative, false_rejections=0,
                          center_only_false_rejections=center_errors)))

if __name__ == '__main__':
    main()
