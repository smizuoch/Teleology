"""Compare indexed GPU Particle Volumes 1.1.0 Simple and Simple Additive with Teleology.

Run in the extracted ZIP directory:
    python Tests/particle_render.py /path/to/CGIncludes /path/to/red.sim.particlevolumes

Needs glslangValidator, spirv-cross, numpy, moderngl and EGL/OpenGL 4.3 with
GL_ARB_shader_viewport_layer_array. Original shader sources are read as-is.
Logical shader counters are inserted into the translated GLSL. This does not
measure memory traffic, GPU time, Unity batch submission or VRChat execution.
"""
from render_common import SHADERS, STAGES, bind_fields, compile_stage, glsl, link_program, reflection, shader_source
import ctypes
import hashlib
import json
from pathlib import Path
import re
import sys
import tempfile

import moderngl as gl
import numpy as np

N = 144
PROJ = np.array([[1.,0,0,0], [0,1.,0,0], [0,0,-1.,-.2], [0,0,-1.,0]])
TALLY = ["vs", "gs", "matrix_tests", "atlas_samples", "generated_vertices"]

def counters(code, stage):
    header = "layout(std430,binding=0) buffer Stats {uint stat[5];};\n"
    probe = "atomicAdd(stat[%d],1u);" % (0 if stage=="vert" else 1)
    matrix = r"spvWorkaroundRowMajor\((\w+\._invWorldMatrix\[[^\]]+\])\)"
    code, hits = re.subn(matrix, r"countMatrix(spvWorkaroundRowMajor(\1))", code)
    if hits:
        header += "mat4 countMatrix(mat4 m){ atomicAdd(stat[2],1u); return m; }\n"
    match = re.search(r"textureLod\((\w*Combined_UdonLightVolumesampler\w*), ",code)
    if match:
        code = code.replace(match[0], "countSample(")
        header += "vec4 countSample(vec3 uv,float l){ atomicAdd(stat[3],1u); return textureLod("+match[1]+",uv,l); }\n"
    if stage=="geom":
        code = code.replace("EmitVertex();","atomicAdd(stat[4],1u); EmitVertex();")
    code, count = re.subn(r"void main\(\)\s*\{",header+"void main(){\n"+probe,code)
    assert count==1
    return code

def compile_pass(ctx, source, point, stereo, light, extra=()):
    keywords = ["UNITY_FORCE_MAX_INSTANCE_COUNT=8", *extra]
    if light:
        keywords.extend(["SNOW_USE_LIGHTVOLUMES", "FOG_LINEAR"])
    if stereo:
        keywords.extend(["STEREO_INSTANCING_ON", "INSTANCING_ON"])
    shaders, bindings, fields = {}, {}, {}
    with tempfile.TemporaryDirectory() as temp:
        path = Path(temp)/"pass.hlsl"
        path.write_text(shader_source(source))
        for stage, name in STAGES.items():
            if stage=="geom" and not point:
                continue
            spv = compile_stage(path, stage, sys.argv[1], 50 if point else 35, keywords, folder=source.parent)
            code = glsl(spv)
            if stereo and stage=="vert" and not point:
                code = code.replace("#version 430","#version 430\n#extension GL_ARB_shader_viewport_layer_array : require")
            code = bind_fields(code, reflection(spv), name+"Globals", bindings, fields)
            if stage=="geom":
                code = re.sub(r"\) in (u?int|[ui]vec\d) ",r") flat in \1 ",code)
            if stage!="frag":
                code = counters(code,stage)
            shaders[name+"_shader"]=code
    return link_program(ctx, shaders, bindings, fields, uints=("_volumesCount","_volumesIncludersCount"))

def box(center, extent=(1.,1.,1.), angle=0.):
    c,s=np.cos(angle),np.sin(angle)
    m=np.eye(4)
    m[:3,:3] = np.array([[c,0,s],[0,1,0],[-s,0,c]])*extent
    m[:3,3]=center
    return np.linalg.inv(m)

