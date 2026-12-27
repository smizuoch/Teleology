"""Render SDMeshFixture output via Python 3 + numpy + moderngl + EGL.
Run with the generated .bin path as the only argument. No Unity dependency.
"""
import json
import math
import sys

import moderngl as gl
import numpy as np


def read_mesh(f):
    n, m = np.fromfile(f, dtype="<i4", count=2)
    v = np.fromfile(f, dtype="<f4", count=n*6).reshape(n, 6)
    i = np.fromfile(f, dtype="<i4", count=m)
    assert i.size == m and 0 <= i.min() and i.max() < n and m % 3 == 0
    return v, i


with open(sys.argv[1], "rb") as f:
    move, weight, extent = np.fromfile(f, dtype="<f8", count=3)
    meshes = [read_mesh(f) for _ in range(3)]
    assert not f.read(1)
assert meshes[0][0][meshes[0][1]].tobytes() == meshes[1][0][meshes[1][1]].tobytes()
ctx = gl.create_standalone_context(backend="egl", require=330)
prg = ctx.program(vertex_shader="""#version 330
in vec3 p,n;
out vec3 norm;
uniform mat3 rotation;
uniform float scale;
void main() {
    vec3 q = rotation*p;
    gl_Position = vec4(q.xy*scale, -q.z*.3, 1.);
    norm = rotation*n;
}""", fragment_shader="""#version 330
in vec3 norm;
out vec4 frag;
void main() {
    vec3 N=normalize(norm);
    vec3 L=normalize(vec3(.65,.2,1.0));
    vec3 H=normalize(L+vec3(0.,0.,1.));
    vec3 base=vec3(.5,.62,.84) * max(.05,dot(N,L));
    frag=vec4(base + vec3(pow(max(0.,dot(N,H)),128.)),1.);
}""")
vaos = [ctx.vertex_array(prg, [(ctx.buffer(v), "3f 3f", "p", "n")],
                        ctx.buffer(i), index_element_size=4) for v, i in meshes]
N = 256
frame = ctx.framebuffer([ctx.texture((N, N), 4, dtype="f4")], ctx.depth_texture((N, N)))
frame.use()
ctx.enable(gl.CULL_FACE | gl.DEPTH_TEST)


def render(k, projected_pixels):
    frame.clear()
    prg["scale"].value = 2 * projected_pixels / (N * extent)
    vaos[k].render()
    return (frame.read(components=4, dtype="f4"), frame.depth_attachment.read())


views = 12
px = math.floor(2160 * min(.25, .6 / (2160 * 1.25 * move)))
coverage = 0
changed = 0
union = 0
peak = 0.
for k in range(views):
    a, b = k*math.pi/13, k*math.pi/7
    c, s = math.cos(a), math.sin(a)
    ca, sa = math.cos(b), math.sin(b)
    rotation = np.array([[ca, -sa, 0], [c*sa, c*ca, -s], [s*sa, s*ca, c]])
    prg["rotation"].write(rotation.T.astype("f4").tobytes())
    for projected_pixels in (220, px):
        color, depth = render(0, projected_pixels)
        assert (color, depth) == render(1, projected_pixels)
        assert np.frombuffer(color, dtype="f4").reshape(-1, 4)[:, 3].sum() > 0
    src = np.frombuffer(color, dtype="f4").reshape(-1, 4)
    lod = np.frombuffer(render(2, px)[0], dtype="f4").reshape(-1, 4)
    union += int(np.count_nonzero((src[:, 3] + lod[:, 3]) > 0))
    coverage += int(np.count_nonzero(src[:, 3] != lod[:, 3]))
    changed += int(np.count_nonzero(np.any(src != lod, axis=1)))
    peak = max(peak, float(np.abs(src[:, :3] - lod[:, :3]).max()))

print(json.dumps(dict(renderer=ctx.info["GL_RENDERER"], test="Synthetic grooved torus, orthographic, custom GLSL, float32 RGBA and depth readback, no MSAA",
                     views=views, tested_heights_px=[220, px], triangles_original_exact_far=[len(i)//3 for v,i in meshes],
                     exact_color_depth_byte_identical=True, far_approximate=dict(normal_weight=weight,
                     max_normalized_movement=move, tested_height_px=px, foreground_union_px=union,
                     changed_px=changed, coverage_changed_px=coverage, peak_abs_rgb=peak)), indent=2))
