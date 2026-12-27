"""Run from outer archive root. Supply the Unity 6000.0.67f1 CGIncludes directory
as argv[1]. Requires glslangValidator, spirv-cross, numpy, ModernGL, EGL.
No Unity files are redistributed. This checks the real shader via SPIR-V and
GLSL, not the Unity player or Unity's own shader compiler.
"""
import json
from pathlib import Path
import sys
import tempfile
from render_common import SHADERS, compile_stage, glsl, shader_source
import numpy as np
import moderngl as gl

code = shader_source(SHADERS/"Resident.shader")
ctx = gl.create_standalone_context(backend="egl", require=430)
size = 128
fbo = ctx.simple_framebuffer((size, size), components=4)
fbo.use()
stats = dict(renderer=ctx.info["GL_RENDERER"], pixels_per_image=size*size, stages=0)
with tempfile.TemporaryDirectory(dir=".") as folder:
    hlsl = Path(folder)/"main.hlsl"
    hlsl.write_text(code)
    for name, options in [("texture", []), ("color", ["SD_SOLID"]),
                          ("stereo", ["STEREO_INSTANCING_ON", "FOG_LINEAR"]),
                          ("stereo_color", ["STEREO_INSTANCING_ON", "FOG_EXP2", "SD_SOLID", "UNITY_COLORSPACE_GAMMA"])]:
        sources = []
        for stage in ("vert","frag"):
            spv = compile_stage(hlsl,stage,sys.argv[1],35,options)
            stats["stages"] += 1
            if not name.startswith("stereo"):
                sources.append(glsl(spv))
        if not sources:
            continue
        prog = ctx.program(vertex_shader=sources[0], fragment_shader=sources[1])
        def block(key, offset, data):
            buf=ctx.buffer(reserve=prog[key].size)
            buf.clear()
            buf.write(np.asarray(data,dtype="f4").tobytes(),offset)
            buf.bind_to_uniform_block(prog[key].binding)
            return buf
        # UnityPerDraw, UnityPerFrame and Global cbuffer layout from Unity 6000.0.67f1.
        a=block("UnityPerDraw",0,np.eye(4))
        b=block("UnityPerFrame",272,np.eye(4))
        g=block("_Global",32,[1,1,0,0]) if "_Global" in prog else None
        data=np.zeros((64,4,4),dtype="f4")
        attrs=[]
        reference=np.zeros((size,size,4),dtype="u1")
        base=np.array([[[10,40,180,0],[255,60,20,0]],[[20,200,160,0],[210,220,120,0]]],dtype="u1")
        img=ctx.texture((2,2),4,base.tobytes())
        img.filter=(gl.NEAREST,gl.NEAREST)
        img.use(0)
        if name=="texture": prog["_MainTex"].value=0
        for i in range(64):
            x,y=i%8,i//8
            data[i,0]=[6/64,0,0,(x*16+8)/64-1]
            data[i,1]=[0,6/64,0,(y*16+8)/64-1]
            data[i,2]=[0,0,1,0]
            rgb=np.array([i/63,(63-i)/63,(i%7)/6])
            data[i,3]=[*rgb,1]
            for u,v in [(0,0),(1,0),(1,1),(0,0),(1,1),(0,1)]:
                attrs.append([2*u-1,2*v-1,0,1,u,v,i])
            tile=reference[y*16+2:y*16+14,x*16+2:x*16+14]
            if name=="texture": tile[:]=base.repeat(6,0).repeat(6,1)
            else:
                linear=np.where(rgb<=.04045,rgb/12.92,((rgb+.055)/1.055)**2.4)
                tile[:,:,:3]=np.round(linear*255).astype("u1")
            tile[:,:,3]=255
        rows=ctx.texture((4,64),4,data.tobytes(),dtype="f4")
        rows.filter=(gl.NEAREST,gl.NEAREST)
        rows.use(3)
        prog[next(k for k in prog if "_Rows" in k)].value=3
        vbo=ctx.buffer(np.array(attrs,dtype="f4").tobytes())
        vao=ctx.vertex_array(prog, [(vbo,"4f 3f","input_vertex","input_uvSlot")])
        fbo.clear(0,0,0,0)
        vao.render()
        rendered=np.frombuffer(fbo.read(components=4),dtype="u1").reshape(reference.shape)
        error=np.max(abs(rendered.astype(int)-reference),axis=2)
        stats[name]={"max_channel_error":int(error.max()),"pixels_over_1":int((error>1).sum())}
        if error.max()>1: raise AssertionError(stats)
        for obj in [a,b,g,img,rows,vbo,vao,prog]:
            if obj is not None: obj.release()
print(json.dumps(stats))
