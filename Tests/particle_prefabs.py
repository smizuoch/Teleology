"""Check released GPV 1.1.0 fixture assets and compare full particle fields.

python Tests/particle_prefabs.py /path/to/CGIncludes /path/to/expanded/vpm [frame-directory]
Use the release package, not Git LFS pointers. Requires Pillow for decoding
the original texture inputs, plus the dependencies of particle_render.py.
This is not the Unity importer, texture compression, or client runtime.
"""
import sys, json, re, hashlib
from pathlib import Path
import numpy as np
from PIL import Image
import particle_render as p

root=Path(sys.argv[2])
out=Path(sys.argv[3]) if len(sys.argv)>3 else None
if out: out.mkdir(parents=True,exist_ok=True)
p.N=512
p.PROJ[2,3]=-.02
ctx=p.gl.create_standalone_context(require=430,backend="egl")
def read(path):return path.read_text('utf-8-sig')
def guid(path):
    return re.search(r'guid: (\w+)',read(Path(str(path)+'.meta')))[1]
def triple(text,key):
    return [float(x) for x in re.findall(r'[xyzrwgb a]: ([-.0-9eE+]+)',re.search(key+r': \{(.*?)\}',text)[1])]
def value(text,key,default=None):
    match=re.search(r' - '+key+r': ([-.0-9eE+]+)',text)
    if match:return float(match[1])
    if default is not None:return default
    raise ValueError(key)
def hash_source(path):
    return hashlib.sha256(read(path).rstrip().encode()).hexdigest()

mfile=root/'Meshes/Dust_10000.asset'
mesh=read(mfile)
def buf(key,typ):
    return np.frombuffer(bytes.fromhex(re.search(r'\b'+key+r': (\w+)',mesh)[1]),typ)
xyz=buf('_typelessdata','<f4').reshape(-1,4,3)
assert xyz.shape==(10000,4,3) and np.all(xyz==xyz[:,:1])
assert np.all(buf('m_IndexBuffer','<u2').reshape(-1,6)==np.arange(10000)[:,None]*4+[0,1,2,2,1,3])
seeds=xyz[1:,0,:]
assert 'm_Extent: {x: 5000, y: 5000, z: 5000}' in mesh
bridge=read(Path('Assets/Teleology/Editor/ParticleVolumes.cs'))
window=read(Path('Assets/Teleology/Editor/ParticlePreview.cs'))
manager=root/'UScripts/ParticleVolumeManager.cs'
manager_source=read(manager)
shader_code=read(p.SHADERS/'Particle.cginc')
for var in ['_volumesCount','_volumesIncludersCount','_invWorldMatrix']:
    assert '"'+var+'"' in manager_source and var in shader_code
