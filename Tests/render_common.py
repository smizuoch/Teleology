"""Shader translation and buffers shared by the EGL rendering tests."""
import json
from pathlib import Path
import re
import subprocess
import tempfile

import moderngl as gl
import numpy as np

SHADERS = Path("Assets/Teleology/Shaders")
ATLAS = Path("Tests/hiz.atlas")
STAGES = {"vert": "vertex", "geom": "geometry", "frag": "fragment"}

def shader_source(path, index=0):
    return path.read_text(encoding="utf-8-sig").split("CGPROGRAM")[index+1].split("ENDCG")[0]

def compile_stage(src, stage, includes, target, keywords=(), *, folder=SHADERS, entry=None):
    spv = str(src)+".spv"
    result = subprocess.run([
        "glslangValidator", "-D", "--hlsl-dx9-compatible", "--auto-map-bindings",
        "--auto-map-locations", "-V", "-S", stage, "-e", entry or stage,
        "-I"+str(includes), "-I"+str(folder), "-DUNITY_VERSION=600000", "-DSHADER_API_D3D11",
        "-DUNITY_COMPILER_HLSL", "-DSHADER_TARGET="+str(target),
        "-DSHADER_STAGE_"+STAGES[stage].upper(), *("-D"+key for key in keywords),
        str(src), "-o", spv], text=True, capture_output=True)
    if result.returncode:
        raise RuntimeError(result.stdout+result.stderr)
    return spv

def glsl(spv):
    return subprocess.check_output(["spirv-cross", spv, "--version", "430"], text=True)

def reflection(spv):
    return json.loads(subprocess.check_output(["spirv-cross", spv, "--reflect"]))

def image_pass(ctx, includes, shader, index=0, live=False):
    with tempfile.TemporaryDirectory(dir=".") as folder:
        src = Path(folder)/"input.hlsl"
        src.write_text(shader_source(SHADERS/(shader+".shader"), index))
        keywords = ["SD_LIVE"] if live else []
        vertex = glsl(compile_stage(src, "vert", includes, 45, keywords, entry="vert_img"))
        fragment = glsl(compile_stage(src, "frag", includes, 45, keywords))
    return ctx.program(vertex_shader=vertex, fragment_shader=fragment)

def bind_fields(code, desc, globals_name, bindings, fields):
    # DX11 gives each shader stage a separate set of global variables.
    for block in desc.get("ubos", []):
        name = block["name"].replace("$", "_")
        if name == "_Global" and globals_name != name:
            name = globals_name
            code = code.replace("uniform _Global", "uniform "+name)
        slot = bindings.setdefault(name, len(bindings))
        code = re.sub(r"binding = \d+, std140\) uniform "+name+r"\b",
                      f"binding = {slot}, std140) uniform {name}", code)
        for item in desc["types"][block["type"]]["members"]:
            fields.setdefault(item["name"], set()).add((name, item["offset"], item.get("array_stride", 0)))
    return code

def link_program(ctx, shaders, bindings, fields, *, uints=()):
    program = ctx.program(**shaders)
    buffers = {}
    for key, slot in bindings.items():
        if key in program:
            b = ctx.buffer(reserve=program[key].size)
            b.clear()
            b.bind_to_uniform_block(slot)
            buffers[key] = b

    def put(name, value, index=0):
        data = np.ascontiguousarray(value, "u4" if name in uints else "f4")
        for key, offset, stride in fields[name]:
            if key in buffers:
                buffers[key].write(data, offset+index*stride)
    return program, buffers, put

def depth_atlas(ctx, payload=None, clear_mip=None):
    if payload is None:
        payload = ATLAS.read_bytes()
    atlas = ctx.texture((256,128), 2, dtype="f4")
    atlas.build_mipmaps(0, 8)
    atlas.filter = (gl.NEAREST_MIPMAP_NEAREST, gl.NEAREST)
    pos = 0
    for level in range(9):
        size = (256>>level)*max(1,128>>level)*8
        if level <= 6:
            data = payload[pos:pos+size]
            pos += size
        else:
            data = bytes(size)
        atlas.write(bytes(size) if level == clear_mip else data, level=level)
    if pos != len(payload):
        raise ValueError("unexpected depth data")
    return atlas
