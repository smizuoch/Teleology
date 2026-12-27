Shader "Hidden/Teleology/LabDifference"
{
    Properties { _MainTex ("Reference",2D)="black" {} _Other ("Candidate",2D)="black" {} }
    SubShader
    {
        Pass
        {
            ZTest Always ZWrite Off Cull Off
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"
            sampler2D _MainTex,_Other;
            float4 frag(v2f_img i):SV_Target
            {
                float3 d=abs(tex2D(_MainTex,i.uv).rgb-tex2D(_Other,i.uv).rgb);
                return float4(saturate(4*d),1);
            }
            ENDCG
        }
    }
    Fallback Off
}
