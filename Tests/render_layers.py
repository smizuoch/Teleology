"""Render the real one-pixel-per-layer mask and check accepted proofs by corner rays."""
import itertools, json, sys
from render_common import image_pass
import moderngl as gl
import numpy as np

context=gl.create_standalone_context(backend='egl',require=430)
prog=image_pass(context,sys.argv[1],"LayerMask")
def block(key,unit,offset,values):
    prog[key].binding=unit
    buf=context.buffer(reserve=prog[key].size)
    buf.clear()
    buf.write(np.asarray(values,dtype='f4').tobytes(),offset)
    buf.bind_to_uniform_block(unit)
    return buf
draw=block('UnityPerDraw',0,0,np.eye(4))
frame=block('UnityPerFrame',1,272,np.eye(4))
params=block('_Global',2,32,np.zeros(11))
vbo=context.buffer(np.array([[-1,-1,0,1],[3,-1,0,1],[-1,3,0,1]],'f4').tobytes())
vao=context.vertex_array(prog,[(vbo,'4f','v_vertex')])
n=9
surface=context.simple_framebuffer((n,1),components=4)
surface.use()
tex=context.texture((2*n+8,1),4,dtype='f4')
tex.use(0)
def evaluate(groups,wall,nonce,forward=(0,0,1),far=100,bad=False):
    data=np.zeros((2*n+8,4),'f4')
    data[:2*n,:3]=groups.reshape(-1,3)
    data[-8:-4]=wall
    data[-8,2]=-10
    data[-4:]=wall
    tex.write(data.tobytes())
    params.write(np.array([0,0,0,.85,*forward,far,2,n-int(bad),nonce],dtype='f4').tobytes(),32)
    surface.clear(0,0,0,0)
    vao.render()
    pixels=np.frombuffer(surface.read(components=4),dtype='u1').reshape(-1,4)
    if bad: assert not pixels.any()
    else: assert (pixels[:,1:]==[255,255*nonce,255]).all()
    return pixels[:,0]==255
wall=np.array([[0,0,4,0],[1,0,0,2],[0,1,0,2],[0,0,-1,0]],dtype=float)
targets=np.array([[[x,0,z],[.4,.4,.4]] for x,z in [(0,8),(0,1),(4,8),(-2,8),(0,4),(0,5),(1,4),(-8,8),(0,9)]])
check=evaluate(targets,wall,0)
assert check.tolist()==[True,False,False,True,False,True,False,False,True],check
back=wall.copy()
back[3,2]=1
assert not evaluate(targets,back,0).any()
back[3,3]=.05
assert np.array_equal(evaluate(targets,back,1),check)
assert not evaluate(targets,wall,1,forward=(0,0,-1)).any()
assert not evaluate(targets,wall,1,far=4).any()
evaluate(targets,wall,1,bad=True)
corners=np.array(list(itertools.product([-1,1],repeat=3)))
rng=np.random.default_rng(775)
rejected=0
for i in range(500):
    yaw=rng.uniform(-.55,.55)
    cs,sn=np.cos(yaw),np.sin(yaw)
    wall[1,:3]=[cs,0,-sn]
    wall[3,:3]=[-sn,0,-cs]
    wall[1:3,3]=rng.uniform(1.,5.,2)
    wall[0,:3]=rng.uniform([-.7,-.7,5],[.7,.7,10])
    g=np.empty((n,2,3))
    g[:,0]=rng.uniform([-8,-6,1],[8,6,20],(n,3))
    g[:,1]=rng.uniform(.1,2,(n,3))
    hidden=evaluate(g,wall,i%2)
    rejected+=hidden.sum()
    if not hidden.any(): continue
    target=(g[hidden,0,None,:]+corners*g[hidden,1,None,:]).reshape(-1,1,3)
    eyes=(corners[None,:,:]@wall[1:4,:3])*.85
    ray=target-eyes
    normal=wall[3,:3]
    t=((wall[0,:3]-eyes)@normal)/(ray@normal)
    assert np.all((0<t)&(t<1))
    cross=eyes+t[:,:,None]*ray-wall[0,:3]
    assert np.all(np.abs(cross@wall[1:3,:3].T)<wall[1:3,3])
assert rejected>100
print(json.dumps(dict(renderer=context.info['GL_RENDERER'],groups=500*n,rejected=int(rejected),
                      checked_corner_rays=int(rejected)*64,false_rejections=0,controls=6)))
