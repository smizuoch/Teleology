"""Compare the public VRM10/MToon10 Built-in forward base pass with instancing on/off.
python Tests/mtoon_render.py /path/to/CGIncludes /path/to/UniVRM/Packages/VRM10/MToon10/Shaders
Use UniVRM 0c9d3359e661af860938ec250eec79a0ac92df46. No Unity project files are modified.
The compiler shim normalizes UTF-8 BOM, Unity include syntax, entry point names and legacy VFACE.
"""
import sys, tempfile, re, hashlib, json
from pathlib import Path
import numpy as np
import moderngl as gl
from particle_render import compile_pass
from transparent_render import Surface, QUAD, P, N, BASE, transform

def prepare(src,d):
    f=src/"vrmc_materials_mtoon.shader"
    assert hashlib.sha256(f.read_bytes()).hexdigest()==json.loads(
        Path("Tests/custom-sources-result.json").read_text())["shaders"]["VRM10/MToon10"]["sha256"]
    for h in src.glob("*.hlsl"):
        (d/h.name).write_text(re.sub(r"#include <(.*?)>",r'#include "\1"',h.read_text(encoding="utf-8-sig")))
    code=f.read_text(encoding="utf-8-sig").split("HLSLPROGRAM")[1].split("ENDHLSL")[0]
    assert "#pragma multi_compile_instancing" in code
    return code

def draw(d,code,t,inst,cut):
    shader=d/"forward.shader"
    shader.write_text("CGPROGRAM\n#define MToonVertex vert\n#define MToonFragment frag\n"+
        ("" if inst else "#undef INSTANCING_ON\n")+code+"\nENDCG")
    defs=['MTOON_FRONT_FACE_TYPE=bool','MTOON_FRONT_FACE_SEMANTIC=SV_IsFrontFace',
          'DIRECTIONAL','UNITY_PASS_FORWARDBASE','INSTANCING_ON','UNITY_PBS_USE_BRDF1']
    if cut: defs.append('_ALPHATEST_ON')
    p,b,put=compile_pass(t.ctx,shader,False,t.eyes==2,False,defs)
    for k in list(p):
        if k.startswith('SPIRV_Cross_Combined_'):
            p[k]=1
    t.texture.use(1)
    vbo=t.ctx.buffer(np.hstack([QUAD[:,:4],(QUAD[:,4:]-.5)*1.55,np.ones((6,1)),QUAD[:,4:]]).astype('f4'))
    vao=t.ctx.vertex_array(p,[(vbo,'4f 3f 2f','v_vertex','v_normalOS','v_texcoord0')])
    for i,ex in enumerate([-.05,.05] if t.eyes==2 else [0.]):
        v=np.eye(4)
        v[0,3]=-ex
        if t.eyes==2:
            put('unity_StereoMatrixVP',(P@v).T,i)
            put('unity_StereoWorldSpaceCameraPos',[ex,0,0],i)
        else:
            put('unity_MatrixVP',(P@v).T)
            put('_WorldSpaceCameraPos',[ex,0,0])
    for key,val in {'_MainTex_ST':[1.19,-1.,.14,.37],'_Color':[.91,.81,.7,1],'_ShadeColor':[.2,.31,.6,1],
                    '_LightColor0':[.93,.8,.7,1],'_WorldSpaceLightPos0':[.8,0,.6,0],
                    '_EmissionColor':[.07,.013,.027,1],'_ShadingToonyFactor':.75,'_ShadingShiftFactor':-.12,
                    '_GiEqualization':.9,'_Cutoff':.5,'_RimFresnelPower':5.,'_RimColor':[.3,.1,.05,1.]}.items():
        put(key,val)
    t.fbo.use()
    t.fbo.depth_mask=True
    t.fbo.clear(*BASE,depth=0.)
    objects=[transform(-1.5,-3,.83,.12),transform(1.1,-2.35,.67,-.15),transform(.04,-1.9,.5)]
    if inst:
        for i,m in enumerate(objects):
            put('unity_Builtins0Array',np.vstack([m.T,np.linalg.inv(m).T]),i)
        vao.render(instances=t.eyes*len(objects))
    else:
        for m in objects:
            put('unity_ObjectToWorld',m.T)
            put('unity_WorldToObject',np.linalg.inv(m).T)
            vao.render(instances=t.eyes)
    img,z=t.read()
    assert np.isfinite(img).all() and np.isfinite(z).all() and np.count_nonzero(z)>400
    assert len(np.unique(img[z>0,0]))>8
    if t.eyes==2: assert not np.array_equal(z[0],z[1])
    for obj in [vao,vbo,p,*b.values()]: obj.release()
    return img,z

def main():
    ctx=gl.create_standalone_context(backend='egl')
    results={'renderer':ctx.info['GL_RENDERER'],'size':N,'pass':'VRM10/MToon10 BiRP ForwardBase',
             'objects':3,'variants':[]}
    with tempfile.TemporaryDirectory() as tmp:
        d=Path(tmp)
        code=prepare(Path(sys.argv[2]),d)
        for stereo in [False,True]:
            t=Surface(ctx,stereo)
            for cut in [False,True]:
                a,za=draw(d,code,t,False,cut)
                b,zb=draw(d,code,t,True,cut)
                rgb=float(np.abs(a-b).max()); depth=float(np.abs(za-zb).max())
                assert rgb<2e-5 and depth<2e-6
                covered=int(np.count_nonzero(za))
                if cut: assert covered<opaque
                else: opaque=covered
                results['variants'].append(dict(spi=stereo,cutout=cut,covered=covered,max_rgba_error=rgb,max_depth_error=depth))
            t.release()
    print(json.dumps(results,indent=2))
if __name__=='__main__': main()
