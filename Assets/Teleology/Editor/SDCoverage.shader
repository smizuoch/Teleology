Shader "Hidden/Teleology/Coverage"
{
    SubShader
    {
        Pass
        {
            ZWrite On
            ZTest LEqual
            Cull Off
            Blend Off
            CGPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            float4x4 _SDCoverageMVP;
            float _SDCoverageId;
            float4 vert(float4 v:POSITION):SV_POSITION {return mul(_SDCoverageMVP,v);}
            float frag():SV_Target {return _SDCoverageId;}
            ENDCG
        }
    }
    Fallback Off
}
