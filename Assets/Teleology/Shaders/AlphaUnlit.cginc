#ifndef TELEOLOGY_ALPHA_UNLIT_INCLUDED
#define TELEOLOGY_ALPHA_UNLIT_INCLUDED

#include "UnityCG.cginc"
#if defined(SD_WALL) || defined(SD_HIZ)
    #include "Wall.cginc"
#endif

sampler2D _MainTex;
float4 _MainTex_ST;
#if defined(SD_CUTOUT)
    fixed _Cutoff;
#endif

struct Attributes {
    float4 vertex : POSITION;
    float2 uv : TEXCOORD0;
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

struct Varyings {
    float4 pos : SV_POSITION;
    float2 uv : TEXCOORD0;
    UNITY_FOG_COORDS(1)
    UNITY_VERTEX_OUTPUT_STEREO
};

Varyings vert(Attributes input)
{
    Varyings o;
    UNITY_SETUP_INSTANCE_ID(input);
    UNITY_INITIALIZE_OUTPUT(Varyings, o);
    UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
    #if defined(SD_HIZ) || defined(SD_WALL)
        if (SDReject(mul(unity_ObjectToWorld,float4(_SDCenter.xyz,1)).xyz,(float3x3)unity_ObjectToWorld))
        {
            o.pos=float4(2,2,2,1);
            return o;
        }
    #endif
    o.pos=UnityObjectToClipPos(input.vertex);
    o.uv=TRANSFORM_TEX(input.uv, _MainTex);
    // Stock Unlit/Transparent and Cutout use target 2.0 vertex fog. Retain
    // that interpolation even though instancing requires a higher target.
    #if defined(FOG_LINEAR) || defined(FOG_EXP) || defined(FOG_EXP2)
        UNITY_CALC_FOG_FACTOR(o.pos.z);
        o.fogCoord.x=unityFogFactor;
    #endif
    return o;
}

fixed4 frag(Varyings i) : SV_Target
{
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
    fixed4 c=tex2D(_MainTex, i.uv);
    #if defined(SD_CUTOUT)
        clip(c.a - _Cutoff);
    #endif
    #if defined(FOG_LINEAR) || defined(FOG_EXP) || defined(FOG_EXP2)
        UNITY_FOG_LERP_COLOR(c, unity_FogColor, i.fogCoord.x);
    #endif
    return c;
}
#endif
