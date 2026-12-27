"""Stereo regression for the full-resolution VRCLV diffuse lighting path.

Run at the root of the archive with the same dependencies as render_pair.py:
    python Tests/shared_lighting.py /path/to/CGIncludes
Append --gamma for an additional run with UNITY_COLORSPACE_GAMMA enabled.
Compares paired geometry and the new shared path on the same 32-bit targets.
The instrumentation counts shader texture calls, not memory transactions.
No changes to the production shaders are made on disk.
"""
import ctypes
import hashlib
import json
from pathlib import Path
import re
import sys
import tempfile

import numpy as np
import moderngl as gl
import render_pair as rp

SIZE = 128
N = 8
SOURCES = ("Expansion.shader", "SDLight.cginc", "SDNormals.cginc",
           "StereoOcclusion.cginc", "StereoLight.cginc", "VRCLV/LightVolumes.cginc",
           "VRCLV/LightVolumesBuildConfig.cginc")
TAGS = ("SD_PAIR", "SD_PAIR_EXACT")

class Instrument:
    """Reuse the existing translator and add a counter around each atlas read."""
    def __init__(self, ctx):
        self.ctx = ctx

    def __getattr__(self, key):
        return getattr(self.ctx, key)

    def program(self, **shaders):
        for i, stage in enumerate(["vertex_shader", "geometry_shader", "fragment_shader"]):
            code = shaders[stage]
            pattern = r"textureLod\((\w*Combined_UdonLightVolumesampler\w*), "
            sampler = re.search(pattern, code)
            direct = re.search(r"texelFetch\((\w*Combined_UdonLightVolume\w*), ", code)
            route = re.search(r"flat in uint (\w+_route);",code) if i==2 else None
            pre = "layout(std430,binding=1) buffer AtlasCounter { uint atlasReads[3]; uint routes[3]; };\n"
            if sampler:
                code = re.sub(pattern, "readAtlas(", code)
                pre += "vec4 readAtlas(vec3 p, float lv) { atomicAdd(atlasReads[" + str(i) + "], 1u); "
                pre += "return textureLod(" + sampler.group(1) + ", p, lv); }\n"
            if direct:
                code = code.replace(direct.group(0), "fetchAtlas(")
                pre += "vec4 fetchAtlas(ivec3 p, int lv) { atomicAdd(atlasReads[" + str(i) + "], 1u); "
                pre += "return texelFetch(" + direct.group(1) + ", p, lv); }\n"
            probe = "atomicAdd(routes[min("+route.group(1)+", 2u)],1u);" if route else ""
            shaders[stage], count = re.subn(r"void main\(\)\s*\{",pre+"void main() {\n"+probe,code)
            assert count==1
        return self.ctx.program(**shaders)

def link(ctx, keyword, local):
    original = rp.SOURCE
    with tempfile.TemporaryDirectory() as td:
        rp.SOURCE = Path(td) / "Expansion.shader"
        flags = "#define " + keyword + " 1\n"
        if "--gamma" in sys.argv[2:]:
            flags += "#define UNITY_COLORSPACE_GAMMA 1\n"
        rp.SOURCE.write_text(original.read_text().replace(
            "CGPROGRAM", "CGPROGRAM\n"+flags, 1))
        try:
            return rp.link(Instrument(ctx), local, local, False, True)
        finally:
            rp.SOURCE = original

