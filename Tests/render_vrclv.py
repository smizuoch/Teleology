"""Numerical tests of the shipped Teleology and VRC Light Volumes includes.

Run from archive root: python Tests/render_vrclv.py /path/to/CGIncludes
Requires Python, numpy, moderngl, glcontext, EGL, glslangValidator, spirv-cross.
Uploads synthetic global uniforms and floating-point atlas data. No Unity
runtime, SDK build, VRChat manager, world bake or HMD is involved.
"""
import hashlib
import json
from pathlib import Path
from render_common import SHADERS, compile_stage, glsl, reflection
import sys
import tempfile

import moderngl as gl
import numpy as np

WRAPPER = """
#include "UnityCG.cginc"
#include "SDLight.cginc"
float4 _TestBase, _TestWS, _TestNormal;
float4 frag() : SV_Target {
    return float4(SDLight(_TestBase.xyz, _TestWS.xyz, _TestNormal.xyz), 1.0);
}
"""
TRIANGLE = """#version 430 core
void main() {
  vec2 p = vec2((gl_VertexID << 1) & 2, gl_VertexID & 2);
  gl_Position = vec4(p * 2.0 - 1.0, 0.0, 1.0);
}
"""
BASE = np.array([0.56, 0.41, 0.73])
AMBIENT = np.array([0.5, 0.6, 0.7])
DIRECTION = np.array([[0.1, -0.03, 0.06], [-0.12, 0.12, -0.1], [0.2, 0.1, 0.15]])
GRADIENT = np.array([0.24, 0.32, 0.4])
SECOND = np.array([0.125, 0.25, 0.375])
TINT = np.array([0.7, 1.25, 0.9])
LIGHT = np.array([2.0, 1.6, 1.2])
PROBE = np.array([0.06, 0.07, 0.09])
COOKIE = np.array([0.5, 0.25, 0.625, 0.75])
Z = np.array([0.0, 0.0, 1.0])

def compile_shader(ctx, includes, specular, gamma=False):
    with tempfile.TemporaryDirectory() as folder:
        src = Path(folder) / "light.hlsl"
        src.write_text(WRAPPER)
        keywords = ["SD_LV_SPECULAR"] if specular else []
        if gamma:
            keywords.append("UNITY_COLORSPACE_GAMMA")
        spv = compile_stage(src, "frag", includes, 45, keywords)
        reflect = reflection(spv)
        translated = glsl(spv)
    return ctx.program(vertex_shader=TRIANGLE, fragment_shader=translated), reflect

def atlas(ctx):
    data = np.zeros((2, 2, 12, 4), "f4")
    for z, y, x in np.ndindex((2, 2, 2)):
        data[z, y, x, :3] = AMBIENT + (np.array([x, y, z]) - 0.5) * GRADIENT
        data[z, y, 2+x, :3] = DIRECTION[0]
        data[z, y, 4+x, :3] = DIRECTION[1]
        data[z, y, x:6:2, 3] = DIRECTION[2]
        data[z, y, 6+x, :3] = SECOND
    tex = ctx.texture3d((12, 2, 2), 4, data, dtype="f4")
    tex.filter = (gl.LINEAR, gl.LINEAR)
    tex.repeat_x = tex.repeat_y = tex.repeat_z = False
    return tex