def cases(stereo,light):
    middle = [.02,.01,.6]
    extra = [.8,.2,.42]
    good = box([0,0,-3.2],[1.2,1.1,1.8],.57)
    far = box([100,100,100])
    field = np.random.default_rng(991).uniform(.01,.99,(223,3)).astype("f4")
    yield "id_zero",[middle],dict(zero=True)
    yield "single",[middle],dict(incl=[good],excl=[far])
    yield "overlap",[middle,[.024,.014,.603],middle,extra],{}
    yield "outside_include",[middle],dict(incl=[far])
    yield "excluded",[middle],dict(incl=[good],excl=[far,good])
    yield "exclude_only",[middle],dict(excl=[good])
    yield "include_union",[middle,extra],dict(incl=[far,good])
    yield "include_last_128",[middle],dict(incl=[far]*127+[good])
    yield "exclude_last_128",[middle],dict(incl=[good],excl=[far]*126+[good])
    yield "off_axis",[extra],dict(angle=.28)
    yield "edge_fade",[[.45,0,.22]],dict(fade=.26,size=.32)
    yield "edge_unfaded",[[.45,0,.22]],dict(size=.32)
    yield "density_zero",[middle],dict(density=0)
    yield "time_a",field,dict(amp=.53,clock=3.4,random_size=.7,size=.08)
    yield "time_b",field,dict(amp=.53,clock=4.7,random_size=.7,size=.08)
    yield "density",field,dict(amp=.53,clock=4.7,density=.5,random_size=.7,size=.08)
    yield "moved_volumes",field,dict(amp=.53,clock=4.7,incl=[box([0,0,-4],[5,5,5],.5)],
            excl=[box([0,0,-5],[2,4,4],-.65)],random_size=.7,size=.08)
    yield "brightness_cap",[middle,extra],dict(clip=.23)
    yield "texture_st",[middle,extra],dict(st=[1.3,.67,.21,-.03])
    if light:
        yield "manager_off",[middle],dict(enabled=0)
        yield "manager_v2",[middle],dict(version=2)
        yield "light_probe",[middle],dict(volumes=0)
        yield "point_light",[middle],dict(point_light=True)
        yield "fog",[middle,extra],dict(fog=.39)
    if stereo:
        yield "right_only",[[.255,.01,.75]],dict(size=.048)
        yield "left_only",[[.745,.01,.75]],dict(size=.048)
        yield "wrap_seam",[[.499,.02,.25]],dict(size=.15)
        yield "wrap_one_excluded",[[.499,.02,.25]],dict(size=.15,excl=[box([4,0,-6])])
        yield "asymmetric_eyes",field,dict(angle=.13,skew=.085,size=.062,amp=.25,clock=7.)

