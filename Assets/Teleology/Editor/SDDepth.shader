Shader "Hidden/Teleology/Validation Depth"
{
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        Pass
        {
            Cull Off ZWrite Off ZTest Always
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert_img
            #pragma fragment frag
            #include "UnityCG.cginc"
            UNITY_DECLARE_DEPTH_TEXTURE(_CameraDepthTexture);
            float frag(v2f_img input) : SV_Target
            {
                return SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture,input.uv);
            }
            ENDCG
        }
    }
    Fallback Off
}
