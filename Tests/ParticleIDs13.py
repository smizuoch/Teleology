"""python Tests/ParticleIDs13.py <Unity CGIncludes>"""
from particle_render import SHADERS, draw_cases, gl, np

def main():
    ctx=gl.create_standalone_context(require=430,backend="egl")
    count=changed=0
    for additive in (False,True):
        source=SHADERS/("ParticleAdditive.shader" if additive else "ParticleSimple.shader")
        for stereo in (False,True):
            for light in (False,True):
                args=ctx,source,True,additive,stereo,light
                base=draw_cases(*args)
                ids=draw_cases(*args,stable=True,shuffle=True)
                broken=draw_cases(*args,shuffle=True)
                assert np.any(base["time_a"][0]!=broken["time_a"][0])
                for k,(image,stats) in base.items():
                    assert np.array_equal(image,ids[k][0]) and stats==ids[k][1],k
                    count+=1
                    changed+=int(np.any(image!=broken[k][0]))
    print(f"Reversed vertices, remapped indices. SV_VertexID changed {changed}/{count}. Stored COLOR32 IDs changed 0/{count}.")
if __name__=="__main__":
    main()
