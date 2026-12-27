"""Check both SD_WALL shader paths on EGL. Usage as for render_shader.py."""
import json
from pathlib import Path
import sys, tempfile
import numpy as np
import moderngl as gl

from render_common import SHADERS, compile_stage, depth_atlas, glsl, shader_source

WALL = [[],["SD_WALL"],["SD_SOLID","SD_WALL","FOG_LINEAR","STEREO_INSTANCING_ON"],
            ["SD_WALL","INSTANCING_ON"],["SD_SOLID","SD_WALL","INSTANCING_ON","STEREO_INSTANCING_ON"],
            ["SD_SOLID","SD_WALL"]]
HIZ = [["SD_HIZ"],["SD_HIZ","SD_SOLID","SD_WALL","SD_MANY","FOG_LINEAR","STEREO_INSTANCING_ON"],
            ["SD_HIZ","SD_WALL","INSTANCING_ON"],["SD_HIZ","SD_SOLID","SD_WALL","SD_MANY","INSTANCING_ON","STEREO_INSTANCING_ON"],
            ["SD_HIZ","SD_SOLID"]]

def compile_shaders(ctx, path, program, combos):
    path.write_text(shader_source(SHADERS/(program+".shader")))
    stages = []
    for stage in ("vert", "frag"):
        for keywords in combos:
            spv = compile_stage(path, stage, sys.argv[1], 35, keywords)
        stages.append(glsl(spv))
    stages[1]=stages[1].replace("binding = 0, std140) uniform _Global","binding = 3, std140) uniform _Global")
    return ctx.program(vertex_shader=stages[0],fragment_shader=stages[1])

def run(ctx, fbo, name, prog, depths):
    bufs=[]
    for key in ["UnityPerCamera","UnityPerDraw","UnityPerFrame","_Global"]:
        buf=ctx.buffer(reserve=prog[key].size)
        buf.clear()
        buf.bind_to_uniform_block(prog[key].binding)
        bufs.append(buf)
    camera,draw,frame,g=bufs
    def put(buf,offset,data):
        buf.write(np.asarray(data,dtype="f4").tobytes(),offset)
    if depths:
        put(g,32,[[0,0,0,0],[.5,.5,.5,0]])
        put(g,80,[[0,0,0,.5],[-1,0,0,64],[0,1,0,6],[0,0,-1,0]])
        prog[next(k for k in prog if "_SDHDepth" in k)].value=3
    else:
        put(g,32,[[0,0,-4,0],[1,0,0,1],[0,1,0,1],[0,0,1,0],[0,0,0,0],[.5,.5,.5,0]])
    put(g,144,[[1,1,1,1]] if name=="Resident" else [[1,1,1,1],[.25,1,4,1]])
    put(frame,144,np.eye(4))
    quad=np.array([[x*.5,y*.5,0,1,0,0,0] for x,y in [(-1,-1),(1,-1),(1,1),(-1,-1),(1,1),(-1,1)]],dtype='f4')
    if name=="Resident":
        rows=ctx.texture((4,1),4,dtype="f4")
        rows.filter=(gl.NEAREST,gl.NEAREST)
        rows.use(4); prog[next(k for k in prog if "_Rows" in k)].value=4
        fields="4f 3f"
    else:
        quad=quad[:,:4].copy()
        fields="4f"
    vbo=ctx.buffer(quad.tobytes())
    vao=ctx.vertex_array(prog,[(vbo,fields,"input_vertex",*(["input_uvSlot"] if name=="Resident" else []))])
    def pixels(x,z,guard="",shift=0,scale=1,eye=0):
        if depths:
            depths.get(guard, depths["default"]).use(3)
            view=np.eye(4)
            view[0,3]=-eye
            put(frame,144,view.T)
            put(camera,64,[eye,0,0])
        proj=np.array([[1.,0,0,0],[0,1,0,0],[0,0,-1,-0.2],[0,0,-1,0]])
        if guard=="oblique": proj[2,0]=.001
        put(frame,80,proj.T)
        put(frame,272,(proj @ view).T if depths else proj.T)
        put(camera,80,[1,4.01 if guard=="near" else .1,100,0])
        put(camera,128,[0,0,0,int(guard=="ortho")])
        put(g,64 if depths else 128,[int(guard=="camera"),int(guard=="mirror"),int(guard=="face")])
        m=np.eye(4);m[0,3]=x;m[2,3]=z;m[0,0]=scale
        if name=="Resident":
            row=np.vstack((m[:3],[1,1,1,1])).astype('f4')
            rows.write(row.tobytes())
            m=np.eye(4)
        m[0,3]+=shift
        put(draw,0,m.T)
        fbo.clear(0,0,0,0); vao.render()
        v=np.frombuffer(fbo.read(components=4),dtype="u1")
        return int((v[::4]>240).sum())
    cases = dict(hidden=pixels(0,-8))
    hidden = {"hidden"}
    guards = ["mirror","camera","face","ortho","near","oblique"]
    if depths:
        cases.update(eye_inside=pixels(0,-8,eye=.38),eye_outside=pixels(0,-8,eye=.75))
        hidden.add("eye_inside")
        guards.extend(["blank","missing"])
    cases.update(front=pixels(0,-3),edge=pixels(5.9 if depths else 1.9,-8),
                 visible=pixels(7 if depths else 3,-8),moved=pixels(0,-8,shift=6.5 if depths else 3),
                 scaled=pixels(.5,-8,scale=8 if depths else 4))
    for gmode in guards:
        cases[gmode]=pixels(0,-8,gmode)
    if any(cases[k] for k in hidden) or min(v for k,v in cases.items() if k not in hidden)<16:
        raise AssertionError((name,cases))
    for r in bufs+[vao,vbo,prog]:r.release()
    if name=="Resident":rows.release()
    return cases

def main(payload=None):
    ctx=gl.create_standalone_context(backend="egl",require=430)
    fbo=ctx.simple_framebuffer((128,128),components=4)
    fbo.use()
    stats=dict(renderer=ctx.info["GL_RENDERER"],stages=0)
    depths = {}
    if payload is not None:
        depths = {"default": depth_atlas(ctx,payload), "missing": depth_atlas(ctx,payload,clear_mip=3),
                  "blank": ctx.texture((2,2),2,dtype="f4")}
    combos = HIZ if depths else WALL
    with tempfile.TemporaryDirectory(dir=".") as d:
        for name in ("Moving","Resident"):
            prog = compile_shaders(ctx,Path(d)/"vertex.hlsl",name,combos)
            stats["stages"] += 2*len(combos)
            stats[name] = run(ctx,fbo,name,prog,depths)
    for texture in depths.values():
        texture.release()
    fbo.release()
    ctx.release()
    print(json.dumps(stats))

if __name__=="__main__":
    main()