def draw_cases(ctx, source, point, additive, stereo, light, fixture=None,stable=False,shuffle=False):
    prog,bufs,put = compile_pass(ctx,source,point,stereo,light,("SD_PARTICLE_IDS",) if stable else ())
    eyes = 2 if stereo else 1
    surface=ctx.texture((N,N),4,dtype="f4")
    target=ctx.framebuffer([surface])
    target.use()
    buffers=[prog,*bufs.values(),target,surface]
    if stereo:
        output=ctx.texture_array((N,N,2),4,dtype="f4")
        buffers.append(output)
        api=ctypes.CDLL("libGL.so.1")
        api.glFramebufferTexture(0x8D40,0x8CE0,output.glo,0)
        assert api.glCheckFramebufferStatus(0x8D40)==0x8CD5
    else:
        output=surface
    counter=ctx.buffer(reserve=len(TALLY)*4)
    counter.bind_to_storage_buffer(0)
    buffers.append(counter)

    def bind(key, slot, tex):
        name,=[k for k in prog if key in k]
        prog[name]=slot
        tex.use(slot)
        buffers.append(tex)

    if fixture is not None:
        pixels=fixture["pixels"]
        tex=ctx.texture((pixels.shape[1],pixels.shape[0]),pixels.shape[2],pixels,dtype="f4")
    else:
        tex = ctx.texture((3,3),4,np.random.default_rng(892).uniform(.1,.88,(3,3,4)).astype("f4"),dtype="f4")
    tex.filter=(gl.LINEAR,gl.LINEAR)
    bind("_MainTex",1,tex)
    put("_ProjectionParams",[1,.1,100,0])
    put("_Color",[.37,.56,.81,.69])
    put("_DrawDistance",8)
    put("_Frequency",.92)
    if fixture is not None:
        for name,value in fixture["fixed"].items(): put(name,value)
    if not point: put("_UseLightVolumes",float(light))
    if light:
        atlas=ctx.texture3d((8,8,8),4,np.random.default_rng(989).uniform(.1,1,(8,8,8,4)).astype("f4"),dtype="f4")
        atlas.filter=(gl.LINEAR,gl.LINEAR)
        bind("Combined_UdonLightVolumesampler",3,atlas)
        bind("Combined_UdonClusterMask",4,ctx.texture((1,1),4,dtype="i4"))
        bind("Combined_UdonPointLightVolumeTexturesampler",5,ctx.texture_array((1,1,6),4))
        bind("Combined_UdonPointLightVolumeShadowTexturesampler",6,ctx.texture_array((1,1,6),4))
        put("unity_FogColor",[.12,.31,.22,1])
        for c,v in zip("rgb",[.4,.5,.7]):
            put("unity_SHA"+c,[0,0,0,v])
        put("_UdonLightVolumeAdditiveMaxOverdraw",8)
        put("_UdonLightVolumeInvWorldMatrix",box([0,0,-4],[10,10,10]).T)
        put("_UdonLightVolumeInvLocalEdgeSmooth",[32]*3)
        put("_UdonLightVolumeColor",[.9,.73,1.,0])
        for j in range(3):
            put("_UdonLightVolumeUvwScale",[.0625,.0625,.0625,.875],j)
        put("_UdonPointLightVolumePosition",[.15,.03,-3.5,.2])
        put("_UdonPointLightVolumeColor",[.42,.66,.3,.5])
        put("_UdonPointLightVolumeDirection",[0,0,0,1])
        put("_UdonPointLightVolumeCustomID",[0,0,9,0])
    ctx.enable(gl.BLEND)
    ctx.blend_func=(gl.ONE,gl.ONE) if additive else (gl.SRC_ALPHA,gl.ONE_MINUS_SRC_ALPHA)
    attributes=sorted((k for k in prog if isinstance(prog[k],gl.Attribute) and not k.startswith("gl_")),key=lambda k:prog[k].location)

    def draw(seeds, incl=(),excl=(),size=.2,density=1.,amp=0.,clock=0.,random_size=0.,
             angle=0.,skew=0.,fade=0.,st=(1,1,0,0),clip=2.3,enabled=1.,version=3.,
             volumes=1.,point_light=False,fog=1.,zero=False):
        put("_MainTex_ST",st)
        put("_Size",size)
        put("_Amplitude",amp)
        put("_EdgeFade",fade)
        put("_SizeRandomize",random_size)
        put("_VisibleAmount",density)
        put("_ClipBrightness",clip)
        put("_Time",[clock/20,clock,clock*2,clock*3])
        put("_volumesCount",len(incl)+len(excl))
        put("_volumesIncludersCount",len(incl))
        for j,m in enumerate([*incl,*excl]):
            put("_invWorldMatrix",m.T,j)
        if light:
            put("unity_FogParams",[0,0,0,fog])
            put("_UdonLightVolumeEnabled",enabled)
            put("_UdonLightVolumeVersion",version)
            put("_UdonLightVolumeCount",volumes)
            put("_UdonPointLightVolumeCount",float(point_light))
        spacing=.032 if fixture is not None else .1
        for i,x in enumerate([-spacing,spacing] if stereo else [0.]):
            view=box([x,0.,0.],angle=angle)
            proj=PROJ.copy()
            proj[0,2]=skew*(1-2*i)
            if stereo:
                put("unity_StereoMatrixP",proj.T,i)
                put("unity_StereoMatrixV",view.T,i)
                put("unity_StereoMatrixVP",(proj@view).T,i)
                put("unity_StereoWorldSpaceCameraPos",[x,0,0],i)
            else:
                put("glstate_matrix_projection",proj.T)
                put("unity_MatrixV",view.T)
                put("unity_MatrixVP",(proj@view).T)
                put("_WorldSpaceCameraPos",[x,0,0])
        # Preserve every particle ID. Index zero of the original shader has
        # undefined 175993 / 0. Do not submit its two triangles as a reference.
        # Compare the new deterministic first particle to original ID 4
        # using its identical UV flip, with motion and random size disabled.
        first=(0 if point else 4) if zero else 1
        data=np.vstack([np.zeros((first,3)),seeds]).astype("f4")
        idx=np.arange(first,len(data),dtype="u4")
        if not point:
            idx=4*idx[:,None]+np.array([0,1,2,2,1,3],"u4")
            data=np.repeat(data,4,axis=0)
        if stable:
            keys=np.arange(len(data),dtype="<u4").view("u1").reshape(-1,4)
            data=np.hstack((data.view("u1"),keys))
        if shuffle:
            assert point
            data=data[::-1].copy()
            idx=len(data)-1-idx
        ib=ctx.buffer(idx)
        vb=ctx.buffer(data)
        vao=ctx.vertex_array(prog,[(vb,"3f 4f1" if stable else "3f",*attributes)],index_buffer=ib)
        target.clear()
        counter.clear()
        vao.render(mode=gl.POINTS if point else gl.TRIANGLES,instances=eyes)
        ctx.memory_barrier(gl.BUFFER_UPDATE_BARRIER_BIT)
        color=np.frombuffer(output.read(),"f4").reshape(eyes,N,N,4)
        stats=dict(zip(TALLY,np.frombuffer(counter.read(),"u4").tolist()))
        assert ctx.error=="GL_NO_ERROR" and np.isfinite(color).all()
        for obj in [vao,vb,ib]:
            obj.release()
        return color,stats

    inputs=fixture["cases"] if fixture is not None else cases(stereo,light)
    results={key:draw(seeds,**kwargs) for key,seeds,kwargs in inputs}
    for obj in buffers:
        obj.release()
    return results