assert '_invWorldMatrix[128]' in shader_code and 'new Matrix4x4[128]' in manager_source
assert 'SetPropertyBlock(' not in bridge and 'AddComponent<' not in bridge
assert read(root/'Shaders/LightVolumes.cginc')==read(p.SHADERS/'VRCLV/LightVolumes.cginc')
assert json.loads(read(root/'package.json'))['version']=='1.1.0'
data={}
for add in [False,True]:
    label='Glowing Particles' if add else 'Dust'
    material='Glowing Particle' if add else 'Dust'
    file=root/'Prefabs'/(label+'.prefab')
    source=root/'Shaders'/('Simple Additive.shader' if add else 'Simple.shader')
    target=p.SHADERS/('ParticleAdditive.shader' if add else 'ParticleSimple.shader')
    matfile=root/'Materials'/(material+'.mat')
    texture=matfile.with_suffix('.png')
    prefab=read(file)
    mat=read(matfile)
    assert all(guid(k) in prefab for k in [matfile,manager,mfile]) and guid(file) in window
    assert guid(source) in mat and guid(texture) in mat and hash_source(source) in bridge
    assert 'SNOW_USE_LIGHTVOLUMES' in mat and 'AutoUpdateVolumes: 0' in prefab
    assert 'm_LocalScale: {x: 5, y: 5, z: 5}' in prefab
    assert re.search(r'm_Name: Include Volume[^!]+?m_IsActive: 1',prefab)
    assert re.search(r'm_Name: Exclude Volume[^!]+?m_IsActive: 0',prefab)
    with Image.open(texture) as im:
        assert im.mode in ('RGB','RGBA') and im.size==(400,400)
        pixels=np.ascontiguousarray(np.asarray(im)[::-1],dtype='f4')/255.
    fixed={k:value(mat,k) for k in ['_DrawDistance','_Frequency']}
    fixed['_Color']=triple(mat,'_Color')
    assert len(fixed['_Color'])==4
    options=dict(size=value(mat,'_Size'),random_size=value(mat,'_SizeRandomize'),
        amp=value(mat,'_Amplitude'),fade=value(mat,'_EdgeFade'),density=value(mat,'_VisibleAmount'),
        clip=value(mat,'_ClipBrightness',1.5),incl=[p.box([0,0,0],[5,5,5])])
    cases=[]
    for key,extra in [('stock',dict(clock=1.75)),('later',dict(clock=11.25)),('light_off',dict(clock=1.75,enabled=0)),
                      ('exclude',dict(clock=1.75,excl=[p.box([0,0,-1.25],[1.5,1.5,2.5],.15)]))]:
        cases.append((key,seeds,{**options,**extra}))
    fixture=dict(fixed=fixed,pixels=pixels,cases=cases)
    ref=p.draw_cases(ctx,source,False,add,True,True,fixture)
    trial=p.draw_cases(ctx,target,True,add,True,True,fixture)
    records={}
    for k,(image,work) in trial.items():
        baseline,original=ref[k]
        count=int(np.count_nonzero(p.coverage(baseline)))
        diff=np.abs(p.quantized(image)-p.quantized(baseline))
        visible_diff=int(np.count_nonzero(p.coverage(baseline)!=p.coverage(image)))
        changed=int(np.count_nonzero(np.any(diff>0,axis=-1)))
        assert count>0 and work['generated_vertices']>0
        assert visible_diff==0 and int(diff.max())<=1, (label,k,visible_diff,int(diff.max()))
        assert work['atlas_samples']<=original['atlas_samples']
        assert np.isfinite(image).all() and np.isfinite(baseline).all()
        records[k]=dict(foreground=count,coverage_diff=visible_diff,different_8bit=changed,
                         max_8bit_step=int(diff.max()),max_abs=float(np.abs(image-baseline).max()),
                         reference=original,candidate=work)
        if out:
            for i,frame in enumerate([baseline,image]):
                frame[:,:,:,:3].copy().tofile(out/(material.replace(' ','')+'_'+k+'_'+str(i)+'.rgb'))
    assert records['stock']['candidate']['generated_vertices']>records['exclude']['candidate']['generated_vertices']
    assert records['stock']['candidate']['atlas_samples']>0 and records['light_off']['candidate']['atlas_samples']==0
    data[label]=records
print(json.dumps(dict(status='pass',renderer=ctx.info['GL_RENDERER'],resolution=p.N,submitted_seeds=len(seeds),
    scope="GPV v1.1.0 release seeds 1..9999, stock materials and uncompressed PNG at mip 0. Centered volume, synthetic light inputs. ID 0 tested separately.",
    candidate_hashes=p.hashes(p.SHADERS,['Particle.cginc','ParticleSimple.shader','ParticleAdditive.shader']),
    input_hashes=p.hashes(root,['Materials/Dust.png','Materials/Glowing Particle.png','Meshes/Dust_10000.asset',
    'Prefabs/Dust.prefab','Prefabs/Glowing Particles.prefab','Materials/Dust.mat','Materials/Glowing Particle.mat']),
    results=data),indent=2))
ctx.release()
