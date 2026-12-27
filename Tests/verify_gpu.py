"""Check the resident transform layout on an EGL OpenGL 3.3+ implementation.

Run with Python 3, numpy and moderngl (including glcontext) on a host with EGL.
This uses an equivalent GLSL vertex program, not Unity, VRChat or a speed test.
The last line on success is JSON. Any failed validation raises an exception.
"""
from itertools import product
import json

import moderngl as gl
import numpy as np

VERTEX = """#version 330 core
uniform sampler2D matrixTex;
uniform vec2 texel;
uniform vec3 center, extent;
in vec3 position;
in vec3 uvSlot;
out vec3 localPos;
out vec3 worldPos;
void main() {
    vec4 p = vec4(position, 1.0);
    float y = uvSlot.z + 0.5;
    localPos = vec3(
        dot(textureLod(matrixTex, vec2(0.5, y) * texel, 0.0), p),
        dot(textureLod(matrixTex, vec2(1.5, y) * texel, 0.0), p),
        dot(textureLod(matrixTex, vec2(2.5, y) * texel, 0.0), p));
    worldPos = localPos * extent + center;
    gl_Position = vec4(localPos, 1.0);
}
"""

def fixture(rng, n, distance):
    a, b = rng.uniform(-np.pi, np.pi, (2, n))
    sa, sb, ca, cb = np.sin(a), np.sin(b), np.cos(a), np.cos(b)
    rotation = np.array([[ca * cb, -sa, ca * sb],
                         [sa * cb, ca, sa * sb],
                         [-sb, np.zeros(n), cb]]).transpose(2, 0, 1)
    shear = np.tile(np.eye(3), (n, 1, 1))
    shear[:, [0, 0, 1], [1, 2, 2]] = rng.uniform(-0.7, 0.7, (n, 3))
    scale = 2 ** rng.uniform(-4, 2, (n, 1, 3))
    matrix = np.empty((n, 3, 4), dtype="f4")
    matrix[:, :, :3] = (rotation @ shear) * scale
    matrix[:, :, 3] = (rng.uniform(-4, 4, (n, 3)) +
                       rng.choice([-distance, distance], (1, 3)))

    corners = list(product((-1.0, 1.0), repeat=3))
    points = np.vstack([corners, rng.uniform(-1, 1, (8, 3))])
    points = (points * [0.25, 1.7, 0.5] + [0.17, 0.5, -0.35]).astype("f4")
    p4 = np.column_stack([points, np.ones(len(points))])
    reference = (p4 @ matrix.transpose(0, 2, 1)).reshape(-1, 3)
    lo, hi = reference.min(0), reference.max(0)
    center = ((lo + hi) * 0.5).astype("f4")
    extent = (np.maximum(hi - center, center - lo) * 1.00001).astype("f4")

    data = np.zeros((n, 4, 4), dtype="f4")
    data[:, :3, :] = matrix
    data[:, :3, 3] -= center
    data[:, :3, :] /= extent[None, :, None]
    attrs = np.empty((n, len(points), 6), dtype="f4")
    attrs[:, :, :3] = points
    attrs[:, :, 3:5] = rng.random((len(points), 2))
    attrs[:, :, 5] = np.arange(n)[:, None]
    perm = rng.permutation(len(reference))
    return data, attrs.reshape(-1, 6)[perm], center, extent, reference[perm]

def main():
    ctx = gl.create_standalone_context(require=330, backend="egl")
    fbo = ctx.simple_framebuffer((1, 1))
    fbo.use()  # EGL's default framebuffer may be incomplete.
    program = ctx.program(vertex_shader=VERTEX, varyings=["localPos", "worldPos"])
    program["matrixTex"] = 0
    seed = 701
    rng = np.random.default_rng(seed)
    counts = [1, 2, 3, 5, 7, 11, 13, 17, 23, 29, 31, 37, 41, 43, 47, 53,
              59, 61, 29] + [128] * 28
    tol = 2e-6
    max_local = max_world = max_bound = 0.0
    vertices = swaps = off_by_one = 0
    for i, n in enumerate(counts):
        distance = (0, 64, 1024, 8192)[i % 4]
        data, attrs, center, extent, reference = fixture(rng, n, distance)
        expected_local = (reference - center) / extent
        program["texel"] = (0.25, 1.0 / n)
        program["center"] = tuple(center)
        program["extent"] = tuple(extent)
        tex = ctx.texture((4, n), 4, dtype="f4")
        tex.filter = (gl.NEAREST, gl.NEAREST)
        tex.repeat_x = tex.repeat_y = False
        tex.use(location=0)
        vbo = ctx.buffer(attrs)
        out = ctx.buffer(reserve=attrs.nbytes)
        vao = ctx.vertex_array(program, [(vbo, "3f 3f", "position", "uvSlot")])

        def run(rows):
            tex.write(np.ascontiguousarray(rows))
            vao.transform(out, gl.POINTS, len(attrs))
            result = np.frombuffer(out.read(), dtype="f4").reshape(-1, 6)
            error = ctx.error
            if error != "GL_NO_ERROR" or not np.isfinite(result).all():
                raise RuntimeError((i, error, "invalid transform feedback"))
            return result[:, :3], result[:, 3:]

        local, world = run(data)
        err_local = np.abs(local - expected_local)
        err_world = np.abs(world - reference)
        budget = tol * extent + 2 * np.finfo("f4").eps * (np.abs(center) + extent)
        if (err_local > tol).any() or (err_world > budget).any():
            raise AssertionError((i, n, err_local.max(), err_world.max()))
        if np.abs(local).max() > 1.0:
            raise AssertionError((i, "vertex outside normalized bounds"))
        vertices += len(attrs)
        max_bound = max(max_bound, float(np.abs(local).max()))
        max_local = max(max_local, float(err_local.max()))
        max_world = max(max_world, float(err_world.max()))

        swapped, _ = run(data[:, [1, 0, 2, 3], :])
        swaps += int(np.max(np.abs(swapped - expected_local)) > tol)
        if n > 1:
            shifted, _ = run(np.roll(data, 1, axis=0))
            off_by_one += int(np.max(np.abs(shifted - expected_local)) > tol)
        for obj in (vao, vbo, out, tex):
            obj.release()

    if swaps != len(counts) or off_by_one != sum(n > 1 for n in counts):
        raise AssertionError("negative control passed unexpectedly")
    print(json.dumps(dict(
        status="pass", renderer=ctx.info["GL_RENDERER"], seed=seed,
        test="GLSL equivalent, RGBA32F, point sampling, transform feedback",
        chunks=len(counts), instances=sum(counts), vertices=vertices,
        max_abs_local_error=max_local, max_abs_world_error=max_world,
        max_abs_local_position=max_bound, local_tolerance=tol,
        row_swap_detected=swaps, slot_shift_detected=off_by_one)))
    ctx.release()

if __name__ == "__main__":
    main()