def atlas(ctx, uniform):
    rng = np.random.default_rng(724)
    d = rng.uniform(-.06, .08, (N, N, 6*N, 4)).astype("f4")
    for i in (0, 1):
        sh = d[:, :, i*3*N:(i+1)*3*N]
        sh[:, :, :N, :3] += [.47, .61, .32] if not i else [.65, .28, .41]
        sh[:, :, N//2:N, :3] *= [.3, .2, .6]
        sh[:, 3:5, :N, :3] *= .5
        if uniform:
            for j in range(3):
                sh[:, :, j*N:(j+1)*N] = sh[0, 0, j*N].copy()
    if uniform==2:
        d[4,4,4,1] += .38
    if uniform==3:
        d[4,4,2*N+4,3] += .43
    vol = ctx.texture3d((6*N, N, N), 4, d, dtype="f4")
    vol.filter = (gl.LINEAR, gl.LINEAR)
    vol.repeat_x = vol.repeat_y = vol.repeat_z = False
    return vol

def scenes():
    yield "disabled", dict(enabled=0)
    yield "empty", dict(count=0)
    yield "probe_smooth", dict(count=0, smooth=True)
    yield "probe_isotropic_smooth", dict(count=0, smooth=True, isotropic=True)
    yield "probe_flat_oblique", dict(count=0, oblique=True)
    yield "probe_partial_strength", dict(count=0, strength=.61)
    yield "interior", dict()
    yield "interior_fine", dict(grid=8)
    yield "uniform", dict(uniform=True)
    yield "uniform_smooth", dict(uniform=True, smooth=True)
    yield "single_cell", dict(scale=.055)
    yield "one_texel_differs", dict(uniform=2, scale=.055)
    yield "constant_l0_varying_l1", dict(uniform=3, scale=.055)
    yield "single_cell_flat_uniform", dict(uniform=True, scale=.055)
    yield "single_cell_oblique_uniform", dict(uniform=True, scale=.055, oblique=True)
    yield "single_cell_smooth_uniform", dict(uniform=True, scale=.055, smooth=True)
    yield "single_cell_uniform_strength", dict(uniform=True, scale=.055, strength=.77)
    yield "single_cell_uniform_bias", dict(uniform=True, scale=.055, bias=.04)
    yield "single_cell_uniform_fine", dict(uniform=True, scale=.055, grid=8)
    yield "single_cell_uniform_point", dict(uniform=True, scale=.055, point=True)
    yield "uniform_point_far", dict(uniform=True, scale=.055, point=True, light_x=9)
    yield "uniform_point_touching", dict(uniform=True, scale=.055, point=True, light_x=2.09)
    yield "uniform_additive_only", dict(uniform=True, scale=.055, additive=1, adds=1)
    yield "uniform_additive_only_point", dict(uniform=True, scale=.055, additive=1, adds=1, point=True)
    yield "uniform_probe_and_additive", dict(uniform=True, scale=.055, adds=1)
    yield "uniform_additive_and_regular", dict(uniform=True, scale=.055, second_scale=.06, count=2, adds=1)
    yield "uniform_additive_and_regular_limited", dict(uniform=True, scale=.055, second_scale=.06,
                                                      count=2, adds=1, overdraw=0)
    yield "uniform_two_additive", dict(uniform=True, scale=.055, second_scale=.06, count=2,
                                      adds=2, additive=1)
    yield "uniform_two_additive_limit_one", dict(uniform=True, scale=.055, second_scale=.06,
                                                count=2, adds=2, additive=1, overdraw=1)
    yield "uniform_additive_crossing", dict(uniform=True, scale=1.4, additive=1, adds=1)
    yield "outside_probes", dict(shift=2)
    yield "outside_fallback", dict(shift=2, probe=0)
    yield "transition", dict(scale=1.7)
    yield "narrow_edge", dict(scale=.60, shift=.083)
    yield "transition_smoothed", dict(scale=1.7, smooth=True, bias=.08, oblique=True)
    yield "two_volumes", dict(scale=1.7, count=2)
    yield "other_interior", dict(shift=2, count=2)
    yield "inside_island", dict(scale=3.9, count=2)
    yield "guard_extrapolated_samples", dict(scale=1.7, half=.024)
    yield "overlap_rotated", dict(scale=1.7, count=2, rotate=True, smooth=True, grid=4)
    yield "additive", dict(scale=1.7, count=2, adds=1)
    yield "additive_only", dict(scale=1.7, count=2, adds=1, additive=1)
    yield "point_only", dict(count=0, point=True)
    yield "point_out_of_range", dict(count=0, point=True, light_x=9)
    yield "point_at_volume", dict(point=True)
    yield "shadow_at_volume", dict(point=True, shadow=True)
    yield "point_moved", dict(point=True, light_x=.48, smooth=True)
    yield "mixed", dict(point=True, scale=1.25, adds=1, count=2, bias=.03,
                        smooth=True, oblique=True, grid=5)
    yield "visible_right_only", dict(x=1.47, scale=.5)

def faces(ctx, grid, smooth):
    triangles = []
    for x, y in np.ndindex((grid, grid)):
        quad = (np.array([[0,0],[1,0],[1,1],[0,1]]) + [x,y]) / grid
        triangles.extend([quad[[0,1,2]], quad[[2,3,0]]])
    count = len(triangles)
    w = min(count,64)
    h = (count+63)//64
    data = np.zeros((w*h,6,4), "f4")
    uv = np.asarray(triangles)
    data[:count, :3, :2] = uv - .5
    data[:count, :3, 3] = uv[:,:,0]
    data[:count, 3:, 3] = uv[:,:,1]
    data[:count, 3:, 2] = 1
    if smooth:
        data[:count, 3:, :2] = 1.7*(uv-.5)
    return count, ctx.texture((6*w,h),4,data,dtype="f4")

def compare_source(ctx, keyword, local):
    prog, ubos, put = link(ctx, keyword, local)
    layers = ctx.texture_array((SIZE,SIZE,2),4,dtype="f4")
    dummy = ctx.texture((SIZE,SIZE),4,dtype="f4")
    target = ctx.framebuffer([dummy])
    target.use()
    api = ctypes.CDLL("libGL.so.1")
    api.glFramebufferTexture(0x8D40,0x8CE0,layers.glo,0)
    assert api.glCheckFramebufferStatus(0x8D40) == 0x8CD5
    stats = ctx.buffer(reserve=len(rp.COUNTERS)*4)
    stats.bind_to_storage_buffer(0)
    reads = ctx.buffer(reserve=24)
    reads.bind_to_storage_buffer(1)
    def bind(key, slot, texture):
        name, = [k for k in prog if key in k]
        prog[name] = slot
        texture.use(slot)
    volumes = [atlas(ctx, i) for i in range(4)]
    checker = ctx.texture((2,2),4,np.array([[.8,.6,.4,1],[.4,.6,.9,1],
                         [.64,.79,.38,1],[.61,.48,.74,1]],"f4"),dtype="f4")
    depth = ctx.texture((1,1),2,dtype="f4")
    cluster = ctx.texture((1,1),4,dtype="i4")
    cookie = ctx.texture_array((1,1,6),4)
    z = np.where(np.indices((6,16,16))[2] >= 8, .05, .91)*2-1
    means = np.stack([np.exp(5.54*z),-np.exp(-5*z)],axis=-1)
    shadow = ctx.texture_array((16,16,6),4,
             np.concatenate([means,means*means],axis=-1).astype("f4"),dtype="f4")
    if not local:
        bind("_MainTex",1,checker)
    bind("_SDHDepth",2,depth)
    bind("Combined_UdonClusterMask",6,cluster)
    bind("Combined_UdonPointLightVolumeTexturesampler",7,cookie)
    bind("Combined_UdonPointLightVolumeShadowTexturesampler",8,shadow)

    def draw(count=1, adds=0, additive=0, smooth=False, bias=0, scale=.56,
             shift=0, grid=1, probe=1, enabled=1, strength=1, rotate=False,
             point=False, shadow=False, light_x=-.12, uniform=False, oblique=False, x=0,
             isotropic=False, second_scale=.53, overdraw=8, half=.5):
        for ubo in ubos.values():
            ubo.clear()
        # Both sampler3D variants (Load/GetDimensions and filtered SampleLevel)
        # must refer to the same atlas. SPIRV-Cross separates them in GLSL.
        bind("Combined_UdonLightVolumesampler",5,volumes[int(uniform)])
        if keyword=="SD_PAIR_EXACT":
            bind("Combined_UdonLightVolumeSPIRV",5,volumes[int(uniform)])
        put("_ProjectionParams",[1,.1,100,0])
        put("_SDHalf",[half,half,.01,0])
        put("_MainTex_ST",[1,1,0,0])
        put("_Color",[.7,.6,.9,1])
        put("unity_FogParams",[0,0,0,1])
        put("_SDStrength", strength)
        put("_SDAdditive", additive)
        put("_SDBias", bias)
        put("_SDPointShading", 3)
        put("_UdonLightVolumeEnabled",enabled)
        put("_UdonLightVolumeVersion",3)
        put("_UdonLightVolumeCount",count)
        put("_UdonLightVolumeAdditiveCount",adds)
        put("_UdonLightVolumeAdditiveMaxOverdraw",overdraw)
        put("_UdonLightVolumeProbesBlend",probe)
        directional = [0,0,0] if isotropic else [.035,-.025,.02]
        for i, c in enumerate("rgb"):
            put("unity_SHA"+c, [*directional, .1+i*.05])
        for i in range(count):
            m = np.eye(4)
            m[:3,:3] *= second_scale if i else scale
            m[:3,3] = [0 if i else shift,0,m[2,2]]
            put("_UdonLightVolumeInvWorldMatrix",m.T,i)
            put("_UdonLightVolumeInvLocalEdgeSmooth",[8,8,8],i)
            put("_UdonLightVolumeColor",[.94,.83,1,int(rotate)],i)
            if rotate:
                put("_UdonLightVolumeRotation",[0,-1,0,0],2*i)
                put("_UdonLightVolumeRotation",[1,0,0,0],2*i+1)
            for j,step in enumerate([(N-1)/(6*N),(N-1)/N,(N-1)/N]):
                put("_UdonLightVolumeUvwScale",
                    [((i*3+j)*N+.5)/(6*N),.5/N,.5/N,step],3*i+j)
        if point:
            put("_UdonPointLightVolumeCount",1)
            put("_UdonPointLightVolumePosition",[light_x,0,-.42,1])
            put("_UdonPointLightVolumeColor",[.32,.48,.55,.5])
            put("_UdonPointLightVolumeDirection",[0,0,0,1])
            put("_UdonPointLightVolumeCustomID",[0,-1 if shadow else 0,4,.25 if shadow else 0])
            if shadow:
                put("_UdonPointLightVolumeShadowCubeCount",1)
                put("_UdonPointLightVolumeShadowCount",1)
                put("_UdonPointLightVolumeShadowRotationData",[0,0,0,1])
                put("_UdonPointLightVolumeShadowReceiverParams",[.001,-.25,1.25,.001])
        for i, eye in enumerate([-.065,.065]):
            view = rp.model(-eye,0)
            put("unity_StereoMatrixP",rp.PROJ.T,i)
            put("unity_StereoMatrixV",view.T,i)
            put("unity_StereoMatrixVP",(rp.PROJ @ view).T,i)
            put("unity_StereoWorldSpaceCameraPos",[eye,0,0],i)
        ubos["UnityDrawCallInfo"].write(np.asarray([0,1],"i4"))
        world = rp.model(x,-1)
        if oblique:
            world[:3,:3] = [[.91,.03,.26],[0,1.07,0],[-.19,.08,.92]]
        trans = world if local else np.eye(4)
        put("unity_Builtins0Array",[trans.T, np.linalg.inv(trans).T])
        extras = []
        if not local:
            rows = ctx.texture((4,1),4,np.vstack([world[:3],[1]*4]).astype("f4"),dtype="f4")
            bind("_Rows",3,rows)
            extras.append(rows)
        triangles, tex = faces(ctx,grid,smooth)
        bind("_SDFaces",4,tex)
        put("_SDFaceCount",triangles)
        codes = np.array([[0,j%256,j//256] for j in range((triangles+11)//12)],"f4")
        vb = ctx.buffer(codes)
        vao = ctx.vertex_array(prog,[(vb,"3f","input_code")])
        target.clear()
        stats.clear()
        reads.clear()
        vao.render(mode=gl.POINTS,instances=2)
        ctx.memory_barrier(gl.BUFFER_UPDATE_BARRIER_BIT)
        calls = np.frombuffer(reads.read(),"u4").tolist()
        color = np.frombuffer(layers.read(),"f4").reshape(2,SIZE,SIZE,4)
        assert ctx.error == "GL_NO_ERROR" and np.isfinite(color).all()
        for obj in [vao,vb,tex,*extras]:
            obj.release()
        return color, calls
    results = {name:draw(**params) for name,params in scenes()}
    for obj in [prog,layers,target,dummy,stats,reads,checker,depth,cluster,
                cookie,shadow,*volumes,*ubos.values()]:
        obj.release()
    return results

def main():
    ctx = gl.create_standalone_context(require=430,backend="egl")
    ctx.enable(gl.CULL_FACE)
    summary = {}
    controls = {}
    for local in [True,False]:
        ref,test = [compare_source(ctx,kw,local) for kw in TAGS]
        approx = compare_source(ctx,"SD_PAIR_DIFFUSE",local)
        assert ref["interior"][1][2] > 0
        assert ref["empty"][1][2] == 0
        for a,b in [("point_at_volume","interior"), ("point_at_volume","shadow_at_volume"),
                    ("transition","interior"), ("other_interior","outside_probes"),
                    ("one_texel_differs","single_cell_flat_uniform"),
                    ("constant_l0_varying_l1","single_cell_flat_uniform"),
                    ("uniform_point_far","single_cell_uniform_point"),
                    ("uniform_additive_and_regular","uniform_additive_and_regular_limited"),
                    ("uniform_two_additive","uniform_two_additive_limit_one")]:
            assert np.max(np.abs(ref[a][0]-ref[b][0]))>.01, (a,b,"ineffective controls")
        label = "local_solid" if local else "table_texture"
        controls[label] = {}
        for key in ["interior","single_cell","one_texel_differs","inside_island",
                    "shadow_at_volume","mixed"]:
            a,b = ref[key][0],approx[key][0]
            errors = int(np.any(np.rint(a.clip(0,1)*255)!=np.rint(b.clip(0,1)*255),axis=-1).sum())
            if "--gamma" in sys.argv[2:]:
                assert errors==0, (key,"unexpected Gamma approximation")
            else:
                assert errors>0, (key, "vertex approximation should show errors on this input")
            controls[label][key] = dict(max_abs=float(np.max(np.abs(a-b))),mismatched_rgba8_pixels=errors)
        group = {}
        for key in ref:
            expected, old = ref[key]
            output, new = test[key]
            active = np.count_nonzero(expected[...,3],axis=(1,2)).tolist()
            assert (active[0]==0 and active[1]>0) if key=="visible_right_only" else all(active)
            assert np.all(output[...,3]==expected[...,3])
            assert sum(new[3:])==sum(active), (key,"missing route counts",active,new)
            if key in ("single_cell_flat_uniform","probe_isotropic_smooth","empty",
                       "uniform_point_far","uniform_additive_only","uniform_two_additive",
                       "uniform_two_additive_limit_one","uniform_additive_and_regular"):
                assert new[4]==sum(active), (key,"shared result not exercised")
            if key=="single_cell_flat_uniform":
                assert sum(new[:3])<sum(old[:3]) and new[2]==0, (key,"atlas reuse not observed")
            if key in ("transition","narrow_edge","inside_island","uniform_additive_crossing"):
                assert new[3]==sum(active), (key,"transition fallback not exercised")
            if key in ("single_cell_smooth_uniform","one_texel_differs","constant_l0_varying_l1",
                       "single_cell_uniform_point","transition","inside_island","point_only"):
                assert new[4]==0, (key,"unsafe common result",new)
            if key=="interior":
                assert new[5]==sum(active), (key,"volume selection not shared")
            delta = np.abs(output-expected)
            error = float(delta.max())
            assert error < 3.e-6, (key, local, error)
            group[key] = dict(foreground=active, max_abs=error,
                              mismatched_float_pixels=int(np.any(delta>0,axis=-1).sum()),
                              mismatched_rgba8_pixels=int(np.any(np.rint(output.clip(0,1)*255)!=
                                                          np.rint(expected.clip(0,1)*255),axis=-1).sum()),
                              atlas_reads_vs_gs_fs_reference=old[:3], atlas_reads_vs_gs_fs_test=new[:3],
                              routes_fallback_shared_selected=new[3:])
        summary[label] = group
    rows = [r for group in summary.values() for r in group.values()]
    assert not any(r["mismatched_rgba8_pixels"] for r in rows), "RGBA8 mismatch"
    print(json.dumps(dict(status="pass",renderer=ctx.info["GL_RENDERER"],
        scope="Synthetic VRCLV on translated SPI shaders. RGBA32F readback. No native Unity, VRChat or HMD.",
        reference=TAGS[0],test=TAGS[1],size_per_eye=[SIZE,SIZE],
        sources={k:hashlib.sha256((rp.FOLDER/k).read_bytes()).hexdigest() for k in SOURCES},
        stereo_comparisons=len(rows),draws=2*len(rows),separate_control_draws=len(rows),
        compared_pixels=len(rows)*SIZE*SIZE*2,foreground=sum(sum(r["foreground"]) for r in rows),
        max_abs=max(r["max_abs"] for r in rows),
        mismatched_float_pixels=sum(r["mismatched_float_pixels"] for r in rows),
        mismatched_rgba8_pixels=sum(r["mismatched_rgba8_pixels"] for r in rows),
        vertex_approximation_controls=controls,cases=summary),indent=2))
    ctx.release()

if __name__=="__main__":
    main()