def pipeline(ctx, includes, specular, gamma=False):
    program, reflection = compile_shader(ctx, includes, specular, gamma)
    vao = ctx.vertex_array(program, [])
    target = ctx.simple_framebuffer((1, 1), components=4, dtype="f4")
    target.use()
    buffers = []
    locations = {}
    for block in reflection["ubos"]:
        name = block["name"].replace("$", "_")
        ubo = ctx.buffer(reserve=program[name].size)
        ubo.bind_to_uniform_block(program[name].binding)
        buffers.append(ubo)
        for field in reflection["types"][block["type"]]["members"]:
            locations[field["name"]] = (ubo, field["offset"], field.get("array_stride", 0))

    def put(key, value, i=0):
        buf, offset, stride = locations[key]
        buf.write(np.ascontiguousarray(value, "f4"), offset=offset + stride*i)

    cluster = ctx.texture((1, 1), 4, dtype="i4")
    cluster.filter = (gl.NEAREST, gl.NEAREST)
    cookies = ctx.texture_array((1, 1, 6), 4, np.tile(COOKIE.astype("f4"), (6, 1)), dtype="f4")
    shadows = ctx.texture_array((1, 1, 6), 4, dtype="f4")
    textures = [atlas(ctx), cluster, cookies, shadows]
    for i, (key, tex) in enumerate(zip(
            ["LightVolumesampler", "ClusterMask", "PointLightVolumeTexturesampler",
             "PointLightVolumeShadowTexturesampler"], textures)):
        sampler, = [k for k in program if "Combined_Udon" + key in k]
        program[sampler] = i
        tex.use(i)

    def draw(*, normal=Z, ws=(0, 0, 0), volumes=1, additives=0, additive=0,
             bias=0, tint=(1, 1, 1), enabled=1, version=3, strength=1, rotate=False,
             smoothness=0.4, metallic=0, point_shading=3, probe=False, mask=None,
             light=None, shadow=None, overdraw=8, slot=0, origin=(0, 0, 0)):
        for buf in buffers:
            buf.clear()
        put("_TestBase", BASE)
        put("_TestNormal", normal)
        put("_TestWS", ws)
        put("_SDStrength", strength)
        put("_SDBias", bias)
        put("_SDAdditive", additive)
        put("_SDPointShading", point_shading)
        if specular:
            put("_SDMetallic", metallic)
            put("_SDSmoothness", smoothness)
            put("_WorldSpaceCameraPos", [0, 0, 2])
        put("_UdonLightVolumeEnabled", enabled)
        put("_UdonLightVolumeVersion", version)
        put("_UdonLightVolumeCount", volumes)
        put("_UdonLightVolumeAdditiveCount", additives)
        put("_UdonLightVolumeAdditiveMaxOverdraw", overdraw)
        put("_UdonLightVolumeProbesBlend", int(probe))
        if probe:
            for suffix, value in zip("rgb", PROBE):
                put("unity_SHA"+suffix, [0, 0, 0, value])
        for i in range(volumes):
            matrix = np.eye(4)
            if i == 0:
                matrix[:3, 3] = -np.asarray(origin)
            put("_UdonLightVolumeInvWorldMatrix", matrix.T, i)
            put("_UdonLightVolumeInvLocalEdgeSmooth", [10, 10, 10], i)
            put("_UdonLightVolumeColor", [*tint, int(rotate)], i)
            if rotate:
                put("_UdonLightVolumeRotation", [0, -1, 0, 0], 2*i)
                put("_UdonLightVolumeRotation", [1, 0, 0, 0], 2*i+1)
            for j, scale in enumerate([1/12, 1/2, 1/2]):
                put("_UdonLightVolumeUvwScale",
                    [(i*6+j*2+0.5)/12, 0.25, 0.25, scale], 3*i+j)

        if mask is not None:
            put("_UdonClusteringEnabled", 1)
            put("_UdonFroxelGrid", [1, 1, 1, 0])
            put("_UdonFroxelDepth", [1, 4, 1, 0.5])
            put("_UdonFroxelProjection", [1, 1, 0, 0])
            put("_UdonFroxelRight", [1, 0, 0, 0])
            put("_UdonFroxelUp", [0, 1, 0, 0])
            put("_UdonFroxelForward", [0, 0, 1, -2])
            cluster.write(np.array(mask, "u4"))

        if light:
            put("_UdonPointLightVolumeCount", slot+1)
            spot = light.startswith("spot")
            area = light.startswith("area")
            source_z = -1 if area else 1
            put("_UdonPointLightVolumePosition",
                [0, 0, source_z, -1 if spot else 1], slot)
            put("_UdonPointLightVolumeColor", [*LIGHT, 3 if area else 0.5], slot)
            direction = [0, 0, 0, 1]
            if spot:
                direction = [0, 0, 1 if light == "spot_away" else -1, 2]
            if light == "area_away":
                direction = [0, 1, 0, 0]
            put("_UdonPointLightVolumeDirection", direction, slot)
            custom = -1 if light == "cookie" else 1 if light == "lut" else 0
            put("_UdonPointLightVolumeCustomID",
                [custom, -1 if shadow is not None else 0, 4, 0.25 if shadow is not None else 0], slot)
            if shadow is not None:
                put("_UdonPointLightVolumeShadowCubeCount", 1)
                put("_UdonPointLightVolumeShadowCount", 1)
                put("_UdonPointLightVolumeShadowRotationData", [0, 0, 0, 1], slot)
                put("_UdonPointLightVolumeShadowReceiverParams", [0.001, -0.25, 1.25, 0.001])
                depth = 2*shadow - 1
                mean = np.array([np.exp(5.54*depth), -np.exp(-5*depth)])
                moments = np.concatenate([mean, mean**2]).astype("f4")
                shadows.write(np.tile(moments, (6, 1)))
        target.clear()
        vao.render(mode=gl.TRIANGLES, vertices=3)
        result = np.frombuffer(target.read(components=4, dtype="f4"), "f4")
        error = ctx.error
        if error != "GL_NO_ERROR" or not np.isfinite(result).all() or result[3] != 1:
            raise RuntimeError((error, result))
        return result[:3]

    return draw

