"""Coverage regression for optional GPU Particle Volumes occlusion.
From ZIP root: python Tests/particle_occlusion.py /path/to/CGIncludes
Dependencies as in particle_render.py. Uses the shipped Hi-Z atlas and the
actual Teleology HLSL on software GL. The test evaluates billboard submission,
not live depth, camera scheduling, or a physical display.
"""
import ctypes
import hashlib
import json
from render_common import ATLAS, depth_atlas

import moderngl as gl
import numpy as np
from particle_render import compile_pass, box, PROJ, SHADERS, TALLY, hashes

SIZE=192

def cases(stereo,wall,probe,multi):
    both=(True,True) if stereo else (True,)
    none=(False,)*len(both)
    if wall:
        yield "wall_occluded",none,dict(panel=1)
        yield "wall_in_front",both,dict(panel=1,z=-3)
        yield "wall_crossing",both,dict(panel=1,z=-4.06)
        yield "wall_outside",both,dict(panel=1,x=3)
        yield "wall_billboard_edge",both,dict(panel=1,x=1.88,half=.4)
        if stereo:
            yield "wall_right_eye_only",(False,True),dict(panel=1,x=1.72)
            yield "wall_left_eye_only",(True,False),dict(panel=1,x=-1.72)
            # The left eye wraps the center to -8.06 and the right keeps
            # +7.94, so only the right image is blocked at the z=-4 wall.
            yield "different_tiles",(True,False),dict(panel=1,x=7.94,z=-12,wall_x=2.72)
    if multi:
        for i in [2,3,4]:
            yield "wall_slot_"+str(i),none,dict(panel=i)
    if probe:
        yield "probe_occluded",none,dict(radius=.5)
        yield "probe_in_front",both,dict(radius=.5,z=-3)
        yield "probe_outside",both,dict(radius=.5,x=6.75)
        yield "probe_billboard_edge",both,dict(radius=.5,x=5.85,half=.45)
        yield "outside_probe_radius",both,dict(radius=.5,eyes=(.52,.68) if stereo else (.52,))
        if stereo:
            yield "probe_right_eye_only",(False,True),dict(radius=.5,eyes=(.39,.53))
            yield "probe_left_eye_only",(True,False),dict(radius=.5,eyes=(-.53,-.39))
    hidden=dict(panel=int(wall),radius=.5 if probe else 0)
    if wall and probe:
        yield "both_occlusion_tests",none,hidden
    for kind in ["Mirror","FaceMirror","Camera"]:
        yield kind.lower()+"_bypass",both,dict(hidden,mode=kind)
    yield "orthographic_flag",both,dict(hidden,ortho=1)

