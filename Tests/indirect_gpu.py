"""Reference compute culling + indexed indirect draw, OpenGL 4.3, no Unity APIs.

Run: python Tests/indirect_gpu.py
Needs numpy, moderngl, glcontext and EGL (Mesa llvmpipe is sufficient).
Each compacted source ID draws a two-by-two pixel diagnostic tile. A perfect
tile map checks exactly which instances made it through, even when objects
overlap in world space. The reference tests six planes against all eight AABB
corners in camera coordinates, independently of the compute shader.

This is an OpenGL experiment, NOT a Unity or VRChat integration or benchmark.
"""
from itertools import product
import json

import moderngl as gl
import numpy as np

# An OpenGL indexed indirect command is 20 bytes. Separate reset and culling
# dispatches avoid racing an attempted in-kernel reset across workgroups.
COMMAND = """
layout(std430, binding = 0) buffer DrawElementsIndirectCommand {
    uint indexCount;
    uint instanceCount;
    uint firstIndex;
    uint baseVertex;  // zero, same bits as signed zero
    uint baseInstance;
};
"""

RESET = "#version 430 core\n" + COMMAND + """
layout(local_size_x = 1) in;
void main() {
    indexCount = 6u;
    instanceCount = 0u;
    firstIndex = 0u;
    baseVertex = 0u;
    baseInstance = 0u;
}
"""

CULL = "#version 430 core\n" + COMMAND + """
layout(local_size_x = 64) in;
layout(std430, binding = 1) writeonly buffer Compact { uint visible[]; };
struct Box { vec4 center; vec4 extent; };
layout(std430, binding = 2) readonly buffer Objects { Box boxes[]; };
uniform vec4 planes[6];  // inward normal and signed constant
uniform uint objectCount;
void main() {
    uint id = gl_GlobalInvocationID.x;
    if (id >= objectCount) return;
    Box b = boxes[id];
    for (int i = 0; i < 6; ++i) {
        vec4 plane = planes[i];
        float support = dot(abs(plane.xyz), b.extent.xyz);
        if (dot(plane.xyz, b.center.xyz) + plane.w + support < 0.0) return;
    }
    visible[atomicAdd(instanceCount, 1u)] = id;
}
"""

VERTEX = """#version 430 core
layout(std430, binding = 1) readonly buffer Compact { uint visible[]; };
in vec2 corner;
flat out uint objectTag;
void main() {
    uint id = visible[gl_InstanceID];
    vec2 tile = vec2(id % 64u, id / 64u);
    gl_Position = vec4((tile + corner) / 32.0 - 1.0, 0, 1);
    objectTag = id + 1u; // reserve zero for the background
}
"""

FRAGMENT = """#version 430 core
flat in uint objectTag;
layout(location = 0) out uint tag;
void main() { tag = objectTag; }
"""

def camera(origin, yaw, slope_x, slope_y, near, far):
    """Perspective view in a coordinate system looking toward positive z."""
    yaw = np.deg2rad(yaw)
    c, s = np.cos(yaw), np.sin(yaw)
    basis = np.array([[c, 0, -s], [0, 1, 0], [s, 0, c]])
    return np.asarray(origin), basis, slope_x, slope_y, near, far

def world_planes(view):
    eye, basis, sx, sy, near, far = view
    normals = np.array([[1, 0, sx], [-1, 0, sx],
                        [0, 1, sy], [0, -1, sy],
                        [0, 0, 1], [0, 0, -1]]) @ basis
    d = np.array([0, 0, 0, 0, -near, far]) - normals @ eye
    planes = np.column_stack([normals, d])
    return (planes / np.linalg.norm(normals, axis=1)[:, None]).astype("f4")

def reference(boxes, view):
    """An AABB survives if each half-space contains at least one corner."""
    eye, basis, sx, sy, near, far = view
    signs = np.array(list(product((-1.0, 1.0), repeat=3)))
    corners = boxes[:, 0:1, :3] + signs * boxes[:, 1:2, :3]
    x, y, z = np.moveaxis((corners - eye) @ basis.T, -1, 0)
    tests = [x >= -sx * z, x <= sx * z, y >= -sy * z, y <= sy * z,
             z >= near, z <= far]
    return np.flatnonzero(np.all([test.any(axis=1) for test in tests], axis=0))

