"""Run the two LiveDepth passes and LayerMask(SD_LIVE) on EGL.
Run as python Tests/render_live.py /path/to/CGIncludes after installing glslangValidator and spirv-cross.
"""
from render_common import image_pass
import json, sys
import numpy as np
import moderngl as gl

ctx=gl.create_standalone_context(backend="egl",require=430)
vbo=ctx.buffer(np.array([[-1,-1,0,1],[3,-1,0,1],[-1,3,0,1]],'f4').tobytes())
def compile_pass(shader,idx,live=True):
    prog=image_pass(ctx,sys.argv[1],shader,idx,live)
    for unit,key in enumerate(['UnityPerDraw','UnityPerFrame','_Global']): prog[key].binding=unit
    for unit,key in enumerate(['MainTex','SDL0','SDL1','SDL2','SDL3']):
        names=[k for k in prog if 'Combined_'+key in k]
        if names: prog[names[0]].value=unit
    return ctx.vertex_array(prog,[(vbo,'4f','v_vertex')])

bake=compile_pass('LiveDepth',0)
reduce=compile_pass('LiveDepth',1)
mask=compile_pass('LayerMask',0)
analytic=compile_pass('LayerMask',0,False)
def block(unit,off,vals):
    buf=ctx.buffer(reserve=512)
    buf.clear(); buf.bind_to_uniform_block(unit)
    buf.write(np.array(vals,dtype='f4').tobytes(),off)
    return buf
draw=block(0,0,np.eye(4));frame=block(1,272,np.eye(4));param=block(2,32,np.zeros(12))
levels=[ctx.texture((k,k),4,dtype="f4") for k in [64,32,16,8]]
targets=[ctx.framebuffer(color_attachments=[t]) for t in levels]
n=9
table=ctx.texture((2*n+8,1),4,dtype="f4")
last=ctx.simple_framebuffer((n,1),components=4)
for t in [table]+levels:t.filter=(gl.NEAREST,gl.NEAREST)
def read(i):
    return np.frombuffer(levels[i].read(),dtype='f4').reshape(levels[i].height,levels[i].width,4)

def render(vao,surface,texture,values):
    surface.use()
    surface.clear(0,0,0,0)
    texture.use(0)
    param.write(np.array(values,'f4').tobytes(),32)
    vao.render()

def advance(i,nonce):
    render(reduce,targets[i],levels[i-1],[nonce])

def query(params,live=True):
    for i,level in enumerate(levels):level.use(i+1)
    render(mask if live else analytic,last,table,params)
    return np.frombuffer(last.read(components=4),dtype='u1').reshape(n,4)

def evaluate(groups,walls,nonce,far=100,forward=(0,0,1),eye=(0,0,0)):
    data=np.zeros((2*n+8,4),'f4')
    data[:2*n,:3]=groups.reshape(-1,3)
    data[2*n:]=walls.reshape(-1,4)
    table.write(data.tobytes())
    params=[*eye,.85,*forward,far,2,n,nonce]
    render(bake,targets[0],table,params)
    for i in range(1,4):advance(i,nonce)
    p=query(params)
    assert (p[:,1:]==[255,255*nonce,255]).all(),p
    return p[:,0]==255,params

def pair(x=1.75,w=3):
    return np.array([[[s*x,0,4,0],[1,0,0,w],[0,1,0,4],[0,0,1,.05]] for s in [-1,1]],float)
groups=np.array([[[x,0,z],[1.8,.3,.3]] for x,z in [(0,9),(0,2),(10,9),(-10,9),(0,4),(0,6),(0,10),(0,12),(0,18)]])
hit,params=evaluate(groups,pair(),1)
before=query(params,False)[:,0]==255
assert hit[0] and not before[0] and not hit[1:5].any(),(hit,before)
panels=pair()
panels[:,3,3]=0
assert not evaluate(groups,panels,1)[0].any()
assert not read(0)[:,:,0].any()
panels[:,3,2]=-1
assert np.array_equal(evaluate(groups,panels,1)[0],hit)
coverage=[]
for i in range(4):
    a=read(i)
    assert (a[:,:,2:]==1).all()
    coverage.append(int((a[:,:,0]>0).sum()))
    if i:
        prev=read(i-1).reshape(a.shape[0],2,a.shape[1],2,4)
        lo=prev[...,0].min(axis=(1,3))
        hi=prev[...,1].max(axis=(1,3))
        assert np.array_equal(a[:,:,0],lo)
        assert np.array_equal(a[:,:,1],np.where(lo>0,hi,0))
assert not query(params[:-1]+[0]).any()  # stale read
advance(1,0)
assert not read(1).any() and not query(params).any()  # interrupted reduction
hole,_=evaluate(groups,pair(3.1,3),0)
assert not hole[0]
assert all((read(i)[:,:,0]==0).any() for i in range(4))
early=pair();early[:,:,2][...,0]=.93
assert not evaluate(groups,early,1)[0].any()
assert not read(0)[:,:,0].any()
assert not evaluate(groups,pair(),0,far=4)[0].any()
assert not read(0)[:,:,0].any()
assert not evaluate(groups,pair(),1,forward=(0,0,-1))[0].any()
assert not read(0)[:,:,0].any()
assert not evaluate(groups,pair(),0,eye=(0,0,5))[0][0]
thick=pair();thick[:,3,3]=3.9
assert not evaluate(groups,thick,1)[0].any()
assert not read(0)[:,:,0].any()

rng=np.random.default_rng(941)
rays=0
eyes=np.vstack((np.eye(3),-np.eye(3)))*.85
for i in range(64):
    yaw=rng.uniform(-.7,.7)
    c,s=np.cos(yaw),np.sin(yaw)
    w=pair()
    w[:,1,:3]=[c,0,-s]
    w[:,3,:3]=[s,0,c]
    w[:,0,:3]=w[:,0,0,None]*np.array([c,0,-s])+rng.uniform([-1,-1,4],[1,1,9],3)
    w[:,1:3,3]=rng.uniform(1.5,4.5,(2,2))
    evaluate(groups,w,i%2)
    level=i%4
    a=read(level)
    ids=np.argwhere(a[:,:,0]>0)
    if len(ids)==0:continue
    y,x=ids[rng.integers(len(ids),size=min(len(ids),60))].T
    bounds=a[y,x,:2]
    for dx,dy in [(0,0),(1,0),(0,1),(1,1)]:
        d=np.column_stack([2*(x+dx)/a.shape[1]-1,2*(y+dy)/a.shape[0]-1,np.ones(len(y))])
        ok=np.zeros((len(y),len(eyes)),bool)
        for rect in w:
            center,u,v,normal=rect
            t=((center[:3]-eyes)@normal[:3])/(d@normal[:3])[:,None]
            p=eyes[None,:,:]+t[:,:,None]*d[:,None,:]-center[:3]
            ok|=(t>=bounds[:,0,None])&(t<=bounds[:,1,None])&(abs(p@u[:3])<u[3])&(abs(p@v[:3])<v[3])
        assert ok.all(),(i,np.count_nonzero(~ok))
        rays+=ok.size
assert rays>10000
print(json.dumps(dict(renderer=ctx.info['GL_RENDERER'],stages=8,joint_occlusion=bool(hit[0]),
    individual_wall_only=bool(before[0]),coverage=coverage,corner_ray_checks=rays,
    false_depth_proofs=0,hole_preserved=True,stale_nonce_rejected=True,interrupted_pass_rejected=True)))
