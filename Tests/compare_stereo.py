"""Re-render a compact, offline visual comparison from the actual shaders.
Run from the archive root with the same arguments as shared_lighting.py.
The canvas uses the same RGBA8 quantization as the regression test.
"""
import base64, json, zlib
from pathlib import Path
import numpy as np
import shared_lighting as s

samples=[
    ("shadow_at_volume","点光源と影"),
    ("interior","明暗のある面"),
    ("single_cell_flat_uniform","均一な拡散光"),
    ("one_texel_differs","1 か所だけ明るさを変更"),
    ("constant_l0_varying_l1","光の方向だけを変更"),
    ("uniform_additive_and_regular","均一な通常光と加算光"),
    ("transition_smoothed","滑らかな面と境界"),
    ("mixed","移動光源と加算光"),
    ("visible_right_only","右目だけに見える面"),
]
ctx=s.gl.create_standalone_context(require=430,backend="egl")
ctx.enable(s.gl.CULL_FACE)
original=s.scenes
s.scenes=lambda:((k,x) for k,x in original() if k in dict(samples))
ref,approx,new=[s.compare_source(ctx,k,True) for k in ['SD_PAIR','SD_PAIR_DIFFUSE','SD_PAIR_EXACT']]
ctx.release()
data=[]
for key,label in samples:
    pixels=[np.rint(source[key][0].clip(0,1)*255).astype('u1') for source in [ref,approx,new]]
    assert np.array_equal(pixels[0],pixels[2]),key
    b=base64.b64encode(zlib.compress(np.array(pixels).tobytes(),9)).decode()
    data.append([label,b,ref[key][1][:3],new[key][1][:3],new[key][1][3:]])
p=Path(__file__).with_name("compare-template.html")
out=Path("Teleology-0.7.0-compare.html")
out.write_text(p.read_text(encoding="utf-8").replace("/*FRAMEBUFFERS*/[]",json.dumps(data,ensure_ascii=False)),encoding="utf-8")
print(out,out.stat().st_size)
