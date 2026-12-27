Shader "Hidden/Teleology/LabDepth"
{
    SubShader
    {
        Tags { "RenderType"="Opaque" "DisableBatching"="True" }
        Pass
        {
            Cull Back
            ZWrite On
            ZTest LEqual
            CGPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            struct Output {float4 pos:SV_POSITION; float depth:TEXCOORD0;};
            Output vert(float4 vertex:POSITION)
            {
                Output o;
                o.pos=UnityObjectToClipPos(vertex);
                o.depth=-UnityObjectToViewPos(vertex).z*_ProjectionParams.w;
                return o;
            }
            float frag(Output i):SV_Target {return saturate(i.depth);}
            ENDCG
        }
    }
    Fallback Off
}