def main():
    ctx = gl.create_standalone_context(require=430, backend="egl")
    reset, cull = ctx.compute_shader(RESET), ctx.compute_shader(CULL)
    draw = ctx.program(vertex_shader=VERTEX, fragment_shader=FRAGMENT)
    target = ctx.texture((128, 128), components=1, dtype="u4")
    fbo = ctx.framebuffer(color_attachments=[target])
    fbo.use()
    corners = ctx.buffer(np.array([[0, 0], [1, 0], [1, 1], [0, 1]], dtype="f4"))
    indices = ctx.buffer(np.array([0, 1, 2, 2, 3, 0], dtype="u4"))
    vao = ctx.vertex_array(draw, [(corners, "2f", "corner")],
                           index_buffer=indices, index_element_size=4)

    capacity = 4096
    rng = np.random.default_rng(704)
    boxes = np.zeros((capacity, 2, 4), dtype="f4")
    boxes[:, 0, :3] = rng.uniform(-32, 32, (capacity, 3))
    boxes[:, 1, :3] = rng.uniform(0.05, 1.3, (capacity, 3))
    boxes[:3, 0, :3] = [[0, 0, 0.75], [0, 0, 0.74], [0, 0, 0.76]]
    boxes[:3, 1, :3] = 0.25
    source = ctx.buffer(boxes)
    compact = ctx.buffer(reserve=capacity * 4)
    command = ctx.buffer(reserve=20)
    command.bind_to_storage_buffer(0)
    compact.bind_to_storage_buffer(1)
    source.bind_to_storage_buffer(2)
    all_view = camera([0, 0, -100], 0, 1, 1, 1, 200)
    left_view = camera([-35, -3, -12], 71, 0.4, 0.3, 1, 60)
    cases = [
        ("all", 4096, all_view),
        ("none", 4096, camera([0, 0, 100], 0, 1, 1, 1, 200)),
        ("sparse", 4096, camera([0, 0, -35], 0, 0.04, 0.025, 1, 65)),
        ("non_multiple", 4079, all_view),
        ("view_left", 4079, left_view),
        ("view_right", 4079, camera([35, 6, 10], -110, 0.4, 0.3, 1, 60)),
        ("view_left_again", 4079, left_view),
        ("near_tangent", 3, camera([0, 0, 0], 0, 1, 1, 1, 30)),
    ]
    seen = {}
    results = {}
    for name, count, view in cases:
        ids = reference(boxes[:count], view)
        expected = np.zeros(capacity, dtype="u4")
        expected[ids] = ids + 1
        expected = expected.reshape(64, 64).repeat(2, axis=0).repeat(2, axis=1)
        cull["planes"].write(world_planes(view))
        cull["objectCount"] = count
        fbo.clear()

        reset.run()
        ctx.memory_barrier(gl.SHADER_STORAGE_BARRIER_BIT)
        cull.run(group_x=(count + 63) // 64)
        ctx.memory_barrier(gl.SHADER_STORAGE_BARRIER_BIT | gl.COMMAND_BARRIER_BIT)
        vao.render_indirect(command, mode=gl.TRIANGLES, count=1)

        ctx.memory_barrier(gl.BUFFER_UPDATE_BARRIER_BIT)
        pixels = np.frombuffer(target.read(), dtype="u4").reshape(128, 128)
        args = np.frombuffer(command.read(), dtype="u4")
        visible = np.frombuffer(compact.read(), dtype="u4")[:args[1]]
        error = ctx.error
        if error != "GL_NO_ERROR":
            raise RuntimeError((name, error))
        np.testing.assert_array_equal(args, [6, len(ids), 0, 0, 0], err_msg=name)
        np.testing.assert_array_equal(np.sort(visible), ids, err_msg=name)
        np.testing.assert_array_equal(pixels, expected, err_msg=name)
        seen[name] = ids
        results[name] = dict(input=count, visible=int(args[1]),
                             drawn_pixels=int(np.count_nonzero(pixels)))

    if (len(seen["all"]) != capacity or len(seen["none"]) != 0 or
            not 0 < len(seen["sparse"]) < capacity // 10 or
            len(seen["non_multiple"]) != 4079 or
            np.array_equal(seen["view_left"], seen["view_right"])):
        raise AssertionError("input coverage changed")
    np.testing.assert_array_equal(seen["view_left_again"], seen["view_left"])
    np.testing.assert_array_equal(seen["near_tangent"], [0, 2])
    print(json.dumps(dict(
        status="pass",
        scope="OpenGL reference only. No Unity or VRChat integration or timing.",
        renderer=ctx.info["GL_RENDERER"], version=ctx.info["GL_VERSION"],
        indexed_indirect_draws=len(cases), pre_draw_readbacks=0,
        pixels_checked=len(cases) * 128 ** 2, mismatched_pixels=0,
        cases=results), indent=2))
    ctx.release()

if __name__ == "__main__":
    main()
