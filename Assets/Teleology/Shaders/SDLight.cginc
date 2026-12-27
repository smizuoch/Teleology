#ifndef TELEOLOGY_LIGHT_INCLUDED
#define TELEOLOGY_LIGHT_INCLUDED
#include "VRCLV/LightVolumes.cginc"

float _SDMetallic, _SDSmoothness, _SDBias, _SDPointShading, _SDAdditive, _SDStrength;

#if defined(SD_EXACT_LIGHT)
#define SD_NO_ANALYTIC 64u
float3 SDLight(float3 baseColor, float3 ws, float3 normalWS, uint route, float3 sharedDiffuse)
#else
float3 SDLight(float3 baseColor, float3 ws, float3 normalWS)
#endif
{
    bool additive=_SDAdditive>0.5;
    bool inactive=LightVolumesEnabled()<0.5 || _SDStrength<=0.0;
    #if !defined(UNITY_COLORSPACE_GAMMA)
        inactive=inactive || (additive && _UdonLightVolumeAdditiveCount==0 && _UdonPointLightVolumeCount==0);
    #endif
    [branch] if (inactive) return baseColor;
    float3 albedo=baseColor;
    #if defined(UNITY_COLORSPACE_GAMMA)
        albedo=GammaToLinearSpace(max(albedo,0.0));
    #endif
    float3 spec=0.0;
    float metallic=0.0;
    float3 diffuse;
    #if defined(SD_EXACT_LIGHT)
        [branch] if (route==1u) diffuse=sharedDiffuse;
        else
    #endif
    {
        float3 n=normalWS*rsqrt(max(dot(normalWS,normalWS),1.0e-20));
        float3 l0=0,lr=0,lg=0,lb=0;
        float3 samplePos=ws+n*_SDBias;
        #if defined(SD_EXACT_LIGHT)
            [branch] if (route>=2u)
            {
                uint id=(route&~SD_NO_ANALYTIC)-2u;
                // Bound the certified interior coordinate before atlas scaling. This
                // keeps the local transform and atlas offset separate at half precision.
                float3 localUVW=clamp(LV_LocalFromVolume(id,samplePos),-.5,.5);
                LV_SampleVolume(id,localUVW,l0,lr,lg,lb);
            }
            else
        #endif
        if (!additive) LV_LightVolumeRegularSH(samplePos,l0,lr,lg,lb);
        LV_LightVolumeAdditiveSH(samplePos,l0,lr,lg,lb);
        #if defined(SD_LV_SPECULAR)
            metallic=saturate(_SDMetallic);
            float3 toEye=_WorldSpaceCameraPos.xyz-ws;
            float3 view=toEye*rsqrt(max(dot(toEye,toEye),1.0e-20));
            float3 f0=lerp(0.04,albedo,metallic);
            bool lobe=!additive;
            #ifndef VRCLV_DISABLE_ADDITIVE_VOLUMES
                lobe=lobe || ((uint)_UdonLightVolumeAdditiveCount>0u && (uint)_UdonLightVolumeAdditiveMaxOverdraw>0u);
            #endif
            [branch] if (lobe)
            {
                #if defined(LV_CUSTOM_SH_SPECULAR_BRDF)
                    spec=LV_SpecularBRDFSH_Custom(f0,_SDSmoothness,n,view,l0,lr,lg,lb);
                #else
                    spec=LV_Specular(f0,_SDSmoothness,n,view,l0,lr+lg+lb);
                #endif
            }
            LV_PointLightVolumeSHSpecular(ws,n,view,_SDSmoothness,f0,_SDPointShading,l0,lr,lg,lb,spec);
        #else
            #if defined(SD_EXACT_LIGHT) && VRCLV_LIGHTS_SUPPORTED
                [branch] if ((route&SD_NO_ANALYTIC)==0u)
            #endif
            LV_PointLightVolumeSH(ws,n,_SDPointShading,l0,lr,lg,lb);
        #endif
        diffuse=max(0.0,LightVolumeEvaluate(n,l0,lr,lg,lb));
    }
    float3 lit=albedo*(1.0-metallic)*diffuse+spec;
    float3 result=additive ? albedo+lit*_SDStrength : lerp(albedo,lit,_SDStrength);
    #if defined(UNITY_COLORSPACE_GAMMA)
        result=LinearToGammaSpace(max(result,0.0));
    #endif
    return result;
}
#endif
