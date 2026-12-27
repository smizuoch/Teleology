"""Compare Expansion stereo paths to independent per-eye triangle rasterization.

Run at ZIP root: python Tests/render_pair.py /path/to/CGIncludes
Requires EGL, numpy, moderngl, glslangValidator, spirv-cross and Tests/hiz.atlas.
This tests the package's HLSL translated to GLSL on software OpenGL, not Unity
or VRChat. Counter probes measure logical shader work, not memory transactions,
cycles, GPU timings, draw submissions or native compiler optimizations.
"""
import ctypes
import hashlib
import json
from pathlib import Path
import re
from render_common import SHADERS as FOLDER, STAGES, bind_fields, compile_stage, depth_atlas, glsl, link_program, reflection, shader_source
import sys
import tempfile

import moderngl as gl
import numpy as np

SOURCE = FOLDER / "Expansion.shader"
SIZE = 192
PROJ = np.array([[1,0,0,0], [0,1,0,0], [0,0,-1,-.2], [0,0,-1,0]])
COLORS = [[1,0,0,1], [0,1,0,1], [0,0,1,1]]
COUNTERS = "vs_calls row_fetches gs_calls active_packets face_fetches left_vertices right_vertices depth_fetches".split()
SSBO = """
layout(std430,binding=0) buffer Diagnostics { uint tally[8]; };
"""

def instrument(code, stage):
    pre = SSBO
    if stage == "vert":
        probe = "atomicAdd(tally[0], 1u);"
        field, index = "Rows", 1
    else:
        probe = "atomicAdd(tally[2], 1u);"
        field, index = "SDFaces", 4
        code = code.replace("EmitVertex();", "atomicAdd(tally[5+gl_Layer],1u); EmitVertex();")
    match = re.search(r"texelFetch\((\w*_" + field + r"\w*), ", code)
    if match:
        code = code.replace(match.group(0), "observedFetch(")
        pre += "bool touched = false;\nvec4 observedFetch(ivec2 p, int mip) {\n"
        if stage == "geom":
            pre += "if (!touched) { atomicAdd(tally[3],1u); touched=true; }\n"
        pre += f"atomicAdd(tally[{index}],1u); return texelFetch({match.group(1)}, p, mip); }}\n"
    depth = re.search(r"texelFetch\((\w*_SDHDepth\w*), ", code)
    if depth:
        code = code.replace(depth.group(0), "depthFetch(")
        pre += "vec4 depthFetch(ivec2 p, int mip) { atomicAdd(tally[7],1u); "
        pre += f"return texelFetch({depth.group(1)}, p, mip); }}\n"
    return code.replace("void main()\n{", pre + "void main() {\n" + probe)

def link(ctx, local, solid, pair, lit, features=("SD_HIZ",)):
    keywords = ["SD_WALL", *features, "STEREO_INSTANCING_ON", "INSTANCING_ON"]
    if lit:
        keywords.extend(["SD_LV_SPECULAR" if lit=="spec" else "SD_LV","FOG_LINEAR"])
    if pair:
        keywords.append("SD_PAIR_DIFFUSE" if pair=="diffuse" else "SD_PAIR")
    if local:
        keywords.append("SD_LOCAL")
    if solid:
        keywords.append("SD_SOLID")
    shaders, bindings, fields = {}, {}, {}
    with tempfile.TemporaryDirectory() as tmp:
        src = Path(tmp) / "pair.hlsl"
        src.write_text(shader_source(SOURCE))
        for stage, name in STAGES.items():
            spv = compile_stage(src, stage, sys.argv[1], 50, ["UNITY_FORCE_MAX_INSTANCE_COUNT=8", *keywords])
            globals_name = "_Global" if stage == "vert" else name.title()+"Globals"
            code = bind_fields(glsl(spv), reflection(spv), globals_name, bindings, fields)
            if stage == "geom":
                code = re.sub(r"\) in (uvec\d) batch_", r") flat in \1 batch_", code)
            if stage != "frag":
                code = instrument(code, stage)
            shaders[name+"_shader"] = code
    return link_program(ctx, shaders, bindings, fields)

