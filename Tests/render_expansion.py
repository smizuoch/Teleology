"""Run the delivered VS, GS and PS on Mesa. Pass Unity 6000.0.67f1 CGIncludes as argv[1].
Checks actual emitted primitive counts and compares pixels against a direct triangle draw.
All source geometry is synthetic. Readback is used only in this independent test."""
from pathlib import Path
import sys, json, re, tempfile
import numpy as np
import moderngl as gl

from render_common import SHADERS, STAGES, compile_stage, depth_atlas, glsl, shader_source

ctx=gl.create_standalone_context(backend="egl",require=430)
ctx.enable(gl.CULL_FACE)
size=192
fb=ctx.simple_framebuffer((size,size),components=4)
fb.use()
stats=dict(renderer=ctx.info["GL_RENDERER"],compiled_stages=0,compared_pixels=0,pixel_errors=0,cases={})
def shaders(tmp,keys,link=True):
    file=tmp/"packets.hlsl"
    file.write_text(shader_source(SHADERS/"Expansion.shader"))
    code=[]
    for stage in STAGES:
        out=compile_stage(file,stage,sys.argv[1],50,keys)
        stats["compiled_stages"]+=1
        if link:
            translated=glsl(out)
            for i,key in enumerate(["UnityPerCamera","UnityPerDraw","UnityPerFrame","_Global"]):
                translated=re.sub(r"binding = \d+, std140\) uniform "+key+r"\b",f"binding = {i}, std140) uniform "+key,translated)
            # SPIRV-Cross drops Flat on integer point inputs in GLSL 430.
            translated=translated.replace(") in uvec2 batch_range[",") flat in uvec2 batch_range[")
            code.append(translated)
    if link: return ctx.program(vertex_shader=code[0],geometry_shader=code[1],fragment_shader=code[2])

proj=np.array([[1.,0,0,0],[0,1,0,0],[0,0,-1,-.2],[0,0,-1,0]])
ref=ctx.program(vertex_shader="""#version 430
in vec3 xyz; in vec2 st; out vec2 uv; uniform mat4 vp, model;
void main(){gl_Position=vp*(model*vec4(xyz,1)); uv=st;}
""",fragment_shader="""#version 430
uniform sampler2D surface; uniform bool solid; uniform vec4 tint;
in vec2 uv; out vec4 color; void main(){color=solid?tint:texture(surface,uv);}
""")
def floats(v): return np.array(v,dtype='f4').tobytes()
ref["vp"].write(floats(proj.T))
ref["surface"].value=1
checker=ctx.texture((2,2),4,bytes([255,0,0,255,0,255,0,255,0,0,255,255,255,255,255,255]))
checker.filter=(gl.NEAREST,gl.NEAREST)
atlas=depth_atlas(ctx)

def model(x=0,z=-8,s=1,y=0):
    m=np.eye(4); m[0,3]=x; m[1,3]=y; m[2,3]=z; m[0,0]=s
    return m
