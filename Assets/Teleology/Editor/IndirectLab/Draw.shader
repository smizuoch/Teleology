Shader "Hidden/Teleology/LabIndirect"
{
    Properties
    {
        _MainTex ("Texture",2D)="white" {}
        _Color ("Color",Color)=(1,1,1,1)
        _SDMetallic ("Metallic", Float)=0
        _SDSmoothness ("Smoothness", Float)=0.35
        _SDBias ("Bias", Float)=0
        _SDPointShading ("Shading", Float)=3
        _SDAdditive ("Additive", Float)=0
        _SDStrength ("Strength", Float)=1
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            Cull Back
            ZWrite On
            CGPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #pragma shader_feature_local _ SD_LV SD_LV_SPECULAR
            #include "UnityCG.cginc"
            #define UNITY_INDIRECT_DRAW_ARGS IndirectDrawIndexedArgs
            #include "UnityIndirect.cginc"
            struct TransformRows { float4 a,b,c; };
            StructuredBuffer<TransformRows> _Transforms;
            StructuredBuffer<uint> _Visible;
            sampler2D _MainTex;
            float4 _MainTex_ST;
            fixed4 _Color;
            #if defined(SD_LV) || defined(SD_LV_SPECULAR)
                #define SD_LIT 1
                #include "../../Shaders/SDNormals.cginc"
                #if defined(SHADER_STAGE_FRAGMENT)
                    #include "../../Shaders/SDLight.cginc"
                #endif
            #endif
            struct Output
            {
                float4 pos:SV_POSITION;
                float2 uv:TEXCOORD0;
                #ifdef SD_LIT
                    float3 ws:TEXCOORD2;
                    float3 normalWS:TEXCOORD3;
                #endif
                UNITY_FOG_COORDS(1)
            };
            Output vert(appdata_base v, uint iid:SV_InstanceID)
            {
                InitIndirectDrawArgs(0);
                TransformRows t=_Transforms[_Visible[GetIndirectInstanceID(iid)]];
                float4 p=float4(v.vertex.xyz,1);
                float4 world=float4(dot(t.a,p),dot(t.b,p),dot(t.c,p),1);
                Output o;
                o.pos=mul(UNITY_MATRIX_VP,world);
                #ifdef SD_LIT
                    o.ws=world.xyz;
                    o.normalWS=SDNormal(float3x3(t.a.xyz,t.b.xyz,t.c.xyz),v.normal);
                #endif
                o.uv=TRANSFORM_TEX(v.texcoord,_MainTex);
                #if !defined(SD_LIT) && (defined(FOG_LINEAR) || defined(FOG_EXP) || defined(FOG_EXP2))
                    #define SD_UNLIT_FOG 1
                    UNITY_CALC_FOG_FACTOR(o.pos.z);
                    o.fogCoord.x=unityFogFactor;
                #else
                    UNITY_TRANSFER_FOG(o,o.pos);
                #endif
                return o;
            }
            fixed4 frag(Output i):SV_Target
            {
                fixed4 c=tex2D(_MainTex,i.uv)*_Color;
                #if defined(SD_LIT) && defined(SHADER_STAGE_FRAGMENT)
                    c.rgb=SDLight(c.rgb,i.ws,i.normalWS);
                #endif
                #ifdef SD_UNLIT_FOG
                    UNITY_FOG_LERP_COLOR(c,unity_FogColor,i.fogCoord.x);
                #else
                    UNITY_APPLY_FOG(i.fogCoord,c);
                #endif
                UNITY_OPAQUE_ALPHA(c.a);
                return c;
            }
            ENDCG
        }
    }
    Fallback Off
}
