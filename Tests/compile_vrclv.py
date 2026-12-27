"""Compile complete Teleology passes, including their receiving, XR and occlusion variants.
Usage from archive root: python Tests/compile_vrclv.py <Unity CGIncludes path>.
This is a source check through glslang, not a Unity build or VRChat client test."""
import collections, json, subprocess, tempfile, sys
from pathlib import Path
root=Path('Assets/Teleology')
stages={"vert":"VERTEX","geom":"GEOMETRY","frag":"FRAGMENT"}
counts=collections.Counter()
warnings=set()
def run(path,keys,stage,file):
    flags=['-DUNITY_VERSION=600000','-DSHADER_API_D3D11','-DUNITY_COMPILER_HLSL',
           '-DSHADER_STAGE_'+stages[stage],'-DSHADER_TARGET='+('50' if path.stem=='Expansion' else '35' if path.stem=='LightVolumeReference' else '45')]
    cmd=['glslangValidator','-D','--hlsl-dx9-compatible','--auto-map-bindings','--auto-map-locations',
         '-V','-S',stage,'-e',stage,'-I'+sys.argv[1],'-I'+str(path.parent),'-I'+str(root/'Shaders'),
         *flags,*['-D'+k for k in keys],str(file),'-o',str(file)+'.spv']
    proc=subprocess.run(cmd,capture_output=True,text=True)
    if proc.returncode:raise RuntimeError(str(path)+' '+str(keys)+' '+proc.stdout+proc.stderr)
    for line in proc.stdout.splitlines():
        if 'WARNING:' in line:warnings.add(line.split(':')[-1].strip())
    counts[path.stem]+=1
with tempfile.TemporaryDirectory() as d:
    for path in [root/'Shaders'/(k+'.shader') for k in ('Moving','Resident','Expansion')]+[root/'Editor/IndirectLab/Draw.shader',root/'Editor/LightVolumeReference.shader']:
        geo=path.stem=='Expansion'
        variants=[['SD_LV'],['SD_LV_SPECULAR','FOG_LINEAR'],['SD_LV','UNITY_COLORSPACE_GAMMA','FOG_EXP2'],
                  ['SD_LV_SPECULAR','VRCLV_DISABLE_CLUSTERING','VRCLV_DISABLE_SHADOWS','VRCLV_DISABLE_POINT_COOKIES'],
                  ['SD_LV','VRCLV_DISABLE_POINT_LIGHTS','VRCLV_DISABLE_SPOT_LIGHTS','VRCLV_DISABLE_AREA_LIGHTS','VRCLV_DISABLE_ADDITIVE_VOLUMES']]
        if path.stem not in ('Draw','LightVolumeReference'):
            variants+=[['SD_LV','SD_WALL','SD_SOLID','FOG_EXP','STEREO_INSTANCING_ON'],
                       ['SD_LV_SPECULAR','SD_HIZ','SD_WALL','SD_MANY','FOG_LINEAR','INSTANCING_ON','STEREO_INSTANCING_ON'],
                       ['SD_LV','SD_HIZ','SD_SOLID','INSTANCING_ON'],
                       ['SD_LV_SPECULAR','SD_HIZ','SD_SOLID','SD_WALL','SD_MANY','STEREO_INSTANCING_ON']]
            for light in ('SD_LV','SD_LV_SPECULAR'):
                probes=[light,'INSTANCING_ON','UNITY_INSTANCED_SH','FOG_LINEAR']
                variants+=[probes,probes+['STEREO_INSTANCING_ON','SD_SOLID']]
                if geo:
                    variants += [probes+['STEREO_INSTANCING_ON',pair]+features
                                 for pair in ('SD_PAIR','SD_PAIR_DIFFUSE')
                                 for features in ([],['SD_SOLID'])]
        if geo:
            variants+=[['SD_PAIR'],['SD_PAIR_DIFFUSE','SD_LV','FOG_EXP2'],
                       ['SD_PAIR','STEREO_INSTANCING_ON','SD_HIZ','SD_MANY','SD_WALL'],
                       ['SD_PAIR','STEREO_INSTANCING_ON','SD_LV','SD_SOLID','FOG_EXP2'],
                       ['SD_PAIR','STEREO_INSTANCING_ON','SD_LV_SPECULAR','FOG_EXP','SD_SOLID','INSTANCING_ON'],
                       ['SD_PAIR','STEREO_INSTANCING_ON','SD_LV_SPECULAR','FOG_LINEAR','SD_HIZ','SD_MANY','SD_WALL'],
                       ['SD_PAIR_DIFFUSE','STEREO_INSTANCING_ON','SD_LV','UNITY_COLORSPACE_GAMMA','FOG_LINEAR','SD_SOLID'],
                       ['SD_PAIR_DIFFUSE','STEREO_INSTANCING_ON','SD_LV','SD_MANY','SD_WALL','SD_HIZ','FOG_EXP2','INSTANCING_ON'],
                       ['SD_PAIR_DIFFUSE','STEREO_INSTANCING_ON','SD_LV','SD_SOLID','FOG_LINEAR']]
            for features in ([],['UNITY_COLORSPACE_GAMMA','FOG_LINEAR','SD_SOLID','INSTANCING_ON'],
                             ['INSTANCING_ON','SD_HIZ','SD_WALL','SD_MANY','FOG_EXP2'],
                             ['INSTANCING_ON','UNITY_INSTANCED_SH','SD_SOLID','SD_HIZ','FOG_EXP'],
                             ['VRCLV_DISABLE_REGULAR_VOLUMES','VRCLV_DISABLE_POINT_LIGHTS','VRCLV_DISABLE_ADDITIVE_VOLUMES'],
                             ['VRCLV_DISABLE_VOLUME_ROTATION','VRCLV_DISABLE_LIGHT_PROBES_BLENDING','VRCLV_DISABLE_CLUSTERING'],
                             ['SD_WALL','FOG_LINEAR','SD_SOLID','VRCLV_DISABLE_SMOOTH_BOUNDS']):
                variants.append(['SD_PAIR_EXACT','SD_LV','STEREO_INSTANCING_ON']+features)
            variants+=[['SD_PAIR_EXACT','SD_LV','SD_HIZ','FOG_EXP'],
                       ['SD_PAIR_EXACT','SD_LV_SPECULAR','STEREO_INSTANCING_ON','FOG_LINEAR'],
                       ['SD_PAIR_EXACT','SD_SOLID','STEREO_INSTANCING_ON','INSTANCING_ON']]
            variants+=[v+['SD_LOCAL'] for v in variants]
        if path.stem=='LightVolumeReference':variants=[[],['UNITY_COLORSPACE_GAMMA','FOG_EXP2']]
        file=Path(d)/'pass.hlsl'
        file.write_text(path.read_text().split("CGPROGRAM",1)[1].split("ENDCG",1)[0])
        for keys in variants:
            for stage in (stages if geo else ('vert','frag')):run(path,keys,stage,file)
print(json.dumps(dict(pass_stage_counts=counts,stages=sum(counts.values()),warnings=sorted(warnings)),indent=2))
