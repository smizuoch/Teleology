"""Diagnostic for differences against GPV 1.1.0. Never use the auxiliary GS as the baseline.
Usage: python Tests/ParticleInterpolation013.py CGIncludes red.sim.particlevolumes
The stock draw, Teleology draw and extra stock + identity GS draw all use the same inputs.
Records exact differences after quantization, with coordinates in GL framebuffer order.
"""
from pathlib import Path
import json
import sys

import numpy as np
import particle_render as p


def passthrough(stereo, light):
    return f"""#version 430
layout(triangles) in;
layout(triangle_strip, max_vertices=3) out;
layout(location=0) in vec4 tint[];
layout(location=1) in vec2 uv[];
layout(location=0) out vec4 tint_out;
layout(location=1) out vec2 uv_out;
{"layout(location=2) in float fog[]; layout(location=2) out float fog_out;" if light else ""}
{"layout(location=3) flat in int eye[];" if stereo else ""}
void main() {{
    for(int i=0;i<3;i++) {{
        gl_Position=gl_in[i].gl_Position;
        tint_out=tint[i];
        uv_out=uv[i];
        {"fog_out=fog[i];" if light else ""}
        {"gl_Layer=eye[i];" if stereo else ""}
        EmitVertex();
    }}
    EndPrimitive();
}}
"""


def extra_draw(ctx, source, additive, stereo, light):
    link = p.link_program

    def add_stage(context, shaders, *args, **kwargs):
        shaders = dict(shaders, geometry_shader=passthrough(stereo, light))
        if stereo:
            vert = shaders['vertex_shader']
            assert vert.count('gl_Layer =') == 1
            vert = vert.replace('void main()', 'layout(location=3) flat out int eye;\nvoid main()')
            shaders['vertex_shader'] = vert.replace('gl_Layer =', 'eye =')
        return link(context, shaders, *args, **kwargs)

    try:
        p.link_program = add_stage
        return p.draw_cases(ctx, source, False, additive, stereo, light)
    finally:
        p.link_program = link


def differences(a, b):
    floating = np.abs(a - b)
    quantized = np.abs(p.quantized(a) - p.quantized(b))
    return {
        'coverage': int((p.coverage(a) != p.coverage(b)).sum()),
        'float_pixels': int(np.any(a != b, axis=-1).sum()),
        'max_float': float(floating.max()),
        'rgba8_pixels': int(np.any(quantized > 0, axis=-1).sum()),
        'max_rgba8_step': int(quantized.max()),
    }


def main():
    if not __debug__:
        raise RuntimeError("Run without -O, archived checks use assert")
    package = Path(sys.argv[2])
    if json.loads((package / "package.json").read_text(encoding="utf-8-sig"))["version"] != "1.1.0":
        raise ValueError("Expected GPV 1.1.0")
    ctx = p.gl.create_standalone_context(require=430, backend="egl")
    comparisons = []
    try:
        for additive in (False, True):
            src = package / "Shaders" / ("Simple Additive.shader" if additive else "Simple.shader")
            dst = p.SHADERS / ("ParticleAdditive.shader" if additive else "ParticleSimple.shader")
            for stereo in (False, True):
                for light in (False, True):
                    args = additive, stereo, light
                    ref = p.draw_cases(ctx, src, False, *args)
                    candidate = p.draw_cases(ctx, dst, True, *args)
                    identity = extra_draw(ctx, src, *args)
                    for collection in (ref, candidate, identity):
                        p.validate(collection, stereo, light)
                    assert ref.keys() == candidate.keys() == identity.keys()
                    for case in ref:
                        a, b, c = [record[case][0] for record in (ref, candidate, identity)]
                        if not (np.isfinite(a).all() and np.isfinite(b).all() and np.isfinite(c).all()):
                            raise ValueError("Non-finite readback")
                        comparisons.append({
                            'path': '/'.join((src.stem, 'SPI' if stereo else 'mono',
                                            'LV+fog' if light else 'unlit', case)),
                            'stock_vs_candidate': differences(a, b),
                            'stock_vs_identity': differences(a, c),
                            'identity_vs_candidate': differences(c, b),
                            'stock_vs_candidate_eye_y_x': np.argwhere(
                                np.any(p.quantized(a) != p.quantized(b), axis=-1)).tolist(),
                        })
        assert len(comparisons) == 192
        result = {'renderer': ctx.info['GL_RENDERER'], 'conditions': len(comparisons)}
        for key in ('stock_vs_candidate', 'stock_vs_identity', 'identity_vs_candidate'):
            metrics = {}
            for field in comparisons[0][key]:
                aggregate = max if field.startswith('max_') else sum
                metrics[field] = aggregate(row[key][field] for row in comparisons)
            result[key] = metrics
        result['cases_with_rgba8_difference'] = [
            row for row in comparisons if row['stock_vs_candidate']['rgba8_pixels']
            or row['identity_vs_candidate']['rgba8_pixels']]
        result['strict_rgba8_parity'] = result['stock_vs_candidate']['rgba8_pixels'] == 0
        print(json.dumps(result, indent=2))
        return 0 if result['strict_rgba8_parity'] else 1
    finally:
        ctx.release()


if __name__ == '__main__':
    raise SystemExit(main())