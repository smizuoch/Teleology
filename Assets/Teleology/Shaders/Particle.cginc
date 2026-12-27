#ifndef TELEOLOGY_PARTICLE_INCLUDED
#define TELEOLOGY_PARTICLE_INCLUDED
// Adapted from RED_SIM's GPU Particle Volumes 1.1.0 Simple and Simple Additive.
// Teleology emits a strip from one seed. The original manager owns the MPB.
// See ../GPUParticleVolumes-LICENSE.txt.
#include "UnityCG.cginc"
#if defined(SNOW_USE_LIGHTVOLUMES) && defined(SHADER_STAGE_VERTEX)
    #include "VRCLV/LightVolumes.cginc"
#endif
#if defined(UNITY_STEREO_INSTANCING_ENABLED) && defined(SHADER_API_D3D11)
    #define SD_PAIRED 1
#endif
#if defined(SD_WALL) || defined(SD_HIZ)
    #define SD_WALL_FIRST 1
    #include "Wall.cginc"
    #ifdef SD_PAIRED
        #include "StereoOcclusion.cginc"
    #endif
#endif

sampler2D _MainTex;
float4 _MainTex_ST, _Color;
float _DrawDistance, _Size, _SizeRandomize, _Amplitude, _Frequency;
float _EdgeFade, _VisibleAmount, _ClipBrightness;

// These names, array length and types are part of the stock manager's API.
float4x4 _invWorldMatrix[128];
uint _volumesCount, _volumesIncludersCount;

struct ParticleInput
{
    float4 vertex : POSITION;
    #ifdef SD_PARTICLE_IDS
        float4 key : COLOR0;
    #else
        uint vertexID : SV_VertexID;
    #endif
    UNITY_VERTEX_INPUT_INSTANCE_ID
};
struct ParticlePacket
{
    float4 pos : SV_POSITION;
    float4 left : TEXCOORD0;
    #ifdef SNOW_USE_LIGHTVOLUMES
        float4 tintL : TEXCOORD1;
    #endif
    float2 signs : TEXCOORD2;
    #if defined(SD_PAIRED)
        float4 right : TEXCOORD3;
        #ifdef SNOW_USE_LIGHTVOLUMES
            float4 tintR : TEXCOORD4;
        #endif
    #endif
};
struct ParticlePixel
{
    float4 pos : SV_POSITION;
    float4 color : COLOR0;
    float2 uv : TEXCOORD0;
    UNITY_FOG_COORDS(1)
    UNITY_VERTEX_OUTPUT_STEREO
};

bool SDInsideMasks(float3 center)
{
    [branch] if(_volumesCount==0u) return true;
    uint total=min(_volumesCount,128u);
    uint positive=min(_volumesIncludersCount,total);
    bool inside=positive==0u;
    [loop] for(uint i=0u;i<positive;i++)
    {
        if(all(abs(mul(_invWorldMatrix[i],float4(center,1)).xyz)<=.5))
        { inside=true; break; }
    }
    if(!inside) return false;
    [loop] for(uint j=positive;j<total;j++)
        if(all(abs(mul(_invWorldMatrix[j],float4(center,1)).xyz)<=.5)) return false;
    return true;
}

float4 SDViewParticle(float3 seedPos,float baseSize,float3 eye,float3 forward,float4x4 vp,float4x4 projection)
{
    float radius=_DrawDistance*.5;
    float3 origin=eye+forward*radius;
    float3 tile=floor((seedPos-origin)/_DrawDistance+.5);
    float3 center=seedPos-tile*_DrawDistance;
    float depth=dot(center-eye,forward);
    if(depth<=0) return 0;
    float fade=1;
    if(_EdgeFade>.0001)
    {
        float inner=radius*(1-_EdgeFade);
        float3 d=abs(center-origin+forward*radius*_EdgeFade);
        fade=saturate((radius-max(d.x,max(d.y,d.z)))/max(radius-inner,.0001));
    }
    float scale=baseSize*fade;
    if(scale==0) return 0;
    float4 clip=mul(vp,float4(center,1));
    float4x4 columns=transpose(projection);
    float4 pad=(abs(columns[0])+abs(columns[1]))*abs(scale);
    float limit=clip.w+pad.w+.00001*(1+abs(clip.w));
    if(any(abs(clip.xy)>limit+pad.xy) || clip.z< -pad.z-.00001 || clip.z>limit+pad.z) return 0;
    return float4(center,scale);
}

float4 SDParticleTint(float3 center)
{
    float4 tint=_Color;
    #if defined(SNOW_USE_LIGHTVOLUMES) && defined(SHADER_STAGE_VERTEX)
        [branch] if(LightVolumesEnabled())
        {
            float3 light=LightVolumeSH_L0(center);
            #ifdef SD_PARTICLE_ADD
                tint+=float4(light,1);
            #else
                tint.rgb*=light;
            #endif
        }
    #endif
    return min(tint,_ClipBrightness);
}

#if defined(SD_WALL) || defined(SD_HIZ)
float3x3 SDParticleAxes(float size)
{
    float r=abs(size)*1.41422+.0001;
    return float3x3(r,0,0, 0,r,0, 0,0,r);
}
#endif

