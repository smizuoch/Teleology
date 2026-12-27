"""Run from ZIP root using the same dependencies and CGIncludes arg as render_pair.py.
Tests real Teleology shader stages via software GL. No Unity player or GPU timing.
"""
import hashlib
import json
import numpy as np
import moderngl as gl
import render_pair
from transparent_render import Pass, Surface, SHADERS, transform

def normal(ctx,stereo,many):
    t = Surface(ctx,stereo)
    shader = SHADERS/"Cutout.shader"
    occ = Pass(t,shader,True,"",True,("SD_WALL","SD_MANY") if many else ("SD_WALL",))
    base = Pass(t,shader,True,"",True)
    m = transform(0,-4,.55)
    if many:
        occ.put("_SDCount",[2,0,0,0])
    out = {}
    def check(name,visible,matrix=m,mode=""):
        ref = base.draw([matrix])
        images = occ.draw([matrix],mode=mode)
        for i in range(t.eyes):
            assert np.any(ref[1][i]>0)
            if visible[i]:
                assert all(np.array_equal(x[i],y[i]) for x,y in zip(ref,images)),name
            else:
                assert np.all(images[1][i]==0),name
        out[name] = [int(np.count_nonzero(z)) for z in images[1]]
    def certificate(x,fraction=.35):
        occ.put("_SDOrigin",[x,0,0,-1])
        occ.put("_SDNormal",[0,0,-4,.5])
        occ.put("_SDU",[1,1,1,fraction])
        occ.put("_SDV",[0,0,0,0])
    both,none = [True,True],[False,False]
    certificate(0)
    check("certified",none)
    check("outside_bounds",both,transform(.6,-4,.55))
    check("rotated_extent",both,transform(0,-4,.55,1.3))
    for mode in ["Camera","Mirror","FaceMirror"]:
        check(mode,both,mode=mode)
    certificate(.47)
    check("eye_edge",[stereo,False])
    certificate(.6)
    check("outside_eye_cell",both)
    certificate(0,.001)
    check("near_plane",both)
    occ.put("_SDOrigin",[0,0,-2,1])
    occ.put("_SDNormal",[0,0,1,0])
    occ.put("_SDU",[1,0,0,1])
    occ.put("_SDV",[0,1,0,1])
    check("front",none)
    check("opening",both,transform(1.6,-4,.55))
    occ.put("_SDNormal",[0,0,-1,0])
    check("back",both)
    occ.put("_SDOrigin",[0,0,-2,0])
    check("legacy",none)
    occ.release()
    base.release()
    t.release()
    return out

def paired(ctx):
    ctx.enable(gl.CULL_FACE)
    ctx.disable(gl.DEPTH_TEST)
    resources = render_pair.prepare(ctx)
    original, cases = render_pair.link, render_pair.cases
    def link(*args):
        prog,buf,put = original(*args)
        replacement = {"_SDOrigin":[0,0,0,-1],"_SDNormal":[0,0,-8,.5],
                       "_SDU":[.7,.7,.2,.4],"_SDV":[0,0,0,0]}
        def wrapped(k,v,i=0):
            put(k,replacement.get(k,v),i)
        return prog,buf,wrapped
    def tests():
        m = [render_pair.model(z=-8)]
        yield "inside",m,[(),()],{}
        yield "one_eye",m,[(),(0,)],dict(eyes=(-.06,.51))
        yield "mirror",m,[(0,),(0,)],dict(mirror=True)
        yield "moved",[render_pair.model(.25,-8)],[(0,),(0,)],{}
    render_pair.link,render_pair.cases = link, tests
    try:
        return {str(local):render_pair.run(ctx,resources,local,True,True) for local in (False,True)}
    finally:
        render_pair.link,render_pair.cases = original,cases

if __name__ == "__main__":
    ctx = gl.create_standalone_context(backend="egl",require=430)
    result = dict(renderer=ctx.info["GL_RENDERER"],scope="Translated Teleology HLSL. Eye entries are visible pixel counts. No Unity or VRChat runtime.",
                  sha256={f:hashlib.sha256((SHADERS/f).read_bytes()).hexdigest() for f in ["Wall.cginc","StereoOcclusion.cginc"]},
                  cutout={str((s,m)):normal(ctx,s,m) for s in (False,True) for m in (False,True)},
                  paired=paired(ctx))
    print(json.dumps(result,indent=2))