def main():
    ctx = gl.create_standalone_context(require=430, backend="egl")
    includes = Path(sys.argv[1])
    errors = {}

    def test(name, expected, **inputs):
        rgb = draw(**inputs)
        expected = np.broadcast_to(expected, (3,))
        np.testing.assert_allclose(rgb, expected, rtol=0, atol=3e-5, err_msg=name)
        errors[name] = float(np.abs(rgb-expected).max())

    draw = pipeline(ctx, includes, specular=False)
    direct = AMBIENT + DIRECTION[2]
    test("disabled", BASE, enabled=0)
    test("legacy", BASE, version=1)
    test("v2", BASE*direct, version=2)
    test("zero_strength", BASE, strength=0)
    test("partial_strength", BASE*(0.75 + direct*0.25), strength=0.25)
    test("tinted", BASE*direct*TINT, tint=TINT)
    test("rotation", BASE*(AMBIENT-DIRECTION[1]), normal=[1, 0, 0], rotate=True)
    test("biased", BASE*(direct + GRADIENT*Z*0.125), bias=0.125)
    test("translated", BASE*(direct - GRADIENT*Z*0.2), origin=Z*0.2)
    test("probes", BASE*PROBE, ws=Z, probe=True)
    test("probes_mix", BASE*(PROBE + direct + GRADIENT*Z*0.45)*0.5, ws=Z*0.45, probe=True)
    test("additive_without_volume", BASE, additive=1)
    test("additive_only", BASE*(1+direct), additive=1, additives=1, volumes=2)
    test("additive_clamped", BASE, additive=1, additives=1, overdraw=0)
    test("regular_and_additive", BASE*(SECOND+direct), volumes=2, additives=1)
    test("skip_outside_additive", BASE*SECOND, ws=Z, volumes=2, additives=1)
    for i, axis in enumerate(np.eye(3)):
        for sign in [-1, 1]:
            test("axis_%d_%+d" % (i, sign), BASE*(AMBIENT + sign*DIRECTION[i]),
                 normal=axis*sign*2.5)
    rng = np.random.default_rng(301)
    for i in range(64):
        p = rng.uniform(-0.39, 0.39, 3)
        n = rng.normal(size=3)
        n /= np.linalg.norm(n)
        test(f"atlas_{i}", BASE*(AMBIENT + GRADIENT*p + n@DIRECTION), ws=p, normal=n)

    incident = LIGHT*(0.75**2)/2
    point = BASE*incident*(1+1/np.sqrt(2))
    point_args = dict(volumes=0, light="point")
    test("point", point, **point_args)
    test("point_biased", point, bias=0.2, **point_args)
    test("point_outside", 0, ws=-Z*2, **point_args)
    test("point_back", 0, normal=-Z, **point_args)
    test("point_no_shading", BASE*incident*(1-1/np.sqrt(2)),
         normal=-Z, point_shading=0, **point_args)
    test("point_summed", BASE*direct+point, light="point")
    test("point_add", BASE+point, additive=1, light="point")
    test("point_cookie", point*COOKIE[:3], light="cookie", volumes=0)
    test("point_lut", BASE*2*LIGHT*COOKIE[:3], light="lut", volumes=0)
    test("spot", BASE*incident*(1+1/np.sqrt(1.5)), volumes=0, light="spot")
    test("spot_away", 0, volumes=0, light="spot_away")
    t = 1/(4*np.sqrt(1.5))
    angle = t*(np.pi/4+0.2730815*(1-t))
    test("area", BASE*LIGHT*0.75*angle*(2-angle/np.pi),
         normal=-Z, volumes=0, light="area")
    test("area_away", 0, normal=-Z, volumes=0, light="area_away")
    test("evsm_lit", point, shadow=0.6, **point_args)
    test("evsm_shadow", 0, shadow=0.1, **point_args)
    test("cluster_empty", 0, mask=[0, 0, 0, 0], **point_args)
    for slot in [0, 31, 32, 63, 73, 127]:
        mask = [0]*4
        mask[slot//32] = 1 << (slot%32)
        test(f"cluster_{slot}", point, slot=slot, mask=mask, **point_args)

    draw = pipeline(ctx, includes, specular=True)
    test("spec_disabled", BASE, enabled=0)
    test("spec_empty_add", BASE, additive=1)
    dominant = DIRECTION.sum(axis=1)
    half = dominant/np.linalg.norm(dominant)+Z
    nh = half[2]/np.linalg.norm(half)
    for smoothness, metallic in [(0.4, 0), (0.25, 0.75), (0.3, 1)]:
        f0 = 0.04*(1-metallic)+BASE*metallic
        a = (1-smoothness*0.9)**4
        spec = AMBIENT*f0*1.5*a/(np.pi*(1+(a-1)*nh**2)**2)
        effective = (4*(1-smoothness)**4 + 1)/5
        point_spec = incident*f0/(4*effective)
        params = dict(smoothness=smoothness, metallic=metallic)
        lit = BASE*(1-metallic)*direct+spec
        test(f"spec_volume_{metallic}", lit, **params)
        test(f"spec_add_{metallic}", BASE+lit, additive=1, additives=1, **params)
        test(f"spec_point_{metallic}", (1-metallic)*point+point_spec, **point_args, **params)
        test(f"spec_summed_{metallic}", lit+(1-metallic)*point+point_spec, light="point", **params)

    draw = pipeline(ctx, includes, specular=False, gamma=True)
    linear = BASE*(BASE*(BASE*0.305306011 + 0.682171111)+0.012522878)
    test("gamma", 1.055*(linear*direct)**(1/2.4)-0.055)
    test("gamma_disabled", BASE, enabled=0)

    report = dict(status="pass", renderer=ctx.info["GL_RENDERER"],
                  scope="Translated SDLight and VRCLV includes. Synthetic globals and atlas. No Unity or VRChat run.",
                  sources={f: hashlib.sha256((SHADERS/f).read_bytes()).hexdigest()
                           for f in ["SDLight.cginc", "VRCLV/LightVolumes.cginc",
                                     "VRCLV/LightVolumesBuildConfig.cginc"]},
                  shader_target=45, variants=["diffuse", "specular", "gamma_diffuse"],
                  tests=len(errors), absolute_tolerance=3e-5, max_rgb_error=max(errors.values()),
                  atlas_samples=64,
                  cases=[name for name in errors if not name.startswith("atlas_")])
    print(json.dumps(report, indent=2))
    ctx.release()

if __name__ == "__main__":
    main()
