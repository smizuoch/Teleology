"""python Tests/Visibility13.py /path/to/Unity/CGIncludes
Uses render_pair's layered EGL target, direct triangle reference and counters.
No Unity, VRChat or hardware timing. See SDVisibilityCoreTests for C# atlas tests.
"""
import json
from pathlib import Path
import sys
import tempfile

import moderngl as gl
import numpy as np
import render_pair as pair
from render_common import (ATLAS, SHADERS, STAGES, bind_fields, compile_stage, glsl,
                           link_program, reflection, shader_source)


def grid(ctx, mask):
    tex = ctx.texture((512, 256), 2, dtype="f4")
    tex.build_mipmaps(0, 9)
    tex.filter = (gl.NEAREST_MIPMAP_NEAREST, gl.NEAREST)
    data = np.frombuffer(ATLAS.read_bytes(), "f4")
    for level in range(10):
        w, h = 256 >> level, 128 >> level
        image = np.zeros((max(1, 256 >> level), 512 >> level, 2), "f4")
        if level <= 6:
            plane = data[:w*h*2].reshape(h,w,2)
            data = data[w*h*2:]
            for i in range(4):
                if mask & (1<<i):
                    y, x = (i//2)*h, (i%2)*w
                    image[y:y+h, x:x+w] = plane
        tex.write(image, level=level)
    return tex


class Fixture:
    def __init__(self, kind, packets):
        self.grid = "GRID" in kind
        self.packets = packets
        self.features = [kind]+(["SD_PACKET_BOUNDS"] if packets else [])

    def cases(self):
        both, none = [(0,), (0,)], [(), ()]
        yield "visible", [pair.model()], both, {}
        yield "spread", [pair.model()], both, dict(count=24)
        yield "tail", [pair.model()], both, dict(count=769)
        yield "bad_tag", [pair.model()], both, dict(count=24)
        yield "bad_size", [pair.model()], both, dict(count=24)
        yield "wall", [pair.model(z=-8)], none, dict(wall=True)
        yield "mirror", [pair.model(z=-8)], both, dict(wall=True,probe=True,mirror=True)
        for tag in ["face","camera","ortho","oblique","near"]:
            yield tag, [pair.model(z=-8)], both, dict(probe=True,wall=True)
        tilted = pair.model()
        tilted[:3,:3] = [[1.2,.35,0],[.25,.75,0],[.2,.25,.35]]
        yield "sheared", [tilted], both, dict(count=24)
        stretched = pair.model(z=-8)
        stretched[:3,:3] = np.diag([5,.7,.4])
        yield "nonuniform_partial", [stretched], both, dict(wall=True)
        yield "probe", [pair.model(z=-8)], none, dict(probe=True)
        yield "outside", [pair.model(z=-8)], both, dict(probe=True,eyes=(.51,.53))
        yield "boundary", [pair.model(z=-8)], [(0,),()], dict(probe=True,eyes=(-.5,.49))
        if self.grid:
            for i in range(4):
                yield "slot"+str(i), [pair.model(z=-8)], none, dict(probe=True)
            for suffix, visible in [("left",[(),(0,)]), ("right",[(0,),()])]:
                yield suffix, [pair.model(z=-8)], visible, dict(probe=True,eyes=(-.0001,.0001))
            for name in ("hole", "wrong_atlas", "bad_mip"):
                yield name, [pair.model(z=-8)], both, dict(probe=True)

    def setup(self, ctx, source, tag, bind, put, temporary):
        put("_ProjectionParams", [1,4.1 if tag=="near" else .1,100,0])
        put("unity_OrthoParams", [0,0,0,int(tag=="ortho")])
        put("_VRChatFaceMirrorMode", int(tag=="face"))
        put("_VRChatCameraMode", int(tag=="camera"))
        if tag=="oblique":
            oblique = pair.PROJ.copy()
            oblique[2,0] = .01
            for eye in range(2):
                put("unity_StereoMatrixP",oblique.T,eye)
        if self.grid:
            mask = 1
            centers = [[0,0,0,0] for _ in range(4)]
            if tag.startswith("slot"):
                i = int(tag[-1])
                centers[0] = [8,0,0,.5]
                centers[i] = [0,0,0,.5]
                mask = 1<<i
            elif tag in ("left","right"):
                centers[:2] = [[-.02,0,0,.1],[.02,0,0,.1]]
                mask = 1 if tag=="left" else 2
            elif tag == "hole":
                mask = 0
            if centers[0][3]:
                put("_SDHEye", centers[0])
            for i in range(1,4):
                put("_SDHEye"+str(i), centers[i])
            put("_SDHV", [0,1,0,5 if tag=="bad_mip" else 6])
            atlas = pair.depth_atlas(ctx) if tag=="wrong_atlas" else grid(ctx, mask)
            temporary.append(atlas)
            bind("_SDHDepth",2,atlas)
        count = len(source)
        omitted = 0
        if tag in ("spread","tail","bad_tag","bad_size"):
            source[-(count%12 or 12):,:,0] += 20
            put("_SDHalf",[21,.5,.01,0])
            if self.packets and tag in ("spread","tail"):
                omitted = count%12 or 12
        if self.packets:
            n = (count+11)//12
            w,h = min(n,64), (n+63)//64
            bounds = np.zeros((w*h,2,4),"f4")
            for i in range(n):
                points = source[i*12:i*12+12,:,:3].reshape(-1,3)
                lo,hi = points.min(axis=0),points.max(axis=0)
                bounds[i,0,:3] = (lo+hi)*.5
                bounds[i,1,:3] = (hi-lo)*.5+.0001
                bounds[i,:,3] = [i+1,count if tag!="bad_tag" else 0]
            if tag=="bad_size":
                tex = ctx.texture((1,1),4,dtype="f4")
            else:
                tex = ctx.texture((w*2,h),4,bounds,dtype="f4")
            temporary.append(tex)
            bind("_SDPackets",9,tex)
        return omitted


def compile_variants(folder):
    stages = 0
    for file in SHADERS.glob("*.shader"):
        if "SD_HIZ_GRID" not in file.read_text():
            continue
        assert "ShadowCaster" not in file.read_text() and "Fallback Off" in file.read_text()
        src = folder/"test.hlsl"
        src.write_text(shader_source(file))
        expansion = file.stem=="Expansion"
        geometry = "#pragma geometry" in src.read_text()
        for kind in ["SD_HIZ_FIXED","SD_HIZ_GRID","SD_HIZ_GRID_FIXED"]:
            for stereo in [False,True]:
                features = [kind,"SD_WALL","SD_MANY","INSTANCING_ON"]
                if stereo:
                    features.append("STEREO_INSTANCING_ON")
                if expansion:
                    features.extend(["SD_LV","SD_PAIR_EXACT","SD_PACKET_BOUNDS"])
                if file.stem.startswith("Particle"):
                    features.extend(["SD_PARTICLE_IDS","SNOW_USE_LIGHTVOLUMES"])
                for stage in STAGES:
                    if stage!="geom" or geometry:
                        compile_stage(src,stage,sys.argv[1],50 if geometry else 35,features)
                        stages += 1
    assert stages==102, stages
    return stages


def coverage(ctx,folder):
    src = folder/"id.hlsl"
    src.write_text(shader_source(SHADERS.parent/"Editor"/"SDCoverage.shader"))
    shaders, bindings, fields = {}, {}, {}
    for stage in ("vert","frag"):
        out = compile_stage(src,stage,sys.argv[1],35)
        shaders[STAGES[stage]+"_shader"] = bind_fields(glsl(out),reflection(out),"_Global",bindings,fields)
    program,buffers,put = link_program(ctx,shaders,bindings,fields)
    depth = ctx.depth_renderbuffer((64,64))
    tex = ctx.texture((64,64),1,dtype="f4")
    target = ctx.framebuffer([tex],depth)
    target.use()
    target.clear()
    ctx.enable(gl.DEPTH_TEST)
    data = np.array([[-1,-1,0,1],[3,-1,0,1],[-1,3,0,1]],"f4")
    vb = ctx.buffer(data)
    name, = [n for n in program if isinstance(program[n],gl.Attribute)]
    vao = ctx.vertex_array(program,[(vb,"4f",name)])
    for number, z in [(32768,0),(1,.1),(42,-.2)]:
        put("_SDCoverageMVP",pair.model(z=z).T)
        put("_SDCoverageId",number)
        vao.render()
        assert np.all(np.frombuffer(tex.read(),"f4")== (32768 if z>=0 else number))
    ctx.disable(gl.DEPTH_TEST)
    for obj in [target,tex,depth,vao,vb,program,*buffers.values()]:
        obj.release()


def main():
    ctx = gl.create_standalone_context(backend="egl",require=430)
    with tempfile.TemporaryDirectory() as tmp:
        coverage(ctx,Path(tmp))
        variants = compile_variants(Path(tmp))
    ctx.enable(gl.CULL_FACE)
    resources = pair.prepare(ctx)
    report = {}
    drawings = 0
    for kind in ["SD_HIZ","SD_HIZ_FIXED","SD_HIZ_GRID","SD_HIZ_GRID_FIXED"]:
        for paired in (False,True):
            for packets in (False,True):
                fixture = Fixture(kind,packets)
                data = pair.run(ctx,resources,False,False,paired,fixture=fixture)
                drawings += len(data)
                report[kind+("_paired" if paired else "_single")+("_packet" if packets else "_whole")] = {
                    k:data[k]["triangles"] for k in ("spread","tail","bad_tag","bad_size")}
    print(json.dumps(dict(renderer=ctx.info["GL_RENDERER"],translated_stages=variants+2+3*len(report),
                          coverage_depth_draws=3,stereo_draws=drawings,compared_pixels=drawings*2*pair.SIZE**2,
                          mismatches=0,emitted_triangles=report),indent=2))


if __name__=="__main__":
    main()