def coverage(img):
    return np.any(img[...,:3]!=0,axis=-1)

def quantized(img):
    return np.rint(np.clip(img,0,1)*255)

def validate(records,stereo,light):
    fg={k:np.count_nonzero(coverage(r[0]),axis=(1,2)) for k,r in records.items()}
    blank={"outside_include","excluded","exclude_only","exclude_last_128","density_zero"}
    for key,active in fg.items():
        if key in blank:
            assert not active.any(), (key,active)
        elif key=="right_only":
            assert active[0]==0 and active[1]>0
        elif key in ("left_only","wrap_one_excluded"):
            assert active[0]>0 and active[1]==0
        else:
            assert active.all(), (key,active)
    assert (fg["edge_fade"] < fg["edge_unfaded"]).all()
    assert (fg["density"] < fg["time_b"]).all()
    comparisons=[("time_a","time_b"),("texture_st","overlap"),("brightness_cap","texture_st")]
    if light:
        comparisons += [("single",key) for key in ("manager_off","point_light","light_probe")]
    for a,b in comparisons:
        assert np.max(np.abs(records[a][0]-records[b][0]))>.01,(a,b)
    if stereo and light:
        assert records["wrap_seam"][1]["atlas_samples"]>=2

def hashes(folder,names):
    return {file:hashlib.sha256((folder/file).read_bytes()).hexdigest() for file in names}

