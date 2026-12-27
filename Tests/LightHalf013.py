"""Compare shared lighting in binary16, either CPU quantization or a real GL half target."""
import json
import sys
import numpy as np
import shared_lighting as sh

class HalfReadback:
    def __init__(self, texture):
        self.texture = texture

    def __getattr__(self, name):
        return getattr(self.texture, name)

    def read(self):
        # The original test expects f4. Widening after the read preserves all f2 values.
        return np.frombuffer(self.texture.read(), dtype='f2').astype('f4').tobytes()


class HalfTarget:
    def __init__(self, context):
        self.context = context
        self.targets = 0

    def __getattr__(self, name):
        return getattr(self.context, name)

    def texture_array(self, shape, channels, *args, **kwargs):
        if shape == (sh.SIZE, sh.SIZE, 2) and channels == 4 and not args:
            assert kwargs == {'dtype':'f4'}
            self.targets += 1
            return HalfReadback(self.context.texture_array(shape, channels, dtype='f2'))
        return self.context.texture_array(shape, channels, *args, **kwargs)


def main():
    ctx = sh.gl.create_standalone_context(require=430,backend='egl')
    ctx.enable(sh.gl.CULL_FACE)
    native = '--rgba16f' in sys.argv
    if native:
        ctx = HalfTarget(ctx)
    result = {'scope': ('Software GL, RGBA16F target' if native else 'Software GL, float32 framebuffers quantized to binary16 on CPU'),
              'gamma': '--gamma' in sys.argv, 'cases': {}, 'renderer': ctx.info['GL_RENDERER']}
    try:
        for local in [False, True]:
            ref, test = [sh.compare_source(ctx, key, local) for key in sh.TAGS]
            assert ref.keys()==test.keys()
            for case, (a, _) in ref.items():
                key = ('local/' if local else 'table/') + case
                b = test[case][0]
                assert np.isfinite(a).all() and np.isfinite(b).all()
                half_a,half_b = a.astype('f2'), b.astype('f2')
                pixels = np.any(half_a != half_b,axis=-1)
                if pixels.any():
                    result['cases'][key] = {'pixels':int(pixels.sum()),
                       'max_delta':float(np.abs(half_a-half_b).max()),
                       'eye_y_x': np.argwhere(pixels)[:5].tolist()}
        if native:
            assert ctx.targets == 4
        result['conditions'] = 2*len(ref)
        assert result['conditions']==98
        result['different_pixels'] = sum(r['pixels'] for r in result['cases'].values())
        print(json.dumps(result,indent=2))
        return int(result['different_pixels']>0)
    finally:
        ctx.release()

if __name__ == '__main__':
    raise SystemExit(main())