"""Supplementary V20 checks on synthetic light arrays. Requires shared_lighting.py dependencies."""
from pathlib import Path
import json
import sys

import numpy as np
import shared_lighting as sh


def samples(ctx, local, exact, specular):
    # Reuse the original generator, UBO access and draw routine. Extend its array inputs.
    old_scenes, old_link, old_rp_link = sh.scenes, sh.link, sh.rp.link
    keyword = 'SD_PAIR_EXACT' if exact else 'SD_PAIR'
    points = overlap = 0

    def cases():
        nonlocal points, overlap
        for points in (12,13):
            yield 'lights-'+str(points), dict(scale=.055, uniform=True, point=True, light_x=9)
        points = 0
        for volumes, overlap in ((8,2),(9,2),(3,2),(3,3)):
            yield f'adds-{volumes}-overlap-{overlap}', dict(count=volumes, adds=volumes, additive=1,
                uniform=True, scale=.055, second_scale=.055)
        if specular:
            yield 'point-active', dict(point=True, smooth=True, scale=.055, uniform=True)

    def translator(editor, local, solid, pair, lit):
        return old_rp_link(editor, local, solid, pair, 'spec' if specular else lit)

    def link(context, _, local):
        program, buffers, write = old_link(context, keyword, local)

        def put(name, value, index=0):
            if name == '_UdonLightVolumeCount' and specular:
                write('_SDMetallic',.75)
                write('_SDSmoothness',.65)
            if name == '_UdonPointLightVolumeCount' and points:
                value = points
            if name.startswith('_UdonPointLightVolume') and name.endswith(('Position','Color','Direction','CustomID')):
                for i in range(max(1,points)):
                    write(name, value, i)
                return
            if name == '_UdonLightVolumeInvWorldMatrix' and index >= overlap and index >= 2:
                value = value.copy()
                value[3,0] = 8
            if name == '_UdonLightVolumeUvwScale' and index >= 6:
                # The existing two atlas islands are shared by the extra synthetic volumes.
                value = list(value)
                value[0] = ((index%6)*sh.N+.5)/(6*sh.N)
            write(name, value, index)
        return program, buffers, put

    try:
        sh.scenes, sh.link, sh.rp.link = cases, link, translator
        # The shared path is compiled out with SD_LV_SPECULAR, so no extra sampler binding.
        return sh.compare_source(ctx, 'SD_PAIR' if specular else keyword, local)
    finally:
        sh.scenes, sh.link, sh.rp.link = old_scenes, old_link, old_rp_link


def main():
    if not __debug__:
        raise RuntimeError('Enable assertions')
    ctx = sh.gl.create_standalone_context(require=430, backend='egl')
    ctx.enable(sh.gl.CULL_FACE)
    results = {}
    for specular in (False, True):
        for local in (False, True):
            source = samples(ctx, local, False, specular)
            candidate = samples(ctx, local, True, specular)
            assert source.keys() == candidate.keys()
            for name, (a, _) in source.items():
                b, counts = candidate[name]
                key = '/'.join(('specular' if specular else 'diffuse','local' if local else 'table', name))
                foreground = np.count_nonzero(a[...,3], axis=(1,2))
                assert np.all(foreground > 0) and np.array_equal(a[...,3],b[...,3])
                assert np.isfinite(a).all() and np.isfinite(b).all()
                rgba8 = int(np.any(np.rint(a.clip(0,1)*255) != np.rint(b.clip(0,1)*255), axis=-1).sum())
                half = int(np.any(a.astype('f2') != b.astype('f2'), axis=-1).sum())
                if not specular:
                    shared = name in ('lights-12','adds-8-overlap-2','adds-3-overlap-2')
                    assert counts[4] == (int(foreground.sum()) if shared else 0), (key, counts)
                    assert sum(counts[3:]) == int(foreground.sum())
                else:
                    assert counts[4] == 0
                results[key] = dict(foreground=foreground.tolist(), route_counts=counts[3:], rgba8_diff=rgba8,
                                    half_diff=half, float_diff=int(np.any(a!=b,axis=-1).sum()),
                                    max_error=float(np.abs(a-b).max()))
    print(json.dumps(dict(renderer=ctx.info['GL_RENDERER'], conditions=len(results),
                          scope='Software GL. Synthetic arrays. Half computed by CPU cast from float32.',
                          cases=results),indent=2))
    ctx.release()
    return 1 if any(r['rgba8_diff'] or r['half_diff'] or r['max_error'] >= 3e-6 for r in results.values()) else 0


if __name__ == '__main__':
    raise SystemExit(main())