def main():
    package=Path(sys.argv[2])
    upstream=package/"Shaders"
    version=json.loads((package/"package.json").read_text(encoding="utf-8-sig"))["version"]
    if version!="1.1.0":
        raise ValueError("Use GPU Particle Volumes 1.1.0 as the reference.")
    ctx=gl.create_standalone_context(require=430,backend="egl")
    results={}
    for additive in (False,True):
        original=upstream/("Simple Additive.shader" if additive else "Simple.shader")
        source=SHADERS/("ParticleAdditive.shader" if additive else "ParticleSimple.shader")
        for stereo in (False,True):
            for light in (False,True):
                name=("additive" if additive else "simple")+("_spi" if stereo else "_mono")+("_lv_fog" if light else "_unlit")
                ref=draw_cases(ctx,original,False,additive,stereo,light)
                out=draw_cases(ctx,source,True,additive,stereo,light)
                validate(ref,stereo,light)
                validate(out,stereo,light)
                cases_out={}
                for key,(image,counts) in out.items():
                    baseline,old=ref[key]
                    diff=np.abs(image-baseline)
                    error=float(diff.max())
                    codes=np.abs(quantized(image)-quantized(baseline))
                    mismatch=int(np.any(codes>0,axis=-1).sum())
                    max_code=int(codes.max())
                    mask_mismatch=int(np.sum(coverage(image)!=coverage(baseline)))
                    assert mask_mismatch==0,(name,key,mask_mismatch)
                    assert error<2e-5 and max_code<=1,(name,key,error,mismatch,max_code)
                    if light and key=="wrap_seam":
                        assert old["atlas_samples"]==8 and counts["atlas_samples"]==2
                    if key in ("outside_include","excluded","exclude_only","density_zero","exclude_last_128"):
                        assert counts["generated_vertices"]==0 and counts["atlas_samples"]==0
                    if key=="single":
                        eyes=1+int(stereo)
                        assert old["vs"]==4*eyes and counts["vs"]==eyes
                        assert old["matrix_tests"]==8*eyes and counts["matrix_tests"]==2
                        if light:
                            assert old["atlas_samples"]==4*eyes and counts["atlas_samples"]==1
                    cases_out[key]=dict(foreground_per_eye=coverage(image).sum(axis=(1,2)).tolist(),
                                        max_abs=error,rgba8_different=mismatch,max_rgba8_step=max_code,coverage_different=mask_mismatch,
                                        reference=list(old.values()),candidate=list(counts.values()))
                results[name]=cases_out
    rows=[r for v in results.values() for r in v.values()]
    layers=sum(len(r["foreground_per_eye"]) for r in rows)
    print(json.dumps(dict(status="pass",renderer=ctx.info["GL_RENDERER"],
        scope="Translated HLSL, synthetic GPV and VRCLV inputs. Logical instruction counters only. No Unity or VRChat.",
        reference="GPU Particle Volumes "+version,
        reference_hashes=hashes(upstream,["Simple.shader","Simple Additive.shader","LightVolumes.cginc","LightVolumesBuildConfig.cginc"]),
        candidate_hashes=hashes(SHADERS,["ParticleSimple.shader","ParticleAdditive.shader","Particle.cginc",
                                        "VRCLV/LightVolumes.cginc","VRCLV/LightVolumesBuildConfig.cginc"]),
        particle_zero="The original division by zero is undefined. Compare ID 0 to original ID 4 at zero motion/size jitter; all other IDs preserved.",
        size_per_eye=[N,N],linked_programs=2*len(results),compiled_stages=5*len(results),
        comparisons=len(rows),draws=2*len(rows),compared_pixels=layers*N*N,
        foreground=sum(sum(r["foreground_per_eye"]) for r in rows),
        max_abs=max(r["max_abs"] for r in rows),
        rgba8_different=sum(r["rgba8_different"] for r in rows),
        max_rgba8_step=max(r["max_rgba8_step"] for r in rows),
        coverage_different=sum(r["coverage_different"] for r in rows),
        counter_order=TALLY,variants=results),indent=2))
    ctx.release()

if __name__=="__main__":
    main()