def sample(prog,label,local,solid):
    buffers=[]
    for key in ["UnityPerCamera","UnityPerDraw","UnityPerFrame","_Global"]:
        buf=ctx.buffer(reserve=prog[key].size)
        buf.clear();buf.bind_to_uniform_block(prog[key].binding)
        buffers.append(buf)
    camera,draw,frame,g=buffers
    def put(buf,offset,v): buf.write(floats(v),offset)
    put(camera,80,[1,.1,100,0]); put(frame,80,proj.T); put(frame,144,np.eye(4)); put(frame,272,proj.T)
    put(g,96,[[0,0,0,0],[.5,.5,.5,0]])
    put(g,160,[[-1,0,0,64],[0,1,0,6],[0,0,-1,0]])
    put(g,208,[[1,1,1,1],[1,1,0,0]])
    def bind(field,unit,tex):
        prog[next(k for k in prog if field in k)].value=unit
        tex.use(unit)
    if not solid: bind("_MainTex",1,checker)
    bind("_SDHDepth",2,atlas)
    ref["solid"].value=solid
    def run(name,matrices,keep,count=12,wall=False,probe=False,mirror=False,outer=None):
        if outer is None: outer=np.eye(4)
        if local: assert len(matrices)==1
        put(draw,0,(outer@(matrices[0] if local else np.eye(4))).T)
        put(g,32,[[0,0,-4,0],[1,0,0,int(wall)],[0,1,0,int(wall)],[0,0,1,.05]])
        put(g,128,[0,int(mirror),0]); put(g,144,[0,0,0,.5 if probe else 0]); put(g,240,[count])
        colors=[[1,1,1,1] if local else [[1,0,0,1],[0,1,0,1],[0,0,1,1]][i%3] for i in range(len(matrices))]
        if not local:
            rows=ctx.texture((4,len(matrices)),4,floats([np.vstack((m[:3],c)) for m,c in zip(matrices,colors)]),dtype="f4")
            bind("_Rows",3,rows)
        width=int(np.ceil(np.sqrt(count)))
        tris=[]
        for f in range(count):
            x=(f%width)/width-.5; y=(f//width)/width-.5
            r=.96/width
            tris.append([[x,y,0,0,0],[x+r,y,0,1,0],[x,y+r,0,0,1]])
        source=np.array(tris,dtype='f4')
        w=min(count,64)*4; h=(count+63)//64
        pixels=np.zeros((w*h//4,4,4),dtype="f4")
        pixels[:count,:3]=source[:,:,:4];pixels[:count,3,:3]=source[:,:,4]
        faces=ctx.texture((w,h),4,pixels.tobytes(),dtype="f4")
        bind("_SDFaces",4,faces)
        inputs=np.array([[i,j%256,j//256] for i in range(len(matrices)) for j in range((count+11)//12)],dtype="f4")
        np.random.default_rng(4).shuffle(inputs)
        vbo=ctx.buffer(inputs.tobytes())
        vao=ctx.vertex_array(prog,[(vbo,"3f","input_code")])
        fb.clear()
        q=ctx.query(primitives=True)
        with q: vao.render(mode=gl.POINTS)
        generated=q.primitives
        actual=np.frombuffer(fb.read(components=4),dtype=np.uint8).reshape(-1,4)
        fb.clear()
        src=ctx.buffer(source.tobytes())
        direct=ctx.vertex_array(ref,[(src,"3f 2f","xyz","st")])
        for i in keep:
            ref["model"].write(floats((outer@matrices[i]).T)); ref["tint"].value=colors[i]
            direct.render(mode=gl.TRIANGLES)
        expected=np.frombuffer(fb.read(components=4),dtype=np.uint8).reshape(-1,4)
        errors=np.any(expected!=actual,axis=1).sum()
        stats["pixel_errors"]+=int(errors)
        stats["compared_pixels"]+=len(expected)
        tag=label+"_"+name
        stats["cases"][tag]=dict(points=len(inputs),triangles=generated,lit=int((actual[:,3]>0).sum()))
        assert generated==count*len(keep) and errors==0,(tag,generated,len(keep)*count,errors)
        if keep: assert np.any(actual[:,3]>0),tag
        for obj in [vbo,vao,src,direct,faces]: obj.release()
        if not local: rows.release()
    run("visible",[model(z=-2)],[0])
    run("wall",[model()],[],wall=True)
    run("probe",[model()],[],probe=True)
    run("mirror",[model()],[0],wall=True,probe=True,mirror=True)
    run("frustum",[model(13)],[])
    run("behind",[model(z=5)],[])
    run("edge",[model(7.9,s=1.5)],[0],count=13)
    run("moved",[model()],[0],wall=True,outer=model(3,0,.75))
    run("partial",[model(z=-1.5)],[0],count=65)
    run("high_packet",[model(z=-1)],[0],count=3073)
    if not local:
        run("mixed",[model(),model(3),model(-3),model(17)],[1,2],wall=True)
        run("many_hidden",[model()]*256,[],wall=True)
    for b in buffers:b.release()
    prog.release()
def stereo_case(prog):
    import ctypes as c
    api=c.CDLL("libGL.so.1")
    layers=ctx.texture_array((size,size,2),4)
    target=ctx.framebuffer(color_attachments=[ctx.texture((size,size),4)])
    target.use()
    api.glFramebufferTexture(0x8D40,0x8CE0,layers.glo,0)
    assert api.glCheckFramebufferStatus(0x8D40)==0x8CD5
    bufs=[]
    for key in ["UnityStereoGlobals","UnityDrawCallInfo","UnityInstancing_PerDraw0","_Global"]:
        b=ctx.buffer(reserve=prog[key].size)
        b.clear(); b.bind_to_uniform_block(prog[key].binding); bufs.append(b)
    views,info,instances,g=bufs
    matrices=[model(-.6,-2),model(.6,-2)]
    instances.write(floats([matrices[0].T,np.eye(4),matrices[1].T,np.eye(4)]))
    info.write(np.asarray([0,2],dtype='i4').tobytes())
    g.write(floats([[0,0,0,0],[.38,.33,.01,0],[1,1,1,1],[1,1,0,0],[1,0,0,0]]),32)
    source=np.array([[-.38,-.33,0,0,0],[.38,-.33,0,1,0],[0,.33,0,0,1]],dtype='f4')
    faces=ctx.texture((4,1),4,floats(np.vstack([source[:,:4],[0,0,1,0]])),dtype="f4")
    prog[next(k for k in prog if "_SDFaces" in k)].value=4
    faces.use(4)
    buf=ctx.buffer(floats([0,0,0]))
    vao=ctx.vertex_array(prog,[(buf,"3f","input_code")])
    vb=ctx.buffer(source.tobytes())
    direct=ctx.vertex_array(ref,[(vb,"3f 2f","xyz","st")])
    ref["solid"].value=True; ref["tint"].value=[1,1,1,1]
    for label,offsets,count in [("two_eyes",[.09,-.09],4),("right_eye_only",[4,-.09],2)]:
        vp=[proj@model(x,0) for x in offsets]
        views.write(floats([v.T for v in vp]),384)
        target.use();target.clear()
        q=ctx.query(primitives=True)
        with q: vao.render(mode=gl.POINTS,instances=4)
        actual=np.frombuffer(layers.read(),dtype='u1').reshape(2,-1,4)
        assert q.primitives==count,(label,q.primitives)
        fb.use()
        for eye,v in enumerate(vp):
            fb.clear()
            ref["vp"].write(floats(v.T))
            for m in matrices:
                ref["model"].write(floats(m.T))
                direct.render(mode=gl.TRIANGLES)
            expected=np.frombuffer(fb.read(components=4),dtype='u1').reshape(-1,4)
            errors=int(np.any(expected!=actual[eye],axis=1).sum())
            stats['compared_pixels']+=len(expected)
            stats['pixel_errors']+=errors
            assert not errors,(label,eye,errors)
        assert not np.array_equal(actual[0],actual[1])
        stats['cases'][label]=dict(points=4,triangles=q.primitives,lit_per_eye=[int((eye[:,3]>0).sum()) for eye in actual])
    for item in bufs+[faces,vao,buf,direct,vb,prog,target,layers]:item.release()

with tempfile.TemporaryDirectory(dir=".") as d:
    for local in (False,True):
        for solid in (False,True):
            base=(["SD_LOCAL"] if local else [])+(["SD_SOLID"] if solid else [])
            for variants in ([],["SD_WALL","SD_MANY","SD_HIZ","STEREO_INSTANCING_ON","INSTANCING_ON","FOG_LINEAR"],
                             ["STEREO_INSTANCING_ON","FOG_EXP2"],["SD_HIZ","INSTANCING_ON"],["SD_WALL","FOG_EXP"]):
                shaders(Path(d),base+variants,False)
            p=shaders(Path(d),base+["SD_WALL","SD_HIZ"])
            sample(p,("local" if local else "table")+("_solid" if solid else "_texture"),local,solid)
    stereo_case(shaders(Path(d),["SD_LOCAL","SD_SOLID","STEREO_INSTANCING_ON","INSTANCING_ON"]))
print(json.dumps(stats,indent=2))
