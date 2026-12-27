#ifndef TELEOLOGY_STEREO_LIGHT_INCLUDED
#define TELEOLOGY_STEREO_LIGHT_INCLUDED
// Route 0 uses the original library, 1 carries diffuse RGB, 2+id carries a
// certified dominant volume. Bit 6 also certifies exclusion of analytic lights.
#include "SDLight.cginc"

#if defined(SHADER_STAGE_VERTEX)
// Prove uniformity over the *whole* trilinear footprint of an atlas island.
// Equal samples at vertices would miss isolated texels between the vertices.
bool SDUniformIsland(float3 uv0,float3 uv1,uint3 dims)
{
    float3 lo=min(uv0,uv1)*dims-.5;
    float3 hi=max(uv0,uv1)*dims-.5;
    int3 a=(int3)floor(lo-.01);
    int3 b=(int3)floor(hi+.01)+1;
    if(any(a<0) || any(b>=(int3)dims) || any(b-a>2) || any(b<a)) return false;
    float4 value=_UdonLightVolume.Load(int4(a,0));
    [loop] for(int z=a.z;z<=b.z;z++)
    [loop] for(int y=a.y;y<=b.y;y++)
    [loop] for(int x=a.x+((y==a.y && z==a.z)?1:0);x<=b.x;x++)
    {
        int3 t=int3(x,y,z);
        if(any(_UdonLightVolume.Load(int4(t,0))!=value)) return false;
    }
    return true;
}

bool SDUniformVolume(uint id,float3 lo,float3 hi)
{
    uint3 dims;
    _UdonLightVolume.GetDimensions(dims.x,dims.y,dims.z);
    float3 a,b,c,d,e,f;
    LV_VolumeAtlasUVW(id,lo,a,b,c);
    LV_VolumeAtlasUVW(id,hi,d,e,f);
    [branch] if(!SDUniformIsland(a,d,dims)) return false;
    [branch] if(!SDUniformIsland(b,e,dims)) return false;
    return SDUniformIsland(c,f,dims);
}

void SDVolumeDomain(uint id,float3 center,float3 domain,out float3 q,out float3 h)
{
    float4x4 m=_UdonLightVolumeInvWorldMatrix[id];
    q=LV_LocalFromVolume(id,center);
    float3x3 r=float3x3(abs(m[0].xyz),abs(m[1].xyz),abs(m[2].xyz));
    float3 errors=.00002*(1+abs(float3(m[0].w,m[1].w,m[2].w))+mul(r,abs(center)+domain));
    h=mul(r,domain)+errors;
}

bool SDNoAnalyticLight(float3 center,float3 radius)
{
    #if VRCLV_LIGHTS_SUPPORTED
        uint n=min((uint)_UdonPointLightVolumeCount,(uint)VRCLV_MAX_LIGHTS_COUNT);
        [branch] if(n==0u || (uint)_UdonLightVolumeAdditiveMaxOverdraw==0u) return true;
        [branch] if(n>12u) return false;
        [loop] for(uint i=0u;i<n;i++)
        {
            float3 pos=_UdonPointLightVolumePosition[i].xyz;
            float3 margin=.00002*(1+abs(pos)+abs(center)+radius);
            float3 d=max(0,abs(pos-center)-radius-margin);
            if(!(dot(d,d) > _UdonPointLightVolumeCustomID[i].z*1.0001+.000001)) return false;
        }
    #endif
    return true;
}

