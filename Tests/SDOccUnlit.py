"""Image test for automatic Unlit receiver conversion.

Same dependencies and command line as Tests/transparent_render.py. Compare
the unmodified Unity 6 sources to Moving.shader on a layered RGBA32F surface.
"""
import hashlib
import json
from pathlib import Path
import sys
import tempfile

import moderngl as gl
import numpy as np
from transparent_render import Surface, FOGS, CENTER, ST, STACK, BASE, transform, set_fog, set_view
from particle_render import compile_pass, SHADERS

def evaluate(t,shader,solid,fog,stock):
    stereo=t.eyes==2
    flags=[fog] if fog else []
    with tempfile.TemporaryDirectory() as tmp:
        if stock:
            code=shader.read_text(encoding="utf-8-sig")
            shader=Path(tmp)/shader.name
            shader.write_text(code.replace("CGPROGRAM","CGPROGRAM\n#undef INSTANCING_ON\n#undef SHADER_TARGET\n#define SHADER_TARGET 20\n"))
        else:
            flags.extend(["SD_WALL","SD_MANY"])
            if not stereo:
                flags.append("INSTANCING_ON")
            if solid:
                flags.append("SD_SOLID")
        prog,blocks,put=compile_pass(t.ctx,shader,False,stereo,False,extra=flags)
    attrs=sorted((k for k in prog if isinstance(prog[k],gl.Attribute) and not k.startswith("gl_")),key=lambda k:prog[k].location)
    vao=t.ctx.vertex_array(prog,[(t.vertex,"4f 8x" if solid else "4f 2f",*attrs)])
    if solid:
        put("_Color",[.65,.072,.381,.37])
    else:
        prog["_MainTex"]=1
        t.texture.use(1)
        put("_MainTex_ST",ST)
    set_fog(put, fog, not stock)
    set_view(put, stereo, not stock)
    if not stock:
        if fog:
            put("_SDStockFog",1)
        put("_SDCenter",[*CENTER,0])
        put("_SDHalf",[1.0005,1.0005,.0005,0])
        put("_SDCount",[2,0,0,0])
        put("_SDOrigin",[0,0,0,-1])
        put("_SDNormal",[0,0,-8,.4])
        put("_SDU",[.54,.5,.03,.4])
        put("_SDV",[0,0,0,0])
        put("_SDOrigin1",[0,0,-6,1])
        put("_SDNormal1",[0,0,1,0])
        put("_SDU1",[1,0,0,1])
        put("_SDV1",[0,1,0,1])
    def draw(matrices,mirror=False):
        t.fbo.depth_mask=True
        t.fbo.clear(*BASE,depth=0.)
        t.ctx.disable(gl.BLEND)
        if stock:
            for m in matrices:
                put("unity_ObjectToWorld",m.T)
                vao.render(instances=t.eyes)
        else:
            put("_VRChatMirrorMode",int(mirror))
            for i,m in enumerate(matrices):
                put("unity_Builtins0Array",np.vstack([m.T,np.linalg.inv(m).T]),i)
            vao.render(instances=len(matrices)*t.eyes)
        return t.read()
    hidden=[transform(0,-8,.5)]
    result=[draw(STACK),draw(hidden,True),draw([transform(2.3,-8,.5)])]
    if not stock:
        assert not draw(hidden)[1].any()
    for o in [vao,*blocks.values(),prog]:
        o.release()
    return result

def main():
    root=Path(sys.argv[1]).parent/"DefaultResourcesExtra"/"Unlit"
    target=SHADERS/"Moving.shader"
    ctx=gl.create_standalone_context(backend="egl",require=430)
    output=dict(renderer=ctx.info["GL_RENDERER"],scope="Translated HLSL in software GL. No Unity or VRChat runtime.",
                sha256={},comparisons=0,eye_images=0,hidden_checks=0,max_rgba_error=0.,max_depth_error=0.)
    for stereo in [False,True]:
        surface=Surface(ctx,stereo)
        for solid in [False,True]:
            stock=root/("Unlit-Color.shader" if solid else "Unlit-Normal.shader")
            for path in (stock,target,SHADERS/"OpaqueUnlit.cginc",SHADERS/"Wall.cginc"):
                output["sha256"][path.name]=hashlib.sha256(path.read_bytes()).hexdigest()
            for fog in FOGS:
                baseline=evaluate(surface,stock,solid,fog,True)
                changed=evaluate(surface,target,solid,fog,False)
                output["hidden_checks"]+=1
                for ref,actual in zip(baseline,changed):
                    assert all(z.any() for z in ref[1])
                    for a,b,key in zip(ref,actual,["max_rgba_error","max_depth_error"]):
                        err=float(np.max(np.abs(a-b)))
                        assert err<2e-6,(stereo,solid,fog,key,err)
                        output[key]=max(err,output[key])
                    output["comparisons"]+=1
                    output["eye_images"]+=surface.eyes
        surface.release()
    print(json.dumps(output,indent=2))

if __name__=="__main__":
    main()