def check(ctx,shader,stereo,light,features):
    prog,ubos,put=compile_pass(ctx,SHADERS/shader,True,stereo,light,extra=features)
    many="SD_MANY" in features
    wall="SD_WALL" in features
    hiz="SD_HIZ" in features
    views=2 if stereo else 1
    tex=ctx.texture((SIZE,SIZE),4,dtype="f4")
    target=ctx.framebuffer([tex])
    target.use()
    output=tex
    dispose=[prog,*ubos.values(),target,tex]
    if stereo:
        output=ctx.texture_array((SIZE,SIZE,2),4,dtype="f4")
        dispose.append(output)
        lib=ctypes.CDLL("libGL.so.1")
        lib.glFramebufferTexture(0x8D40,0x8CE0,output.glo,0)
        assert lib.glCheckFramebufferStatus(0x8D40)==0x8CD5
    stats=ctx.buffer(reserve=4*len(TALLY))
    stats.bind_to_storage_buffer(0)
    vertex=ctx.buffer(reserve=12)
    attrib,=[k for k in prog if isinstance(prog[k],gl.Attribute) and not k.startswith("gl_")]
    vao=ctx.vertex_array(prog,[(vertex,"3f",attrib)])
    dispose.extend([vao,vertex,stats])

    def use(s,index,t):
        k,=[key for key in prog if s in key]
        prog[k]=index
        t.use(index)
        dispose.append(t)
    use("_MainTex",1,ctx.texture((1,1),4,bytes([230,145,255,245])))
    if hiz:
        use("_SDHDepth",2,depth_atlas(ctx))
        put("_SDHU",[-1,0,0,64])
        put("_SDHV",[0,1,0,6])
        put("_SDHN",[0,0,-1,0])
    if light:
        use("Combined_UdonLightVolumesampler",3,ctx.texture3d((2,2,2),4,bytes([106,151,181,0]*8)))
        use("Combined_UdonClusterMask",4,ctx.texture((1,1),4,dtype="i4"))
        use("Combined_UdonPointLightVolumeTexturesampler",5,ctx.texture_array((1,1,6),4))
        use("Combined_UdonPointLightVolumeShadowTexturesampler",6,ctx.texture_array((1,1,6),4))
        put("_UdonLightVolumeEnabled",1)
        put("_UdonLightVolumeVersion",3)
        put("_UdonLightVolumeCount",1)
        put("_UdonLightVolumeInvWorldMatrix",box([0,0,-8],[100]*3).T)
        put("_UdonLightVolumeInvLocalEdgeSmooth",[32]*3)
        put("_UdonLightVolumeColor",[1,1,1,0])
        for j in range(3):
            put("_UdonLightVolumeUvwScale",[.25,.25,.25,.5],j)
        put("unity_FogParams",[0,0,0,.9])
    put("_SDHalf",[1,1,1,0])
    put("_ProjectionParams",[1,.1,100,0])
    put("_MainTex_ST",[1,1,0,0])
    put("_Color",[.8,.7,.6,1])
    put("_VisibleAmount",1)
    put("_ClipBrightness",3)
    put("_DrawDistance",16)
    ctx.enable(gl.BLEND)
    ctx.blend_func=(gl.ONE,gl.ONE) if "Additive" in shader else (gl.SRC_ALPHA,gl.ONE_MINUS_SRC_ALPHA)

    def draw(x=0,z=-8,half=.2,panel=0,wall_x=0,radius=0,mode="",eyes=None,ortho=0):
        put("_Size",half)
        vertex.write(np.array([x/16%1,0,z/16%1],"f4"))
        put("unity_OrthoParams",[0,0,0,ortho])
        for name in ["Mirror","FaceMirror","Camera"]:
            put("_VRChat"+name+"Mode",int(name==mode))
        if wall:
            for i in range(4 if many else 1):
                s="" if not i else str(i)
                put("_SDOrigin"+s,[wall_x if panel==i+1 else 40,0,-4,0])
                put("_SDU"+s,[1,0,0,1])
                put("_SDV"+s,[0,1,0,1])
                put("_SDNormal"+s,[0,0,1,.05])
            if many:
                put("_SDCount",[max(1,panel),0,0,0])
        if hiz:
            put("_SDHEye",[0,0,0,radius])
        for i,eye in enumerate(eyes or ((-.14,.14) if stereo else (0,))):
            v=box([eye,0,0])
            if stereo:
                put("unity_StereoMatrixP",PROJ.T,i)
                put("unity_StereoMatrixV",v.T,i)
                put("unity_StereoMatrixVP",(PROJ@v).T,i)
                put("unity_StereoWorldSpaceCameraPos",[eye,0,0],i)
            else:
                put("glstate_matrix_projection",PROJ.T)
                put("unity_MatrixV",v.T)
                put("unity_MatrixVP",(PROJ@v).T)
                put("_WorldSpaceCameraPos",[eye,0,0])
        target.clear()
        stats.clear()
        vao.render(mode=gl.POINTS,instances=views)
        ctx.memory_barrier(gl.BUFFER_UPDATE_BARRIER_BIT)
        img=np.frombuffer(output.read(),"f4").reshape(views,SIZE,SIZE,4)
        count=dict(zip(TALLY,np.frombuffer(stats.read(),"u4").tolist()))
        assert np.isfinite(img).all() and ctx.error=="GL_NO_ERROR"
        return img,count

    rows={}
    for name,expected,args in cases(stereo,wall,hiz,many):
        baseline,_=draw(**dict(args,panel=0,radius=0))
        out,stat=draw(**args)
        assert np.all(np.any(baseline!=0,axis=(1,2,3))),name
        pixels=np.any(out!=0,axis=3).sum(axis=(1,2)).tolist()
        assert [bool(k) for k in pixels]==list(expected),(shader,features,name,expected,pixels)
        for i,visible in enumerate(expected):
            if visible:
                assert np.array_equal(out[i],baseline[i]),(name,"changed billboard")
        assert stat["generated_vertices"]==4*sum(expected),(name,stat)
        if light:
            assert stat["atlas_samples"]==int(any(expected)),(name,stat)
        rows[name]=dict(foreground=pixels,vertices=stat["generated_vertices"],atlas=stat["atlas_samples"])
    for obj in dispose:
        obj.release()
    return rows

def main():
    ctx=gl.create_standalone_context(require=430,backend="egl")
    variants={}
    paths={"wall":["SD_WALL"],"probe":["SD_HIZ"],"multi":["SD_WALL","SD_MANY","SD_HIZ"]}
    names=["ParticleSimple.shader","ParticleAdditive.shader"]
    for shader in names:
        for stereo in [False,True]:
            for light in [False,True]:
                for key,features in paths.items():
                    tag=shader[:-7]+("_spi" if stereo else "_mono")+("_lit_" if light else "_unlit_")+key
                    variants[tag]=check(ctx,shader,stereo,light,features)
    count=sum(len(r) for r in variants.values())
    eyes=sum(len(v["foreground"]) for r in variants.values() for v in r.values())
    print(json.dumps(dict(status="pass",renderer=ctx.info["GL_RENDERER"],
        scope="Translated particle HLSL. Synthetic occluders plus HiZTests.cs atlas. No Unity, VRChat or live depth.",
        sources=hashes(SHADERS,names+["Particle.cginc","HiZ.cginc","Wall.cginc","StereoOcclusion.cginc",
                                     "VRCLV/LightVolumes.cginc","VRCLV/LightVolumesBuildConfig.cginc"]),
        atlas_sha256=hashlib.sha256(ATLAS.read_bytes()).hexdigest(),size_per_eye=[SIZE,SIZE],
        linked_programs=len(variants),compiled_stages=3*len(variants),draws=2*count,
        comparisons=count,eye_images=eyes,compared_pixels=SIZE*SIZE*eyes,unexpected_pixels=0,
        variants=variants),indent=2))
    ctx.release()

if __name__=="__main__":
    main()
