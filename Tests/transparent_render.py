"""RGBA32F and depth comparison against the Unity 6 built-in alpha shaders.

From the archive root run
    python Tests/transparent_render.py /path/to/CGIncludes

The sibling DefaultResourcesExtra/Unlit folder must contain Unlit-Alpha.shader
and Unlit-AlphaTest.shader. Dependencies match particle_render.py. This runs
the actual HLSL through glslang / spirv-cross / software GL. ShaderLab state
is checked and applied explicitly. The test supplies draw order and instance
groups itself. Only Unity can decide when it can batch sorted renderers.
"""
import ctypes
import hashlib
import json
from pathlib import Path
import re
import sys
import tempfile

import moderngl as gl
import numpy as np
from particle_render import compile_pass
from render_common import SHADERS, depth_atlas

N = 96
LIB = ctypes.CDLL("libGL.so.1")
BASE = (0.125, 0.25, 0.375, 0.5)
ST = (1.37, -1.17, .173, .071)
FOGS = ["", "FOG_LINEAR", "FOG_EXP", "FOG_EXP2"]
P = np.array([[1.,0,0,0],[0,1.,0,0],[0,0,.1/99.9,10/99.9],[0,0,-1.,0]])
CENTER = [.25,-.125,0.]
QUAD = np.array([[x+CENTER[0],y+CENTER[1],0,1,(x+1)/2,(y+1)/2]
                 for x,y in ((-1,-1),(1,-1),(1,1),(-1,-1),(1,1),(-1,1))],"f4")
TEX = np.array([[[.125+.125*x,.1+.3*y,.875-.1*x,(0,.25,.5,.75,1)[(x+y)%5]]
                 for x in range(5)] for y in range(3)],"f4")

def transform(x,z,size,tilt=0.):
    m = np.diag([size,.91*size,1.,1.])
    m[2,0] = tilt
    m[:3,3] = np.array([x,0,z])-m[:3,:3]@CENTER
    return m

STACK = [transform(.21,-5,2.1,.54),transform(-.24,-3,1.47,-.38),transform(.19,-2,.68,.19)]
HIDDEN = transform(0,-8,.2)
FRONT = transform(0,-3,.27)
SIDE = transform(6.5,-8,.3)

def check_state(source, cut):
    code = re.sub(r"\s+", "", source.read_text(encoding="utf-8-sig").split("CGPROGRAM")[0])
    assert '"IgnoreProjector"="True"' in code and 'CullOff' not in code
    if cut:
        assert '"Queue"="AlphaTest"' in code and '"RenderType"="TransparentCutout"' in code
        assert 'Blend' not in code and 'ZWriteOff' not in code
    else:
        assert '"Queue"="Transparent"' in code and '"RenderType"="Transparent"' in code
        assert 'BlendSrcAlphaOneMinusSrcAlpha' in code and 'ZWriteOff' in code

class Surface:
    def __init__(self, ctx, stereo):
        self.ctx = ctx
        self.eyes = 2 if stereo else 1
        self.dummy = ctx.texture((N,N),4,dtype="f4")
        self.zdummy = ctx.depth_texture((N,N))
        self.fbo = ctx.framebuffer([self.dummy],self.zdummy)
        self.fbo.use()
        self.color = ctx.texture_array((N,N,self.eyes),4,dtype="f4")
        self.depth = ctypes.c_uint()
        LIB.glGenTextures(1,ctypes.byref(self.depth))
        LIB.glBindTexture(0x8C1A,self.depth)
        LIB.glTexStorage3D(0x8C1A,1,0x8CAC,N,N,self.eyes)
        LIB.glFramebufferTexture(0x8D40,0x8CE0,self.color.glo,0)
        LIB.glFramebufferTexture(0x8D40,0x8D00,self.depth,0)
        assert LIB.glCheckFramebufferStatus(0x8D40)==0x8CD5
        self.vertex = ctx.buffer(QUAD)
        self.counters = ctx.buffer(reserve=20)
        self.counters.bind_to_storage_buffer(0)
        self.atlas = depth_atlas(ctx)
        self.texture = ctx.texture((5,3),4,TEX,dtype="f4")
        self.texture.filter = gl.NEAREST,gl.NEAREST
        ctx.enable(gl.DEPTH_TEST | gl.CULL_FACE)
        ctx.depth_func = ">="

    def read(self):
        color = np.frombuffer(self.color.read(),"f4").reshape(self.eyes,N,N,4)
        depth = np.empty((self.eyes,N,N),"f4")
        LIB.glBindTexture(0x8C1A,self.depth)
        LIB.glGetTexImage(0x8C1A,0,0x1902,0x1406,ctypes.c_void_p(depth.ctypes.data))
        assert self.ctx.error=="GL_NO_ERROR"
        return color,depth

    def release(self):
        LIB.glDeleteTextures(1,ctypes.byref(self.depth))
        for obj in [self.fbo,self.dummy,self.zdummy,self.color,self.vertex,self.counters,self.texture,self.atlas]:
            obj.release()

