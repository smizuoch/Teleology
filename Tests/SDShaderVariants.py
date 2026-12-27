"""Render a new, uncatalogued test shader and prepare translated stage fixtures.

python Tests/SDShaderVariants.py /path/to/CGIncludes /scratch/variants
Needs the same GL and translation tools as transparent_render.py. The generated
HLSL and SPIR-V fixtures stay in the scratch directory, not the source package.
"""
import sys, json, subprocess, tempfile, hashlib
from pathlib import Path
import moderngl as gl
import numpy as np
from transparent_render import Pass, Surface, transform

def fixtures(source,out):
    out.mkdir(parents=True,exist_ok=True)
    raw=source.read_text().split("CGPROGRAM")[1].split("ENDCG")[0]
    with tempfile.TemporaryDirectory() as tmp:
        src=Path(tmp)/"shader.hlsl"
        src.write_text(raw)
        stages=0
        for stereo in (0,1):
            for batch in (0,1):
                for name,stage in [('Vertex','vert'),('Fragment','frag')]:
                    dest=out/(name+str(stereo)+str(batch))
                    args=['glslangValidator','-D','--hlsl-dx9-compatible','--auto-map-bindings',
                          '--auto-map-locations','-e',stage,'-S',stage,'-I'+sys.argv[1],
                          '-DUNITY_VERSION=600000','-DSHADER_API_D3D11','-DUNITY_COMPILER_HLSL',
                          '-DSHADER_TARGET=35','-DUNITY_FORCE_MAX_INSTANCE_COUNT=8',
                          '-DSHADER_STAGE_'+name.upper()]
                    if stereo: args.append('-DSTEREO_INSTANCING_ON')
                    if batch: args.append('-DINSTANCING_ON')
                    text=subprocess.check_output([*args,'-E',str(src)],text=True)
                    dest.with_suffix('.txt').write_text(text)
                    spv=dest.with_suffix('.spv')
                    subprocess.check_output([*args,'-V',str(src),'-o',str(spv)])
                    desc=json.loads(subprocess.check_output(['spirv-cross',str(spv),'--reflect']))
                    blocks=[b['name'] for b in desc.get('ubos',[])]
                    assert ('UnityInstancing_PerDraw0' in blocks)==(batch==1 and stage=='vert')
                    dest.with_suffix('.buffers').write_text('\n'.join(blocks))
                    stages+=1
    return stages

def run():
    source=Path("Assets/Teleology/Editor/SDShaderExample.shader.txt")
    n=fixtures(source,Path(sys.argv[2]))
    ctx=gl.create_standalone_context(backend='egl')
    rows=[]
    for stereo in [False,True]:
        t=Surface(ctx,stereo)
        passes=[Pass(t,source,True,'',b) for b in (False,True)]
        for p in passes:
            put=p.put
            p.put=lambda k,*args,put=put: None if k=='_Cutoff' else put(k,*args)
        for dx in [-.2,0.,.1]:
            objects=[transform(-1.3+dx,-3,.75,.08),transform(1.15-dx,-2.35,.7,-.15),transform(dx,-1.9,.46)]
            a,z=passes[0].draw(objects)
            b,w=passes[1].draw(objects)
            delta=float(np.max(np.abs(a-b))); depth=float(np.max(np.abs(z-w)))
            assert np.isfinite(a).all() and np.count_nonzero(z)>400
            assert delta<2e-6 and depth<2e-6
            if stereo: assert not np.array_equal(z[0],z[1])
            rows.append(dict(spi=stereo,dx=dx,rgba_error=delta,depth_error=depth))
        for p in passes: p.release()
        t.release()
    print(json.dumps(dict(reflected_stages=n,shader_sha256=hashlib.sha256(source.read_bytes()).hexdigest(),
        comparisons=rows,renderer=ctx.info['GL_RENDERER'],
        scope='Manual GL submission, no Unity runtime, DX11 compiler, VRChat or frame timing.'),indent=2))
if __name__=='__main__':run()
