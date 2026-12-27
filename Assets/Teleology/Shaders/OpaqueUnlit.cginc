#ifndef TELEOLOGY_OPAQUE_UNLIT_INCLUDED
#define TELEOLOGY_OPAQUE_UNLIT_INCLUDED
#include "UnityCG.cginc"
#if defined(SD_LV) || defined(SD_LV_SPECULAR)
    #define SD_LIT 1
    #include "SDNormals.cginc"
    #if defined(UNITY_INSTANCING_ENABLED) && defined(UNITY_INSTANCED_SH) && !defined(LIGHTMAP_ON)
        #define SD_SH_INSTANCE 1
    #endif
#endif
#if defined(SD_WALL) || defined(SD_HIZ)
    #include "Wall.cginc"
#endif

sampler2D _MainTex;
#ifdef SD_RESIDENT
    float4 _MainTex_ST;
    #if defined(SHADER_API_D3D11)
        Texture2D<float4> _Rows;
        float4 rowAt(int column,int slot)
        {
            return _Rows.Load(int3(column,slot,0));
        }
    #else
        sampler2D _Rows;
        float4 _Rows_TexelSize;
        float4 rowAt(int column,int slot)
        {
            return tex2Dlod(_Rows,float4((float2(column,slot)+.5)*_Rows_TexelSize.xy,0,0));
        }
    #endif
#else
    fixed4 _Color;
    float4 _MainTex_ST;
#endif
#if !defined(SD_LIT) && (defined(FOG_LINEAR) || defined(FOG_EXP) || defined(FOG_EXP2))
    #define SD_UNLIT_FOG 1
    #ifdef SD_RESIDENT
        static const float _SDStockFog=1;
    #else
        float _SDStockFog;
    #endif
#endif

struct Attributes {
    float4 vertex : POSITION;
    #ifdef SD_LIT
        float3 normal : NORMAL;
    #endif
    #ifdef SD_RESIDENT
        float3 uvSlot : TEXCOORD0;
    #elif !defined(SD_SOLID)
        float2 uvSlot : TEXCOORD0;
    #endif
    UNITY_VERTEX_INPUT_INSTANCE_ID
};
struct Varyings {
    float4 pos : SV_POSITION;
    #ifndef SD_SOLID
        float2 uv : TEXCOORD0;
    #elif defined(SD_RESIDENT)
        float3 tint : COLOR0;
    #endif
    #ifdef SD_LIT
        float3 ws : TEXCOORD2;
        float3 normalWS : TEXCOORD3;
        #ifdef SD_SH_INSTANCE
            nointerpolation uint shIndex : TEXCOORD4;
        #endif
    #endif
    UNITY_FOG_COORDS(1)
    UNITY_VERTEX_OUTPUT_STEREO
};

Varyings vert(Attributes input)
{
    Varyings o;
    UNITY_SETUP_INSTANCE_ID(input);
    UNITY_INITIALIZE_OUTPUT(Varyings, o);
    UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
    #ifdef SD_RESIDENT
        int y=(int)input.uvSlot.z;
        float4 rx=rowAt(0,y), ry=rowAt(1,y), rz=rowAt(2,y);
    #endif
    #if defined(SD_LIT) || defined(SD_WALL) || defined(SD_HIZ)
        float3x3 frame=(float3x3)unity_ObjectToWorld;
        #ifdef SD_RESIDENT
            frame=mul(frame,float3x3(rx.xyz,ry.xyz,rz.xyz));
        #endif
    #endif
    #if defined(SD_WALL) || defined(SD_HIZ)
        float4 center=float4(_SDCenter.xyz,1);
        #ifdef SD_RESIDENT
            center=float4(dot(rx,center),dot(ry,center),dot(rz,center),1);
        #endif
        if (SDReject(mul(unity_ObjectToWorld,center).xyz,frame))
        {
            o.pos=float4(2,2,2,1);
            return o;
        }
    #endif
    #ifdef SD_RESIDENT
        float4 p=float4(input.vertex.xyz,1);
        float4 local=float4(dot(rx,p),dot(ry,p),dot(rz,p),1);
    #else
        float4 local=input.vertex;
    #endif
    #ifdef SD_LIT
        #ifdef SD_SH_INSTANCE
            o.shIndex=unity_InstanceID;
        #endif
        o.ws=mul(unity_ObjectToWorld,local).xyz;
        o.normalWS=SDNormal(frame,input.normal);
        o.pos=mul(UNITY_MATRIX_VP,float4(o.ws,1));
    #else
        o.pos=UnityObjectToClipPos(local);
    #endif
    #ifndef SD_SOLID
        o.uv=TRANSFORM_TEX(input.uvSlot, _MainTex);
    #elif defined(SD_RESIDENT)
        o.tint=rowAt(3,y).rgb;
        #ifndef UNITY_COLORSPACE_GAMMA
            o.tint.rgb=float3(GammaToLinearSpaceExact(o.tint.r),GammaToLinearSpaceExact(o.tint.g),GammaToLinearSpaceExact(o.tint.b));
        #endif
    #endif
    #ifdef SD_UNLIT_FOG
        [branch] if(_SDStockFog>.5)
        {
            UNITY_CALC_FOG_FACTOR(o.pos.z);
            o.fogCoord.x=unityFogFactor;
        }
        else
    #endif
    {
        UNITY_TRANSFER_FOG(o,o.pos);
    }
    return o;
}

#if defined(SD_LIT) && defined(SHADER_STAGE_FRAGMENT)
    #include "SDLight.cginc"
#endif
fixed4 frag(Varyings i) : SV_Target
{
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
    #ifndef SD_SOLID
        fixed4 c=tex2D(_MainTex,i.uv);
    #elif defined(SD_RESIDENT)
        fixed4 c=fixed4(i.tint,1);
    #else
        fixed4 c=_Color;
    #endif
    #if defined(SD_LIT) && defined(SHADER_STAGE_FRAGMENT)
        #ifdef SD_SH_INSTANCE
            unity_InstanceID=i.shIndex;
        #endif
        c.rgb=SDLight(c.rgb,i.ws,i.normalWS);
    #endif
    #ifdef SD_UNLIT_FOG
        [branch] if(_SDStockFog>.5)
        {
            UNITY_FOG_LERP_COLOR(c,unity_FogColor,i.fogCoord.x);
        }
        else
    #endif
    {
        UNITY_APPLY_FOG(i.fogCoord,c);
    }
    UNITY_OPAQUE_ALPHA(c.a);
    return c;
}
#endif
