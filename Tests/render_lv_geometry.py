"""Link actual Teleology lit stages and validate their interpolants on Mesa.

Run from archive root: python Tests/render_lv_geometry.py /path/to/CGIncludes
Same EGL Python packages and SPIR-V tools as render_vrclv.py. This translates
Unity HLSL. It does not launch Unity or VRChat or measure hardware performance.
"""
import hashlib
import json
from pathlib import Path
from render_common import STAGES, bind_fields, compile_stage, glsl, link_program, reflection, shader_source
import sys
import tempfile

import moderngl as gl
import numpy as np

sys.dont_write_bytecode = True
from render_vrclv import SHADERS, BASE, DIRECTION, GRADIENT, AMBIENT, atlas

SIZE = 128
VP = np.array([[2, 0, 0, 0], [0, 2, 0, 0], [0, 0, 0.25, 0], [0, 0, 0.4, 1]])
XYZ = np.array([[-0.185, -0.13, -0.042], [0.214, -0.153, 0.028],
                [0.009, 0.212, 0.069]])
UV = np.array([[0.13, 0.72], [0.35, 0.11], [0.98, 0.92]])
ST = np.array([0.63, 0.78, 0.0625, 0.12])
EYE = np.array([0, 0, 2])
METAL = 0.28
SMOOTH = 0.4
SLOT = 2
FACE = 72

def unit(v):
    return v / np.linalg.norm(v, axis=-1, keepdims=True)

NORMAL = unit(np.array([[0.13, -0.11, 0.9], [-0.47, 0.18, 0.91], [0.2, -0.55, 0.77]]))

def link(ctx, includes, shader, local, spec):
    codes, blocks, locations = {}, {}, {}
    keywords = ["SD_LV_SPECULAR" if spec else "SD_LV"]
    if local:
        keywords.append("SD_LOCAL")
    target = 50 if shader == "Expansion" else 45
    with tempfile.TemporaryDirectory() as folder:
        src = Path(folder) / "source.hlsl"
        src.write_text(shader_source(SHADERS / (shader+".shader")))
        for stage, name in STAGES.items():
            if stage == "geom" and shader != "Expansion":
                continue
            spv = compile_stage(src, stage, includes, target, keywords)
            code = bind_fields(glsl(spv), reflection(spv), stage+"Globals", blocks, locations)
            if stage == "geom":
                code = code.replace(") in uvec2 batch_range[", ") flat in uvec2 batch_range[")
            if stage == "frag":
                code = code.replace("void main()\n{", """
layout(location=1) out vec4 diagnosticPosition;
layout(location=2) out vec4 diagnosticNormal;
layout(location=3) out vec4 diagnosticUv;
void main() {
    diagnosticPosition = vec4(i_ws, 1.0);
    diagnosticNormal = vec4(i_normalWS, 1.0);
    diagnosticUv = vec4(i_uv, 0.0, 1.0);
""")
                if "diagnosticPosition" not in code:
                    raise ValueError("Unexpected SPIRV-Cross output")
            codes[name+"_shader"] = code
    program, buffers, put = link_program(ctx, codes, blocks, locations)
    return program, put, list(buffers.values()), len(codes)

def reference(matrix, spec):
    world = XYZ @ matrix[:3, :3].T + matrix[:3, 3]
    normals = unit(NORMAL @ np.linalg.inv(matrix[:3, :3]))
    projected = np.column_stack([world, np.ones(3)]) @ VP.T
    ndc = projected[:, :2]/projected[:, 3, None]
    grid = (np.arange(SIZE)+0.5)*2/SIZE - 1
    x, y = np.meshgrid(grid, grid)
    coords = np.stack([x, y, np.ones_like(x)], axis=2)
    bary = coords @ np.linalg.inv(np.column_stack([ndc, np.ones(3)]))
    inside = bary.min(axis=2) > 0.01
    outside = bary.min(axis=2) < -0.01
    if inside.sum() < 100 or np.abs(world).max() > 0.4:
        raise ValueError("fixture outside the linear region of the SH volume")
    weights = bary[inside]/projected[:, 3]
    weights /= weights.sum(axis=1, keepdims=True)
    ws = weights @ world
    n = weights @ normals
    normalized = unit(n)
    uv = (weights @ UV)*ST[:2] + ST[2:]
    l0 = AMBIENT + ws*GRADIENT
    diffuse = BASE*np.maximum(0, l0 + normalized @ DIRECTION)
    if spec:
        f0 = 0.04*(1-METAL)+BASE*METAL
        h = unit(unit(DIRECTION.sum(axis=1))+unit(EYE-ws))
        nh = np.clip((normalized*h).sum(axis=1, keepdims=True), 0, 1)
        a = (1-SMOOTH*0.9)**4
        gloss = 1.5*f0*l0*a/(np.pi * (1+(a-1)*nh**2)**2)
        diffuse = (1-METAL)*diffuse + gloss
    return inside, outside, [diffuse, ws, n, uv]