bool SDUniformAdds(float3 center,float3 domain,
                   inout float3 l0,inout float3 lr,inout float3 lg,inout float3 lb)
{
    #ifndef VRCLV_DISABLE_ADDITIVE_VOLUMES
        uint n=min((uint)_UdonLightVolumeAdditiveCount,(uint)VRCLV_MAX_VOLUMES_COUNT);
        uint remaining=min((uint)_UdonLightVolumeAdditiveMaxOverdraw,n);
        if(remaining==0u) return true;
        if(n>8u) return false;
        uint sampled=0u;
        [loop] for(uint k=0;k<n && remaining>0u;k++)
        {
            float3 q,h;
            SDVolumeDomain(k,center,domain,q,h);
            if(any(abs(q)-h>.5)) continue;
            if(!all(abs(q)+h<.5) || sampled>=2u) return false;
            [branch] if(!SDUniformVolume(k,q-h,q+h)) return false;
            LV_SampleVolume(k,q,l0,lr,lg,lb);
            sampled++;
            remaining--;
        }
    #endif
    return true;
}

void SDPrepareLight(float3 center,float3 radius,
                    out uint2 routes,out float3 l0,out float3 lr,out float3 lg,out float3 lb)
{
    routes=0u;
    l0=0; lr=0; lg=0; lb=0;
    [branch] if(LightVolumesEnabled()<.5 || _SDStrength<=0) return;
    uint count=min((uint)_UdonLightVolumeCount,(uint)VRCLV_MAX_VOLUMES_COUNT);
    uint first=min((uint)_UdonLightVolumeAdditiveCount,count);
    #ifdef VRCLV_DISABLE_ADDITIVE_VOLUMES
        first=0u;
    #endif
    #ifdef VRCLV_DISABLE_REGULAR_VOLUMES
        count=0u; first=0u;
    #endif
    float3 domain=radius+abs(_SDBias)*1.001+.0001;
    float3 q=0,h=0;
    [branch] if(_SDAdditive<=.5)
    {
        [loop] for(uint k=first;k<count;k++)
        {
            SDVolumeDomain(k,center,domain,q,h);
            if(any(abs(q)-h>.5)) continue;
            float3 farthest=abs(q)+h;
            if(!all(farthest<.5) ||
               !all((.5-farthest)*_UdonLightVolumeInvLocalEdgeSmooth[k]>1.0001)) return;
            routes.x=k+2u;
            break;
        }
        // Outside every volume the manager may still sample a clamped island.
        bool probe=first>=count;
        #ifndef VRCLV_DISABLE_LIGHT_PROBES_BLENDING
            probe=probe || _UdonLightVolumeProbesBlend!=0;
        #endif
        if(routes.x==0u && !probe) return;
    }
    [branch] if(!SDNoAnalyticLight(center,radius)) return;
    [branch] if(routes.x>=2u)
    {
        uint id=routes.x-2u;
        #if VRCLV_LIGHTS_SUPPORTED
            routes.x|=SD_NO_ANALYTIC;
        #endif
        [branch] if(!SDUniformVolume(id,q-h,q+h)) return;
        LV_SampleVolume(id,q,l0,lr,lg,lb);
    }
    else if(_SDAdditive<=.5)
        LV_SampleLightProbe(l0,lr,lg,lb);
    [branch] if(!SDUniformAdds(center,domain,l0,lr,lg,lb)) return;
    routes.y=(any(lr!=0) || any(lg!=0) || any(lb!=0)) ? 1u : 2u;
}
#endif

#if defined(SHADER_STAGE_GEOMETRY)
uint SDResolveLight(uint2 routes,float3 l0,float3 lr,float3 lg,float3 lb,
                    float3 n0,float3 n1,float3 n2,out float3 rgb)
{
    rgb=0;
    [branch] if(routes.y==0u) return routes.x;
    [branch] if(routes.y==2u) { rgb=max(0.0,l0); return 1u; }
    if(any(n0!=n1) || any(n0!=n2)) return routes.x;
    // An oblique normal can change direction by a rounding unit during
    // perspective interpolation. Keep the regular fragment calculation there.
    if((uint)(n0.x!=0)+(uint)(n0.y!=0)+(uint)(n0.z!=0)>1u) return routes.x;
    float3 n=n0*rsqrt(max(dot(n0,n0),1.0e-20));
    rgb=max(0.0,LightVolumeEvaluate(n,l0,lr,lg,lb));
    return 1u;
}
#endif
#endif
