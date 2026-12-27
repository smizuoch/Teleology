"""Execute the IndirectLab compute and draw shaders via OpenGL 4.3 on EGL.

From archive root: python Tests/native_kernel.py /path/to/Unity6000/CGIncludes
Requires numpy, moderngl, glcontext, glslangValidator and spirv-cross.
Reads Cull.compute and Draw.shader from the package. Synthetic input replaces
the camera's linear-depth pass. This tests neither Unity's rendering backend
nor its editor integration, VRChat permissions or real-device performance.
"""
import hashlib
import json
from pathlib import Path
import struct
import subprocess
import sys
import tempfile

import moderngl as gl
import numpy as np

LAB = Path("Assets/Teleology/Editor/IndirectLab")
COUNT, FAR, NEAR = 4096, 16.0, 0.2

def compile_programs(ctx, includes):
    def stage(src, kind, entry, flags=()):
        spv = str(temp / f"{entry}.spv")
        proc = subprocess.run(["glslangValidator", "-D", "--auto-map-bindings",
                               "--auto-map-locations", "-V", "-S", kind, "-e", entry,
                               *flags, str(src), "-o", spv], capture_output=True, text=True)
        if proc.returncode:
            raise RuntimeError(proc.stdout + proc.stderr)
        return subprocess.check_output(["spirv-cross", spv, "--version", "430"], text=True)

    with tempfile.TemporaryDirectory() as folder:
        temp = Path(folder)
        cull = LAB / "Cull.compute"
        reduce = ctx.compute_shader(stage(cull, "comp", "Reduce"))
        classify = ctx.compute_shader(stage(cull, "comp", "Classify"))
        source = temp / "Draw.hlsl"
        source.write_text((LAB / "Draw.shader").read_text().split("CGPROGRAM")[1]
                          .split("ENDCG")[0])
        flags = ["--hlsl-dx9-compatible", "-I" + str(includes),
                 "-DUNITY_VERSION=600000", "-DSHADER_API_D3D11",
                 "-DUNITY_COMPILER_HLSL", "-DSHADER_TARGET=45"]
        vs = stage(source, "vert", "vert", flags + ["-DSHADER_STAGE_VERTEX"])
        fs = stage(source, "frag", "frag", flags + ["-DSHADER_STAGE_FRAGMENT"])
        fs = fs.replace("binding = 0, std140) uniform _Global",
                        "binding = 1, std140) uniform _Global")
        draw = ctx.program(vertex_shader=vs, fragment_shader=fs)
    return reduce, classify, draw

