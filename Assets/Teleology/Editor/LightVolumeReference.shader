Shader "Hidden/Teleology/LightVolumeReference"
{
    SubShader
    {
        Tags { "RenderType"="Opaque" "DisableBatching"="True" }
        Pass
        {
            CGPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #include "UnityCG.cginc"
            struct Varyings
            {
                float4 pos : SV_POSITION;
                float3 ws : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                UNITY_FOG_COORDS(2)
            };
            Varyings vert(appdata_base v)
            {
                Varyings o;
                o.pos=UnityObjectToClipPos(v.vertex);
                o.ws=mul(unity_ObjectToWorld,v.vertex).xyz;
                o.normalWS=UnityObjectToWorldNormal(v.normal);
                UNITY_TRANSFER_FOG(o,o.pos);
                return o;
            }
            float4 frag(Varyings i):SV_Target
            {
                float3 n=normalize(i.normalWS);
                float3 uvw=saturate(i.ws*.125+.5);
                float3 color=float3(.30,.38,.34)+uvw*float3(.30,.25,.24);
                color+=float3(dot(n,float3(.15,.04,-.11)),dot(n,float3(-.04,.15,.07)),
                              dot(n,float3(.07,-.09,-.20)));
                #if defined(UNITY_COLORSPACE_GAMMA)
                    color=LinearToGammaSpace(color);
                #endif
                float4 c=float4(color,1);
                UNITY_APPLY_FOG(i.fogCoord,c);
                return c;
            }
            ENDCG
        }
    }
    Fallback Off
}
