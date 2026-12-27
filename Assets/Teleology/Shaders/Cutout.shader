Shader "Teleology/Unlit Transparent Cutout"
{
    Properties
    {
        _MainTex ("Surface (RGB) Alpha (A)", 2D) = "white" {}
        _Cutoff ("Alpha cutoff", Range(0,1)) = 0.5
        [HideInInspector] _SDOrigin ("Wall center",Vector) = (0,0,0,0)
        [HideInInspector] _SDNormal ("Wall normal",Vector) = (0,0,0,0)
        [HideInInspector] _SDU ("Wall tangent",Vector) = (0,0,0,0)
        [HideInInspector] _SDV ("Wall bitangent",Vector) = (0,0,0,0)
        [HideInInspector] _SDCenter ("Mesh center",Vector) = (0,0,0,0)
        [HideInInspector] _SDHalf ("Mesh extents",Vector) = (0,0,0,0)
        [NoScaleOffset] _SDHDepth ("HiZ", 2D) = "black" {}
        [HideInInspector] _SDHEye ("HEye", Vector) = (0,0,0,0)
        [HideInInspector] _SDHEye1 ("HEye1", Vector) = (0,0,0,0)
        [HideInInspector] _SDHEye2 ("HEye2", Vector) = (0,0,0,0)
        [HideInInspector] _SDHEye3 ("HEye3", Vector) = (0,0,0,0)
        [HideInInspector] _SDHU ("HU", Vector) = (0,0,0,0)
        [HideInInspector] _SDHV ("HV", Vector) = (0,0,0,0)
        [HideInInspector] _SDHN ("HN", Vector) = (0,0,0,0)
        [HideInInspector] _SDCount ("Count", Vector) = (0,0,0,0)
        [HideInInspector] _SDOrigin1 ("Origin1", Vector) = (0,0,0,0)
        [HideInInspector] _SDU1 ("U1", Vector) = (0,0,0,0)
        [HideInInspector] _SDV1 ("V1", Vector) = (0,0,0,0)
        [HideInInspector] _SDNormal1 ("Normal1", Vector) = (0,0,0,0)
        [HideInInspector] _SDOrigin2 ("Origin2", Vector) = (0,0,0,0)
        [HideInInspector] _SDU2 ("U2", Vector) = (0,0,0,0)
        [HideInInspector] _SDV2 ("V2", Vector) = (0,0,0,0)
        [HideInInspector] _SDNormal2 ("Normal2", Vector) = (0,0,0,0)
        [HideInInspector] _SDOrigin3 ("Origin3", Vector) = (0,0,0,0)
        [HideInInspector] _SDU3 ("U3", Vector) = (0,0,0,0)
        [HideInInspector] _SDV3 ("V3", Vector) = (0,0,0,0)
        [HideInInspector] _SDNormal3 ("Normal3", Vector) = (0,0,0,0)
    }
    SubShader
    {
        Tags { "Queue"="AlphaTest" "RenderType"="TransparentCutout" "IgnoreProjector"="True" "DisableBatching"="True" }
        LOD 100
        Pass
        {
            Cull Back
            ZWrite On
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #pragma shader_feature_local _ SD_WALL
            #pragma shader_feature_local _ SD_MANY
            #pragma shader_feature_local _ SD_HIZ SD_HIZ_FIXED SD_HIZ_GRID SD_HIZ_GRID_FIXED
            #pragma require integers 2darray : SD_HIZ SD_HIZ_FIXED SD_HIZ_GRID SD_HIZ_GRID_FIXED
            #define SD_CUTOUT 1
            #include "VisibilityVariants.cginc"
            #include "AlphaUnlit.cginc"
            ENDCG
        }
    }
    Fallback Off
}