def setup(ctx, includes):
    reduce, classify, draw = compile_programs(ctx, includes)
    sampler = "SPIRV_Cross_Combined_{}SPIRV_Cross_DummySampler"
    reduce[sampler.format("InputDepth")] = 0
    levels = []
    for i in range(10):
        side = 512 >> i
        level = ctx.texture((side, side), components=1, dtype="f4")
        level.filter = (gl.NEAREST, gl.NEAREST)
        levels.append(level)
        classify[sampler.format("Level" + str(i))] = i

    transforms = ctx.buffer(reserve=COUNT * 48)
    visible = ctx.buffer(reserve=COUNT * 4)
    count = ctx.buffer(reserve=4)
    for prog in (classify, draw):
        transforms.bind_to_storage_buffer(prog["_Transforms"].binding)
        visible.bind_to_storage_buffer(prog["_Visible"].binding)
    count.bind_to_storage_buffer(classify["_Visible_count"].binding)
    args = ctx.buffer(np.array([6, 0, 0, 0, 0], dtype="u4"))

    # std140 offsets from the SPIRV-Cross translation with Unity 6000.0.67f1.
    scene = ctx.buffer(reserve=classify["_Global"].size)
    scene.bind_to_uniform_block(classify["_Global"].binding)
    frame = ctx.buffer(reserve=draw["UnityPerFrame"].size)
    frame.bind_to_uniform_block(draw["UnityPerFrame"].binding)
    material = ctx.buffer(reserve=draw["_Global"].size)
    material.bind_to_uniform_block(draw["_Global"].binding)
    material.clear()
    material.write(struct.pack("<8f", 1, 1, 0, 0, 1, 1, 1, 1), offset=48)
    white = ctx.texture((1, 1), 4, bytes([255] * 4))
    draw["_MainTex"] = 10
    white.use(10)

    target = ctx.simple_framebuffer((512, 512))
    target.use()
    ctx.enable(gl.CULL_FACE | gl.DEPTH_TEST)
    verts = np.array([[0, 1, 0, 0], [2, 1, 1, 0],
                      [2, 3, 1, 1], [0, 3, 0, 1]], dtype="f4")
    vbo = ctx.buffer(verts)
    ibo = ctx.buffer(np.array([0, 1, 2, 2, 3, 0], dtype="u4"))
    vao = ctx.vertex_array(draw, [(vbo, "2f 2f", "v_vertex", "v_texcoord")],
                           index_buffer=ibo, index_element_size=4)

    def render(rows, depth, use_depth, perspective, y_sign):
        # Camera looks along +Z. Read the matrices with HLSL column storage.
        vp = np.diag([1, 1, 1 / FAR, 1]).astype("f4")
        z, w = (1, 0) if perspective else (0, 1)
        vp[3] = [0, 0, z, w]
        planes = np.array([[1, 0, z, w], [-1, 0, z, w],
                           [0, 1, z, w], [0, -1, z, w],
                           [0, 0, 1, -NEAR], [0, 0, -1, FAR]], dtype="f4")
        planes /= np.linalg.norm(planes[:, :3], axis=1)[:, None]
        globals_data = (planes.tobytes() +
                        struct.pack("<12f", 1, 2, 0, 0, 1, 1, 0, 0, 0, 0, 1, 0) +
                        vp.T.tobytes() +
                        struct.pack("<3f2i", NEAR, FAR, y_sign, len(rows), int(use_depth)))
        scene.write(globals_data)
        frame.write(vp.T.tobytes(), offset=272)
        target.clear()
        transforms.write(rows)
        levels[0].write(depth)
        count.clear()

        for i in range(1, 10):
            levels[i - 1].use(0)
            levels[i].bind_to_image(1, read=False, write=True)
            groups = max(1, 512 >> (i + 3))
            reduce.run(groups, groups)
            ctx.memory_barrier(gl.SHADER_IMAGE_ACCESS_BARRIER_BIT | gl.TEXTURE_FETCH_BARRIER_BIT)
        for i, level in enumerate(levels):
            level.use(i)
        classify.run((len(rows) + 63) // 64)
        ctx.memory_barrier(gl.BUFFER_UPDATE_BARRIER_BIT | gl.SHADER_STORAGE_BARRIER_BIT)
        ctx.copy_buffer(args, count, size=4, write_offset=4)
        ctx.memory_barrier(gl.COMMAND_BARRIER_BIT | gl.SHADER_STORAGE_BARRIER_BIT)
        vao.render_indirect(args, mode=gl.TRIANGLES, count=1)

        ctx.memory_barrier(gl.BUFFER_UPDATE_BARRIER_BIT | gl.TEXTURE_UPDATE_BARRIER_BIT)
        command = struct.unpack("<5I", args.read())
        n = command[1]
        if n > len(rows) or command != (6, n, 0, 0, 0):
            raise AssertionError(command)
        ids = np.sort(np.frombuffer(visible.read(), "u4")[:n])
        pixels = np.frombuffer(target.read(components=4), "u1").reshape(512, 512, 4)
        for i in range(1, 10):
            size = 512 >> i
            tiled = depth.reshape(size, 1 << i, size, 1 << i)
            expected = tiled.max(axis=(1, 3))
            actual = np.frombuffer(levels[i].read(), "f4").reshape(size, size)
            np.testing.assert_array_equal(actual, expected, err_msg=f"level {i}")
        error = ctx.error
        if error != "GL_NO_ERROR":
            raise RuntimeError(error)
        return ids, pixels
    return render

def grid(depths, perspective):
    n = len(depths)
    tile = np.arange(n)
    cx = (tile % 64 * 8 + 4) / 256.0 - 1
    cy = (tile // 64 * 8 + 4) / 256.0 - 1
    w = depths if perspective else np.ones(n)
    rows = np.zeros((n, 3, 4), dtype="f4")
    rows[:, 0, 0] = rows[:, 1, 1] = w / 128
    rows[:, 2, 2] = 1
    rows[:, 0, 3] = (cx - 1 / 128) * w
    rows[:, 1, 3] = (cy - 2 / 128) * w
    rows[:, 2, 3] = depths
    return rows

def main():
    ctx = gl.create_standalone_context(require=430, backend="egl")
    render = setup(ctx, Path(sys.argv[1]))
    full = np.full((512, 512), 0.25, dtype="f4")
    clear = np.ones_like(full)
    hole = full.copy()
    hole[45, 66] = 1
    patch = clear.copy()
    patch[:128, :256] = 0.25
    rng = np.random.default_rng(817)
    mixed = rng.choice([0.125, 0.25, 0.625], size=(512, 512)).astype("f4")
    mixed[::61, ::34] = 1
    standard = np.full(COUNT, 8, dtype="f4")
    sparse = np.where(np.arange(COUNT) % 233 == 0, 2, 8).astype("f4")
    varying = rng.choice([2, 6, 12], size=4079).astype("f4")
    records = {}
    # name, synthetic linear depth, world depths, use Hi-Z, perspective, sign
    for name, depth, zs, active, perspective, sign in [
        ("empty", clear, standard, True, False, 1),
        ("disabled", full, standard, False, False, 1),
        ("hidden", full, standard, True, False, 1),
        ("single_hole", hole, standard, True, False, 1),
        ("sparse_front", full, sparse, True, False, 1),
        ("perspective", patch, standard, True, True, 1),
        ("flipped", patch, standard, True, True, -1),
        ("depth_bias", full, np.full(COUNT, 4.007, "f4"), True, False, 1),
        ("ragged", mixed, varying, True, True, 1),
    ]:
        rows = grid(zs, perspective)
        ids, pixels = render(rows, depth, active, perspective, sign)
        tile_max = depth[::sign].reshape(64, 8, 64, 8).max(axis=(1, 3))
        expected = tile_max.flatten()[:len(zs)] * FAR + 0.01 >= zs - 0.0005
        if not active:
            expected.fill(True)
        np.testing.assert_array_equal(ids, np.flatnonzero(expected), err_msg=name)
        ref = np.zeros((64, 64, 8, 8), dtype="u1")
        ref.reshape(-1, 8, 8)[ids, 2:6, 2:6] = 255
        ref = ref.transpose(0, 2, 1, 3).reshape(512, 512)
        np.testing.assert_array_equal(pixels, np.repeat(ref[:, :, None], 4, axis=2),
                                      err_msg=name)
        records[name] = dict(input=len(rows), visible=len(ids),
                             lit_pixels=int(np.count_nonzero(ref)))

    edges = grid(np.array([0.205, 8, 8, -1, 17, 8], "f4"), False)
    edges[:, 0, 3] = [-0.01, 0.997, 1.01, -0.04, 0.6, -0.4]
    edges[:, 1, 3] = 0.2
    ids, _ = render(edges, full, True, False, 1)
    np.testing.assert_array_equal(ids, [0, 1])
    records["boundary"] = dict(input=len(edges), visible_ids=ids.tolist())
    print(json.dumps(dict(
        status="pass", renderer=ctx.info["GL_RENDERER"],
        scope="Translated HLSL on EGL, synthetic source depth, no Unity or VRChat run.",
        sources={f: hashlib.sha256((LAB / f).read_bytes()).hexdigest()
                 for f in ["Cull.compute", "Draw.shader"]},
        pre_draw_readbacks=0, indexed_indirect_draws=len(records),
        reduction_levels_checked=9 * len(records),
        pixels_checked=(len(records)-1) * 512 * 512, mismatched_pixels=0,
        cases=records), indent=2))
    ctx.release()

if __name__ == "__main__":
    main()