def set_fog(put, fog, features):
    if fog or features:
        put("_ProjectionParams",[1,.1,100,.01])
    if fog:
        put("unity_FogColor",[.9,.25,.5,.7])
        put("unity_FogParams",[.23,.3,-.13,1.])

def set_view(put, stereo, features):
    for i,eye in enumerate((-.065,.065) if stereo else (0,)):
        v = np.eye(4)
        v[0,3] = -eye
        if stereo:
            put("unity_StereoMatrixVP",(P@v).T,i)
            if features:
                put("unity_StereoMatrixP",P.T,i)
                put("unity_StereoMatrixV",v.T,i)
                put("unity_StereoWorldSpaceCameraPos",[eye,0,0],i)
        else:
            put("unity_MatrixVP",(P@v).T)
            if features:
                put("glstate_matrix_projection",P.T)
                put("unity_MatrixV",v.T)
                put("_WorldSpaceCameraPos",[eye,0,0])

class Pass:
    def __init__(self, target, source, cut, fog, instanced=False, features=()):
        self.target,self.cut,self.instanced = target,cut,instanced
        self.features = features
        stereo = target.eyes==2
        flags = list(features)+([fog] if fog else [])
        if instanced and not stereo:
            flags.append("INSTANCING_ON")
        with tempfile.TemporaryDirectory() as tmp:
            if not instanced:
                # The shared compiler helper defaults to target 3.5 and enables
                # object instancing in stereo. Reset both to the input shader's
                # actual directives. Keep STEREO_INSTANCING_ON for SPI.
                raw = source.read_text(encoding="utf-8-sig")
                level = re.search(r"#pragma target (\d)\.(\d)",raw)
                header = "CGPROGRAM\n#undef INSTANCING_ON\n#undef SHADER_TARGET\n#define SHADER_TARGET "+level[1]+level[2]+"\n"
                if source.parent==SHADERS:
                    for name in ["AlphaUnlit.cginc","Wall.cginc","HiZ.cginc","VisibilityVariants.cginc"]:
                        (Path(tmp)/name).write_bytes((SHADERS/name).read_bytes())
                source = Path(tmp)/source.name
                source.write_text(raw.replace("CGPROGRAM",header,1))
            prog,ubos,put = compile_pass(target.ctx,source,False,stereo,False,extra=flags)
        self.prog,self.ubos,self.put = prog,ubos,put
        attrs = sorted((k for k in prog if isinstance(prog[k], gl.Attribute) and not k.startswith("gl_")),
                       key=lambda k: prog[k].location)
        self.vao = target.ctx.vertex_array(prog,[(target.vertex,"4f 2f",*attrs)])
        prog["_MainTex"] = 1
        target.texture.use(1)
        set_fog(put, fog, features)
        if features:
            put("_SDCenter",[*CENTER,0])
            put("_SDHalf",[1,1,0,0])
        if "SD_WALL" in features:
            many = "SD_MANY" in features
            if many:
                put("_SDCount",[4,0,0,0])
            for i in range(4 if many else 1):
                suffix = str(i) if i else ""
                put("_SDOrigin"+suffix,[30 if many and i!=3 else 0,0,-4,0])
                put("_SDNormal"+suffix,[0,0,1,.02])
                put("_SDU"+suffix,[1,0,0,1])
                put("_SDV"+suffix,[0,1,0,1])
        if "SD_HIZ" in features:
            key, = (key for key in prog if "_SDHDepth" in key)
            prog[key] = 2
            target.atlas.use(2)
            put("_SDHEye",[0,0,0,.5])
            put("_SDHU",[-1,0,0,64])
            put("_SDHV",[0,1,0,6])
            put("_SDHN",[0,0,-1,0])
        set_view(put, stereo, features)

    def draw(self, matrices, cutoff=.5, st=ST, mode=""):
        t = self.target
        for key,b in self.ubos.items():
            b.bind_to_uniform_block(self.prog[key].binding)
        t.fbo.depth_mask = True
        t.fbo.clear(*BASE,depth=0.)
        t.fbo.depth_mask = self.cut
        if self.cut:
            t.ctx.disable(gl.BLEND)
            self.put("_Cutoff",cutoff)
        else:
            t.ctx.enable(gl.BLEND)
            t.ctx.blend_func = gl.SRC_ALPHA,gl.ONE_MINUS_SRC_ALPHA
        if self.features:
            for k in ["Camera","Mirror","FaceMirror"]:
                self.put("_VRChat"+k+"Mode",int(mode==k))
        self.put("_MainTex_ST",st)
        if self.instanced:
            for i,m in enumerate(matrices):
                self.put("unity_Builtins0Array",np.vstack([m.T,np.linalg.inv(m).T]),i)
            self.vao.render(instances=len(matrices)*t.eyes)
        else:
            for m in matrices:
                self.put("unity_ObjectToWorld",m.T)
                self.vao.render(instances=t.eyes)
        return t.read()

    def release(self):
        for obj in [self.vao,*self.ubos.values(),self.prog]:
            obj.release()