def run(ctx, fb, shader, local, spec, scenes):
    program, put, resources, stages = link(ctx, sys.argv[1], shader, local, spec)

    def bind(pattern, tex):
        name, = [k for k in program if pattern in k]
        unit_id = len(textures)
        program[name] = unit_id
        tex.use(unit_id)
        textures.append(tex)
        return tex

    textures = []
    bind("Combined_UdonLightVolumesampler", atlas(ctx))
    mask = bind("Combined_UdonClusterMask", ctx.texture((1, 1), 4, bytes(16), dtype="i4"))
    mask.filter = (gl.NEAREST, gl.NEAREST)
    for prefix in ["", "Shadow"]:
        bind("Combined_UdonPointLightVolume" + prefix + "Texturesampler",
             ctx.texture_array((1, 1, 6), 4, bytes(6*16), dtype="f4"))
    bind("_MainTex", ctx.texture((1, 1), 4, np.array([*BASE, 1], "f4"), dtype="f4"))
    put("_MainTex_ST", ST)
    put("unity_MatrixVP", VP.T)
    put("_UdonLightVolumeEnabled", 1)
    put("_UdonLightVolumeVersion", 3)
    put("_UdonLightVolumeCount", 1)
    put("_UdonLightVolumeInvWorldMatrix", np.eye(4))
    put("_UdonLightVolumeInvLocalEdgeSmooth", [10, 10, 10])
    put("_UdonLightVolumeColor", [1, 1, 1, 0])
    for i, scale in enumerate([1/12, 1/2, 1/2]):
        put("_UdonLightVolumeUvwScale", [(2*i+0.5)/12, 0.25, 0.25, scale], i)
    put("_SDStrength", 1)
    if spec:
        put("_WorldSpaceCameraPos", EYE)
        put("_SDMetallic", METAL)
        put("_SDSmoothness", SMOOTH)

    packed = shader == "Resident" or (shader == "Expansion" and not local)
    if packed:
        rows = bind("_Rows", ctx.texture((4, 3), 4, dtype="f4"))
        rows.filter = (gl.NEAREST, gl.NEAREST)
    if shader == "Expansion":
        payload = np.zeros((2, 64, 6, 4), "f4")
        payload[FACE//64, FACE%64, :3] = np.column_stack([XYZ, UV[:, 0]])
        payload[FACE//64, FACE%64, 3:] = np.column_stack([NORMAL, UV[:, 1]])
        bind("_SDFaces", ctx.texture((384, 2), 4, payload, dtype="f4"))
        put("_SDFaceCount", FACE+1)
        put("_SDCenter", [0, 0, 0, 0])
        put("_SDHalf", [0.25, 0.25, 0.1, 0])
        vbo = ctx.buffer(np.array([SLOT, FACE//12, 0], "f4"))
        vao = ctx.vertex_array(program, [(vbo, "3f", "input_code")])
        primitive = gl.POINTS
    else:
        verts = np.column_stack([XYZ, NORMAL, UV])
        fmt = "3f 3f 2f"
        if packed:
            verts = np.column_stack([verts, [SLOT]*3])
            fmt = "3f 3f 3f"
        vbo = ctx.buffer(verts.astype("f4"))
        vao = ctx.vertex_array(program, [(vbo, fmt, "input_vertex", "input_normal", "input_uvSlot")])
        primitive = gl.TRIANGLES

    errors = np.zeros(4)
    pixels = 0
    for parent, slot in scenes:
        combined = parent @ slot
        put("unity_ObjectToWorld", (parent if packed else combined).T)
        if packed:
            table = np.zeros((3, 4, 4), "f4")
            table[SLOT] = slot
            rows.write(table)
        fb.clear()
        vao.render(mode=primitive)
        inside, outside, answers = reference(combined, spec)
        for i, expected in enumerate(answers):
            raw = fb.read(components=4, dtype="f4", attachment=i)
            data = np.frombuffer(raw, "f4").reshape(SIZE, SIZE, 4)
            if not (data[inside, 3] == 1).all() or data[outside].any():
                raise AssertionError((shader, local, spec, i, "triangle coverage"))
            actual = data[inside, :expected.shape[1]]
            np.testing.assert_allclose(actual, expected, atol=3e-5, rtol=0,
                                       err_msg=f"{shader}, target {i}")
            errors[i] = max(errors[i], np.abs(actual-expected).max())
        pixels += int(inside.sum())
        status = ctx.error
        if status != "GL_NO_ERROR":
            raise RuntimeError(status)
    for resource in [vao, vbo, *textures, *resources, program]:
        resource.release()
    return pixels, errors, stages

def main():
    ctx = gl.create_standalone_context(backend="egl", require=430)
    fb = ctx.framebuffer([ctx.texture((SIZE, SIZE), 4, dtype="f4") for _ in range(4)])
    fb.use()
    ctx.enable(gl.CULL_FACE)
    scenes = [(np.eye(4), np.eye(4))]
    rng = np.random.default_rng(3201)
    for _ in range(12):
        pair = []
        for _ in range(2):
            a, b = rng.uniform(-0.32, 0.32, 2)
            xrot = np.array([[1, 0, 0], [0, np.cos(a), -np.sin(a)], [0, np.sin(a), np.cos(a)]])
            zrot = np.array([[np.cos(b), -np.sin(b), 0], [np.sin(b), np.cos(b), 0], [0, 0, 1]])
            stretch = np.diag(rng.uniform(0.67, 1.14, 3))
            stretch[[0, 0, 1], [1, 2, 2]] = rng.uniform(-0.24, 0.24, 3)
            mat = np.eye(4)
            mat[:3, :3] = zrot @ xrot @ stretch
            mat[:3, 3] = rng.uniform(-0.03, 0.03, 3)
            pair.append(mat)
        scenes.append(pair)

    cases = {}
    errors = np.zeros(4)
    stages = 0
    for shader, local in [("Resident", False), ("Moving", False),
                          ("Expansion", False), ("Expansion", True)]:
        for spec in [False, True]:
            name = shader + ("_Local" if local else "") + ("_Specular" if spec else "_Diffuse")
            n, err, compiled = run(ctx, fb, shader, local, spec, scenes)
            cases[name] = n
            stages += compiled
            errors = np.maximum(errors, err)
    names = ["Resident.shader", "Expansion.shader", "Moving.shader", "OpaqueUnlit.cginc", "SDNormals.cginc",
             "SDLight.cginc", "VRCLV/LightVolumes.cginc", "VRCLV/LightVolumesBuildConfig.cginc"]
    print(json.dumps(dict(
        status="pass", renderer=ctx.info["GL_RENDERER"], compiled_stages=stages,
        scope="Translated actual lit stages, additional debug outputs. Synthetic atlas, no Unity/VRChat.",
        sources={f: hashlib.sha256((SHADERS/f).read_bytes()).hexdigest() for f in names},
        linked_programs=len(cases), draws=len(cases)*len(scenes), interior_pixels=sum(cases.values()),
        case_pixels=cases, max_abs_error=dict(zip(["rgb", "world_position", "normal", "uv"], errors)),
        absolute_tolerance=3e-5), indent=2))
    ctx.release()

if __name__ == "__main__":
    main()