ParticlePacket vert(ParticleInput input)
{
    UNITY_SETUP_INSTANCE_ID(input);
    ParticlePacket o;
    UNITY_INITIALIZE_OUTPUT(ParticlePacket,o);
    o.pos=float4(0,0,.5,1);
    #ifdef SD_PAIRED
        [branch] if(unity_StereoEyeIndex!=0u) return o;
    #endif
    float3 p=input.vertex.xyz;
    if(!(_DrawDistance>0) || frac((p.z+p.y+p.x)*17)>_VisibleAmount) return o;
    #ifdef SD_PARTICLE_IDS
        uint4 key=(uint4)(saturate(input.key)*255.0+.5);
        uint id=key.x|(key.y<<8u)|(key.z<<16u)|(key.w<<24u);
    #else
        uint id=input.vertexID;
    #endif
    // ID 0 had an undefined division in the source. Keep the index and give
    // it a finite time offset of zero, including on a one-particle mesh.
    float rnd=frac(175993.0/(float)max(id,1u));
    float time=_Time.y+rnd*100;
    float3 wob=0;
    [branch] if (_Amplitude!=0) wob=sin(time*max(_Frequency,0.0)+float3(rnd,p.x,p.y)*6.28318530718)*_Amplitude;
    float3 pre=p*_DrawDistance+wob;
    float scale=_Size*(1+_SizeRandomize*(2*rnd-1));
    uint flip=id&3u;
    o.signs=1-float2(flip>>1u,(flip^(flip>>1u))&1u)*2;
    #ifdef SD_PAIRED
        float4 a=SDViewParticle(pre,scale,unity_StereoWorldSpaceCameraPos[0],
            -unity_StereoMatrixV[0][2].xyz,unity_StereoMatrixVP[0],unity_StereoMatrixP[0]);
        float4 b=SDViewParticle(pre,scale,unity_StereoWorldSpaceCameraPos[1],
            -unity_StereoMatrixV[1][2].xyz,unity_StereoMatrixVP[1],unity_StereoMatrixP[1]);
        bool left=a.w!=0,right=b.w!=0;
        if(!left && !right) return o;
        // Only a tile seam needs two independent mask, occlusion and light queries.
        bool seam=left && right && any(a.xyz!=b.xyz);
        [loop] for(uint j=0u;j<(seam?2u:1u);j++)
        {
            bool l=left && j==0u;
            bool r=right && (!seam || j==1u);
            float3 center=l ? a.xyz : b.xyz;
            #if defined(SD_WALL) || defined(SD_HIZ)
                float radius=max(l?abs(a.w):0,r?abs(b.w):0);
                float2 keep=SDOcclusionPair(center,SDParticleAxes(radius),float2(l?1:0,r?1:0));
                l=keep.x>.5; r=keep.y>.5;
                [branch] if(!l && !r) continue;
            #endif
            [branch] if(!SDInsideMasks(center)) continue;
            #ifdef SNOW_USE_LIGHTVOLUMES
                float4 tint=SDParticleTint(center);
                if(l) o.tintL=tint;
                if(r) o.tintR=tint;
            #endif
            if(l) o.left=a;
            if(r) o.right=b;
        }
    #else
        float4 a=SDViewParticle(pre,scale,_WorldSpaceCameraPos,-UNITY_MATRIX_V[2].xyz,
                                UNITY_MATRIX_VP,UNITY_MATRIX_P);
        if(a.w==0) return o;
        #if defined(SD_WALL) || defined(SD_HIZ)
            if(SDReject(a.xyz,SDParticleAxes(a.w))) return o;
        #endif
        if(!SDInsideMasks(a.xyz)) return o;
        o.left=a;
        #ifdef SNOW_USE_LIGHTVOLUMES
            o.tintL=SDParticleTint(a.xyz);
        #endif
    #endif
    return o;
}

#ifdef SD_PAIRED
    [maxvertexcount(8)]
#else
    [maxvertexcount(4)]
#endif
void geom(point ParticlePacket batch[1], inout TriangleStream<ParticlePixel> stream)
{
    ParticlePacket p=batch[0];
    #ifdef SD_PAIRED
        [unroll] for(uint eye=0u;eye<2u;eye++)
        {
            float4 q=eye==0u ? p.left : p.right;
            #ifdef SNOW_USE_LIGHTVOLUMES
                float4 tint=eye==0u ? p.tintL : p.tintR;
            #endif
            float4x4 view=unity_StereoMatrixV[eye];
            float4x4 vp=unity_StereoMatrixVP[eye];
    #else
        {
            float4 q=p.left;
            #ifdef SNOW_USE_LIGHTVOLUMES
                float4 tint=p.tintL;
            #endif
            float4x4 view=UNITY_MATRIX_V;
            float4x4 vp=UNITY_MATRIX_VP;
    #endif
        [branch] if(q.w!=0)
        {
            ParticlePixel o;
            UNITY_INITIALIZE_OUTPUT(ParticlePixel,o);
            #ifdef SD_PAIRED
                o.stereoTargetEyeIndex=eye;
            #endif
            #ifdef SNOW_USE_LIGHTVOLUMES
                o.color=tint;
            #else
                o.color=min(_Color,_ClipBrightness);
            #endif
            float3 right=view[0].xyz*p.signs.x;
            float3 up=view[1].xyz*p.signs.y;
            [unroll] for(uint k=0u;k<4u;k++)
            {
                float2 uv=float2(k&1u,k>>1u);
                float2 quad=(uv*2-1)*q.w;
                float3 world=q.xyz+(right*quad.x+up*quad.y);
                o.pos=mul(vp,float4(world,1));
                o.uv=TRANSFORM_TEX(uv,_MainTex);
                UNITY_TRANSFER_FOG(o,o.pos);
                stream.Append(o);
            }
            stream.RestartStrip();
        }
    }
}

fixed4 frag(ParticlePixel i) : SV_Target
{
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
    fixed4 col=tex2D(_MainTex,i.uv)*i.color;
    #ifdef SD_PARTICLE_ADD
        col.rgb*=col.a;
        col.a=0;
    #endif
    UNITY_APPLY_FOG(i.fogCoord,col);
    return col;
}
#endif