def verify(target, src, opt, cut):
    rows = dict(comparisons=0,eye_images=0,programs=0,max_rgba_error=0.,max_depth_error=0.)
    def compare(expected,actual):
        for a,b,k in zip(expected,actual,["max_rgba_error","max_depth_error"]):
            err = float(np.max(np.abs(a-b)))
            assert err < 2e-6,(opt,k,err)
            rows[k] = max(err,rows[k])
        rows["comparisons"] += 1
        rows["eye_images"] += target.eyes
    for fog in FOGS:
        stock = Pass(target,src,cut,fog)
        inst = Pass(target,opt,cut,fog,True)
        rows["programs"] += 2
        ref = stock.draw(STACK)
        assert np.any(ref[0]!=BASE) and np.any(ref[1]>0)==cut
        if target.eyes==2:
            assert not np.array_equal(ref[0][0],ref[0][1])
        if fog:
            assert not np.array_equal(ref[0],clear)
        else:
            clear = ref[0]
        compare(ref,inst.draw(STACK))
        reverse = stock.draw(STACK[::-1])
        if not cut:
            assert not np.array_equal(ref[0],reverse[0])
        compare(reverse,inst.draw(STACK[::-1]))
        if not fog:
            for i in range(5):
                st = (0.,0.,(i+.5)/5,.1)
                image = inst.draw([FRONT],st=st)
                compare(stock.draw([FRONT],st=st),image)
                rgba = TEX[0,i]
                a = rgba[3]
                expected = (rgba if a>=.5 else BASE) if cut else rgba*a+np.array(BASE)*(1.-a)
                assert np.allclose(image[0][:,N//2,N//2],expected,atol=1e-6)
            if cut:
                for threshold in [0.,.2,.51,1.]:
                    compare(stock.draw(STACK,threshold),inst.draw(STACK,threshold))
            lone = Pass(target,opt,cut,fog)
            rows["programs"] += 1
            compare(ref,lone.draw(STACK))
            lone.release()
        if fog=="FOG_EXP":
            scene = [HIDDEN,SIDE,FRONT]
            for features in [("SD_WALL",),("SD_WALL","SD_MANY"),("SD_HIZ",),("SD_WALL","SD_MANY","SD_HIZ")]:
                occ = Pass(target,opt,cut,fog,True,features)
                rows["programs"] += 1
                on = occ.draw(scene)
                compare(stock.draw([SIDE,FRONT]),on)
                all_visible = stock.draw(scene)
                assert not np.array_equal(all_visible[0],on[0])
                for mode in ["Camera","Mirror","FaceMirror"]:
                    compare(all_visible,occ.draw(scene,mode=mode))
                occ.release()
        stock.release()
        inst.release()
    return rows

def main():
    unity = Path(sys.argv[1]).parent/"DefaultResourcesExtra"/"Unlit"
    ctx = gl.create_standalone_context(backend="egl",require=430)
    out = dict(renderer=ctx.info["GL_RENDERER"],resolution=N,programs=0,comparisons=0,eye_images=0,
               checks={},sha256={},scope="Translated shader stages, manual state and order. No Unity player, VRChat or timing.")
    def digest(path):
        out["sha256"][path.name] = hashlib.sha256(path.read_bytes()).hexdigest()
    for name in ["AlphaUnlit.cginc","Wall.cginc","HiZ.cginc","VisibilityVariants.cginc"]:
        digest(SHADERS/name)
    digest(Path(sys.argv[1])/"UnityCG.cginc")
    for stereo in [False,True]:
        target = Surface(ctx,stereo)
        for cut in [False,True]:
            source = unity/("Unlit-AlphaTest.shader" if cut else "Unlit-Alpha.shader")
            opt = SHADERS/("Cutout.shader" if cut else "Transparent.shader")
            for path in [source,opt]:
                check_state(path,cut)
                digest(path)
            rows = verify(target,source,opt,cut)
            out["checks"][opt.stem+("_SPI" if stereo else "_mono")] = rows
            for k in ["programs","comparisons","eye_images"]:
                out[k] += rows[k]
        target.release()
    print(json.dumps(out,indent=2))

if __name__=="__main__":
    main()
