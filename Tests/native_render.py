"""Compare separate and instanced VRChat/Mobile/MatCap Lit forward draws.

Run python Tests/native_render.py /path/to/CGIncludes /path/to/com.vrchat.base
from the archive root using the dependencies in particle_render.py.
The original SDK shader and Unity includes are read from those directories.
Draws and globals are submitted explicitly. No Unity batcher or VRChat client.
"""
import hashlib
import json
from pathlib import Path
import sys
import tempfile

import moderngl as gl
import numpy as np

from particle_render import compile_pass
from transparent_render import BASE, N, P, Surface

def geometry():
    def vertex(x, y):
        normal = np.array([.64*x, .76*y, 1.])
        return [x, y, .25*(1-x*x-y*y), 1., .5+x*.49, .5+y*.49,
                *(normal/np.linalg.norm(normal)), .7+.26*x, .75-.21*y, .63+.19*y, 1.]
    ring = [vertex(np.cos(t), np.sin(t)) for t in np.arange(8)*np.pi/4]
    return np.array([v for i in range(8) for v in (vertex(0,0), ring[i], ring[(i+1)%8])], "f4")

def objects(overlap):
    for i in range(6):
        a, b = -.41+.16*i, -.5+.23*i
        y = np.array([[np.cos(a),0,np.sin(a)], [0,1,0], [-np.sin(a),0,np.cos(a)]])
        z = np.array([[np.cos(b),-np.sin(b),0], [np.sin(b),np.cos(b),0], [0,0,1]])
        d = 2.9 + .32*i
        m = np.eye(4)
        m[:3,:3] = z @ y @ np.diag([.23, .29-.02*(i%3), .16+.02*i])*d
        m[:2,3] = np.array([.61*(i%3-1), .39*(2*(i//3)-1)])*d*(.45 if overlap else 1.)
        m[2,3] = -d
        # Per-object SH probes. MatCap Lit samples SH with (0,0,0,1).
        sh = np.zeros((7,4), "f4")
        sh[:3,3] = [.18+.08*i, .51-.05*i, .12+.06*(i%3)]
        # UnityShadowLibrary.cginc packs baked light visibility in SHC.w.
        sh[6,3] = 1.
        yield m, sh

class Draw:
    def __init__(self, target, shader, vertex, batch, probes):
        self.target, self.batch, self.probes = target, batch, probes
        flags = ["DIRECTIONAL", "UNITY_PASS_FORWARDBASE", "UNITY_PBS_USE_BRDF1"]
        if probes:
            flags.append("LIGHTPROBE_SH=1")
        spi = target.eyes == 2
        with tempfile.TemporaryDirectory() as folder:
            if batch:
                if probes:
                    flags.append("UNITY_INSTANCED_SH=1")
                if not spi:
                    flags.append("INSTANCING_ON")
            elif spi:
                # compile_pass enables both macros for SPI. Keep stereo active
                # but disable object instancing for the one-object reference.
                src = shader.read_text(encoding="utf-8-sig")
                shader = Path(folder)/shader.name
                shader.write_text(src.replace("CGPROGRAM", "CGPROGRAM\n#undef INSTANCING_ON\n", 1))
            self.program, self.blocks, self.put = compile_pass(target.ctx, shader, False, spi, False, flags)
        p = self.program
        self.vao = target.ctx.vertex_array(p, [(vertex, "4f 2f 3f 4f", "v_vertex", "v_uv", "v_normal", "v_color")])
        for unit, name in [(1,"_MainTex"), (2,"_MatCap")]:
            sampler, = (k for k in p if name in k)
            p[sampler] = unit
        for i, x in enumerate((-.032,.032) if spi else (0.,)):
            view = np.eye(4)
            view[0,3] = -x
            if spi:
                self.put("unity_StereoMatrixVP", (P @ view).T, i)
                self.put("unity_StereoWorldSpaceCameraPos", [x,0,0], i)
            else:
                self.put("unity_MatrixVP", (P @ view).T)
                self.put("_WorldSpaceCameraPos", [x,0,0])

    def render(self, scene, direct, st=(1.21,-1.13,.22,.36), wrong_inverse=False):
        t = self.target
        for key, block in self.blocks.items():
            block.bind_to_uniform_block(self.program[key].binding)
        self.put("_WorldSpaceLightPos0", [.6,.8,0,0] if direct else [0,0,0,0])
        self.put("_MainTex_ST", st)
        light = np.array([.34,.32,.45,1])
        self.put("_LightColor0", light)
        t.fbo.clear(*BASE, depth=0.)
        t.counters.clear()
        calls = 0
        for i, (m, sh) in enumerate(scene):
            inv = np.eye(4) if wrong_inverse else np.linalg.inv(m)
            if not self.batch or not self.probes:
                for key, value in zip(("Ar","Ag","Ab","Br","Bg","Bb","C"), sh):
                    self.put("unity_SH"+key, value)
            if self.batch:
                self.put("unity_Builtins0Array", np.vstack([m.T, inv.T]), i)
                if self.probes:
                    self.put("unity_Builtins2Array", sh, i)
            else:
                self.put("_LightColor0", light*sh[6,3])
                self.put("unity_ObjectToWorld", m.T)
                self.put("unity_WorldToObject", inv.T)
                self.vao.render(instances=t.eyes)
                calls += 1
        if self.batch:
            self.vao.render(instances=len(scene)*t.eyes)
            calls += 1
        rgba, depth = t.read()
        vs = int(np.frombuffer(t.counters.read(), "u4")[0])
        assert vs == len(scene)*t.eyes*24
        assert np.isfinite(rgba).all() and np.isfinite(depth).all()
        assert all(np.count_nonzero(d) > 700 for d in depth)
        assert np.ptp(rgba[depth>0,:3]) > .08
        return rgba, depth, calls

    def release(self):
        for obj in [self.vao, *self.blocks.values(), self.program]:
            obj.release()

def compare(ctx, shader, stereo, probes):
    surface = Surface(ctx, stereo)
    vertex = ctx.buffer(geometry())
    y, x = np.mgrid[0:19,0:17]
    matcap = np.stack([.15+.05*x, .18+.044*y, .28+.16*np.sin(x-y), np.ones_like(x)], -1)
    mc = ctx.texture((17,19), 4, matcap.astype("f4"), dtype="f4")
    mc.repeat_x = mc.repeat_y = False
    mc.filter = gl.LINEAR, gl.LINEAR
    surface.texture.use(1)
    mc.use(2)
    ctx.disable(gl.BLEND)
    ref = Draw(surface, shader, vertex, False, probes)
    opt = Draw(surface, shader, vertex, True, probes)
    row = dict(comparisons=0, eye_images=0, max_rgba_error=0., max_depth_error=0.,
               separate_calls=0, instanced_calls=0)
    for overlap in [False, True]:
        scene = list(objects(overlap))
        if not probes:
            scene = [(m, scene[0][1]) for m,_ in scene]
        for ordered in (scene, scene[::-1]):
            for direct in [False, True]:
                a, z, before = ref.render(ordered, direct)
                b, w, after = opt.render(ordered, direct)
                err, zerr = float(np.abs(a-b).max()), float(np.abs(z-w).max())
                assert err < 2e-6 and zerr < 2e-6, (err, zerr)
                if stereo:
                    assert not np.array_equal(a[0],a[1])
                row["comparisons"] += 1
                row["eye_images"] += surface.eyes
                row["max_rgba_error"] = max(row["max_rgba_error"], err)
                row["max_depth_error"] = max(row["max_depth_error"], zerr)
                row["separate_calls"] += before
                row["instanced_calls"] += after
        if not overlap:
            baseline = opt.render(scene, True)[0]
            variants = {"identity_inverse": opt.render(scene, True, wrong_inverse=True)[0],
                        "uv_reset": opt.render(scene, True, (1,1,0,0))[0],
                        "ambient_only": opt.render(scene, False)[0]}
            if probes:
                variants["constant_probe"] = opt.render([(m,scene[0][1]) for m,_ in scene], True)[0]
            row["changed_pixels"] = {}
            for key, pixels in variants.items():
                changed = int(np.count_nonzero(np.max(np.abs(baseline-pixels),axis=-1) > .001))
                assert changed > 200, (key, changed)
                row["changed_pixels"][key] = changed
            if not probes:
                continue
            occluded = [(m, sh.copy()) for m,sh in scene]
            for i, (_, sh) in enumerate(occluded):
                sh[6,3] = 1.-.16*i
            expected = ref.render(occluded, True)[0]
            observed = opt.render(occluded, True)[0]
            delta = np.abs(expected-observed)
            row["variable_baked_visibility_diagnostic"] = dict(max_rgba_error=float(delta.max()),
                different_pixels=int(np.count_nonzero(delta.max(axis=-1)>2e-6)))
    for obj in [opt, ref, vertex, mc, surface]:
        obj.release()
    return row

def main():
    sdk = Path(sys.argv[2])
    shader, = sdk.rglob("VRChat-Mobile-MatCapLit.shader")
    assert "#pragma multi_compile_instancing" in shader.read_text(encoding="utf-8-sig")
    ctx = gl.create_standalone_context(backend="egl", require=430)
    rows = {("SPI" if stereo else "mono")+("_probes" if probes else "_ambient"):
            compare(ctx,shader,stereo,probes) for stereo in [False,True] for probes in [False,True]}
    files = [shader] + [Path(sys.argv[1])/name for name in
                        ("UnityInstancing.cginc", "UnityCG.cginc", "UnityShadowLibrary.cginc")]
    result = dict(shader="VRChat/Mobile/MatCap Lit", sdk=json.loads((sdk/"package.json").read_text())["version"],
                  renderer=ctx.info["GL_RENDERER"], resolution=N, programs=len(rows)*2, objects=6,
                  triangles_per_object=8, checks=rows,
                  sha256={f.name: hashlib.sha256(f.read_bytes()).hexdigest() for f in files},
                  scope="Parity set uses full light visibility. Variable baked visibility reported separately. Translated SDK forward stages, manually submitted draws. No Unity batch selection, client or timing.")
    for k in ("comparisons", "eye_images", "separate_calls", "instanced_calls"):
        result[k] = sum(v[k] for v in rows.values())
    print(json.dumps(result, indent=2))

if __name__ == "__main__":
    main()