def model(x=0, z=-2, y=0):
    m = np.eye(4)
    m[:3,3] = [x, y, z]
    return m

def mesh(count):
    width = int(np.ceil(np.sqrt(count)))
    data = []
    for i in range(count):
        x, y = (i%width)/width - .5, (i//width)/width - .5
        size = .971/width
        data.append([[x,y,0,0,0], [x+size,y,0,1,0], [x,y+size,0,0,1]])
    return np.asarray(data, "f4")

def cases():
    yield "both", [model()], [(0,), (0,)], {}
    yield "tail", [model()], [(0,), (0,)], dict(count=65)
    yield "edge_left", [model(-2.5)], [(0,), ()], dict(count=1)
    yield "edge_right", [model(2.5)], [(), (0,)], dict(count=1)
    yield "behind", [model(z=4)], [(), ()], {}
    yield "wall", [model(z=-8)], [(), ()], dict(wall=True)
    yield "wall_edge", [model(1.47,-8)], [(), (0,)], dict(wall=True)
    yield "probe", [model(z=-8)], [(), ()], dict(probe=True)
    yield "probe_edge", [model(z=-8)], [(), (0,)], dict(probe=True, eyes=(-.03,.53))
    yield "mirror", [model(z=-8)], [(0,), (0,)], dict(probe=True, wall=True, mirror=True)
    yield "near", [model(z=-.12)], [(0,), (0,)], dict(half_z=.2)
    yield "wall_crossing", [model(z=-4)], [(0,), (0,)], dict(wall=True,half_z=.2)
    yield "mixed", [model(-.62),model(.62),model(2.5),model(-2.5),model(6)], [
        (0,1,3), (0,1,2)], dict(count=13)

def prepare(ctx):
    api = ctypes.CDLL("libGL.so.1")
    layers = ctx.texture_array((SIZE, SIZE, 2), 4)
    target = ctx.framebuffer(color_attachments=[ctx.texture((SIZE,SIZE),4)])
    target.use()
    api.glFramebufferTexture(0x8D40, 0x8CE0, layers.glo, 0)
    if api.glCheckFramebufferStatus(0x8D40) != 0x8CD5:
        raise RuntimeError("layered framebuffer unavailable")
    ref_target = ctx.simple_framebuffer((SIZE,SIZE))
    ref = ctx.program(vertex_shader="""#version 430
        in vec3 xyz; in vec2 st; out vec2 uv; uniform mat4 vp, model;
        void main() { gl_Position=vp*(model*vec4(xyz,1.0)); uv=st; }
        """,fragment_shader="""#version 430
        in vec2 uv; out vec4 color;
        uniform sampler2D surface; uniform bool solid; uniform vec4 tint; uniform vec3 factor;
        void main(){ color=solid ? tint : texture(surface,uv); color.rgb *= factor; }
        """)
    ref["surface"] = 1
    checker = ctx.texture((2,2),4,bytes([245,0,0,255, 0,255,0,255, 0,0,236,255, 255,190,130,255]))
    checker.filter = (gl.NEAREST, gl.NEAREST)
    atlas = depth_atlas(ctx)
    counters = ctx.buffer(reserve=len(COUNTERS)*4)
    counters.bind_to_storage_buffer(0)
    return layers, target, ref_target, ref, checker, atlas, counters

def run(ctx, resources, local, solid, pair, lit=False, spec_reference=None, fixture=None):
    layers, target, ref_target, ref, checker, atlas, counters = resources
    features = fixture.features if fixture else ["SD_HIZ"]
    prog, buffers, put = link(ctx, local, solid, pair, lit, features)
    ref["solid"] = solid
    def bind(key, unit, tex):
        name, = [k for k in prog if key in k]
        prog[name] = unit
        tex.use(unit)
    if not solid:
        bind("_MainTex", 1, checker)
    bind("_SDHDepth", 2, atlas)
    put("_ProjectionParams", [1,.1,100,0])
    put("_SDCenter", [0,0,0,0])
    put("_SDOrigin", [0,0,-4,0])
    put("_SDNormal", [0,0,1,.05])
    put("_SDHU", [-1,0,0,64])
    put("_SDHV", [0,1,0,6])
    put("_SDHN", [0,0,-1,0])
    put("_MainTex_ST", [1,1,0,0])
    put("_Color", [1,1,1,1])
    extras = []
    ref["factor"] = [1,1,1]
    if lit:
        sh = np.array([0.7,0.8,0.6])
        ref["factor"] = tuple(sh*0.9)
        put("_SDStrength",1)
        put("_UdonLightVolumeEnabled",1)
        put("_UdonLightVolumeVersion",3)
        if lit=="spec":
            put("_SDSmoothness",.65)
            put("_SDMetallic",.35)
        for channel, value in zip("rgb", sh):
            put("unity_SHA"+channel,[.1,.03,.08,value] if lit=="spec" else [0,0,0,value])
        put("unity_FogParams",[0,0,0,0.9])
        extras = [ctx.texture3d((2,2,2),4), ctx.texture((1,1),4,dtype="i4"),
                  ctx.texture_array((1,1,6),4),ctx.texture_array((1,1,6),4)]
        for i, name in enumerate(["LightVolumesampler","ClusterMask","PointLightVolumeTexturesampler",
                                  "PointLightVolumeShadowTexturesampler"]):
            bind("Combined_Udon"+name,5+i,extras[i])
    results = {}

    def draw(tag, matrices, visible, count=12, wall=False, probe=False,
             mirror=False, eyes=(-.09,.09), half_z=.01):
        models = matrices if local else [np.eye(4)]
        views = [model(-x,0) for x in eyes]
        vp = [PROJ @ v for v in views]
        for i in range(2):
            put("unity_StereoMatrixP", PROJ.T, i)
            put("unity_StereoMatrixV", views[i].T, i)
            put("unity_StereoMatrixVP", vp[i].T, i)
            put("unity_StereoWorldSpaceCameraPos", [eyes[i],0,0], i)
        buffers["UnityDrawCallInfo"].write(np.asarray([0,len(models)], "i4"))
        for index, transform in enumerate(models):
            put("unity_Builtins0Array", [transform.T,np.linalg.inv(transform).T], index)
        put("_SDU", [1,0,0,int(wall)])
        put("_SDV", [0,1,0,int(wall)])
        put("_SDHalf", [.5,.5,half_z,0])
        put("_SDHEye", [0,0,0,.5 if probe else 0])
        put("_VRChatMirrorMode", int(mirror))
        put("_SDFaceCount", count)
        colors = [[1,1,1,1] if local else COLORS[i%3] for i in range(len(matrices))]
        temporary = []
        if not local:
            data = np.asarray([np.vstack([m[:3],c]) for m,c in zip(matrices,colors)],"f4")
            rows = ctx.texture((4,len(matrices)),4,data,dtype="f4")
            bind("_Rows",3,rows)
            temporary.append(rows)
        source = mesh(count)
        omitted = 0
        if fixture:
            omitted = fixture.setup(ctx, source, tag, bind, put, temporary)
        w,h = min(count,64), (count+63)//64
        stride = 6 if lit else 4
        data = np.zeros((w*h,stride,4), "f4")
        data[:count,:3] = source[:,:,:4]
        if lit:
            data[:count,3:,2] = 1
            data[:count,3:,3] = source[:,:,4]
        else:
            data[:count,3,:3] = source[:,:,4]
        faces = ctx.texture((stride*w,h),4,data,dtype="f4")
        bind("_SDFaces",4,faces)
        slots = 1 if local else len(matrices)
        packets = (count+11)//12
        codes = np.array([[i,j%256,j//256] for i in range(slots) for j in range(packets)], "f4")
        np.random.default_rng(713).shuffle(codes)
        vb = ctx.buffer(codes)
        vao = ctx.vertex_array(prog,[(vb,"3f","input_code")])
        target.use()
        target.clear()
        counters.clear()
        query = ctx.query(primitives=True)
        with query:
            vao.render(mode=gl.POINTS, instances=2*len(models))
        ctx.memory_barrier(gl.BUFFER_UPDATE_BARRIER_BIT)
        stats = dict(zip(COUNTERS,np.frombuffer(counters.read(),"u4").tolist()))
        actual = np.frombuffer(layers.read(),"u1").reshape(2,-1,4)
        src = ctx.buffer(source)
        direct = ctx.vertex_array(ref,[(src,"3f 2f","xyz","st")])
        ref_target.use()
        for eye, indices in enumerate(visible):
            ref_target.clear()
            ref["vp"].write(vp[eye].T.astype("f4").tobytes())
            for i in indices:
                ref["model"].write(matrices[i].T.astype("f4").tobytes())
                ref["tint"] = colors[i]
                direct.render(mode=gl.TRIANGLES)
            expected = np.frombuffer(ref_target.read(components=4),"u1").reshape(-1,4)
            if lit=="spec":
                if np.any(actual[eye,:,3]!=expected[:,3]):
                    raise AssertionError(("specular coverage",tag,eye))
                if not pair:
                    spec_reference[tag,eye]=actual[eye].copy()
                expected=spec_reference[tag,eye]
                if tag=="both" and not expected[:,:3].any():
                    raise AssertionError("blank specular reference")
            errors = int(np.any(actual[eye] != expected,axis=1).sum())
            if errors or (indices and not expected.any()):
                raise AssertionError((tag, local, solid, pair, eye, errors, stats))
        triangles = [len(v)*(count-omitted) for v in visible]
        groups = len(set(visible[0])|set(visible[1])) if pair else sum(map(len,visible))
        wanted = dict(left_vertices=3*triangles[0], right_vertices=3*triangles[1],
                      active_packets=groups*(packets-(omitted+11)//12), face_fetches=groups*(count-omitted)*(6 if lit else 3 if solid else 4))
        if query.primitives != sum(triangles) or any(stats[k]!=v for k,v in wanted.items()):
            raise AssertionError((tag, local, solid, pair, query.primitives, stats, wanted))
        results[tag] = dict(**stats, triangles=query.primitives,
                            pixels_per_eye=[int(np.count_nonzero(x[:,3])) for x in actual])
        for obj in temporary+[vao,vb,direct,src,faces]:
            obj.release()
    for name, matrices, visible, kwargs in (fixture.cases() if fixture else cases()):
        draw(name, matrices, visible, **kwargs)
    for obj in [*buffers.values(), *extras, prog]:
        obj.release()
    return results

def main():
    ctx = gl.create_standalone_context(backend="egl",require=430)
    ctx.enable(gl.CULL_FACE)
    resources = prepare(ctx)
    records = {}
    for local in (False, True):
        for solid in (False, True):
            case = ("local" if local else "table") + ("_solid" if solid else "_texture")
            for pair in [False,True]:
                records[case+("_pair" if pair else "_separate")] = run(
                    ctx, resources, local, solid, pair)
    lit_records = {}
    for local in (False, True):
        spec_reference={}
        for pair,lighting,suffix in [(True,True,"pixel"),("diffuse",True,"vertex"),
                                     (False,"spec","specular_reference"),(True,"spec","specular")]:
            case = ("local_solid_" if local else "table_texture_") + suffix
            lit_records[case] = run(ctx, resources, local, local, pair, lighting,spec_reference)
    draws = sum(len(data) for data in [*records.values(),*lit_records.values()])
    comparisons = draws-sum(len(data) for k,data in lit_records.items() if k.endswith("_reference"))
    sums = {mode: {key: sum(row[key] for k, data in records.items() if k.endswith(mode)
                            for row in data.values()) for key in COUNTERS+["triangles"]}
            for mode in ["pair","separate"]}
    print(json.dumps(dict(status="pass", renderer=ctx.info["GL_RENDERER"],
                          scope="HLSL translated to software GL with logical fetch counters. No timing or Unity run.",
                          shader_sha256=hashlib.sha256(SOURCE.read_bytes()).hexdigest(),
                          linked_programs=len(records)+len(lit_records), compiled_stages=3*(len(records)+len(lit_records)),
                          stereo_draws=draws, stereo_comparisons=comparisons, compared_pixels=comparisons*2*SIZE**2,
                          mismatched_pixels=0, unlit_totals=sums, unlit_cases=records, lit_fog_pair=lit_records), indent=2))
    ctx.release()

if __name__=="__main__":
    main()
