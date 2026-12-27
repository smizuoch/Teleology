Shader "Teleology/Moving Unlit"
{
    Properties
    {
        [HideInInspector] _SDOrigin ("Wall center",Vector) = (0,0,0,0)
        [HideInInspector] _SDNormal ("Wall normal",Vector) = (0,0,0,0)
        [HideInInspector] _SDU ("Wall tangent",Vector) = (0,0,0,0)
        [HideInInspector] _SDV ("Wall bitangent",Vector) = (0,0,0,0)
        [HideInInspector] _SDCenter ("Mesh center",Vector) = (0,0,0,0)
        [HideInInspector] _SDHalf ("Mesh extents",Vector) = (0,0,0,0)
        [HideInInspector] _SDStockFog ("Match built-in Unlit vertex fog",Float) = 1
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
        [HideInInspector] _SDMetallic ("Metallic", Range(0,1)) = 0
        [HideInInspector] _SDSmoothness ("Smoothness", Range(0,1)) = 0.35
        [HideInInspector] _SDBias ("Volume normal bias", Float) = 0
        [HideInInspector] _SDPointShading ("Point light shading", Float) = 3
        [HideInInspector] _SDAdditive ("Additive", Float) = 0
        [HideInInspector] _SDStrength ("Light volume strength", Range(0,1)) = 1
        _MainTex ("Surface", 2D) = "white" {}
        _Color ("Color", Color) = (1,1,1,1)
    }
    SubShader
    {
        Tags { "Queue"="Geometry" "RenderType"="Opaque" "DisableBatching"="True" }
        Pass
        {
            Tags { "LightMode"="ForwardBase" }
            Cull Back
            ZWrite On
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #pragma multi_compile_fog
            #pragma shader_feature_local _ SD_SOLID
            #pragma multi_compile_instancing
            #pragma shader_feature_local _ SD_WALL
            #pragma shader_feature_local _ SD_MANY
            #pragma shader_feature_local _ SD_HIZ SD_HIZ_FIXED SD_HIZ_GRID SD_HIZ_GRID_FIXED
            #pragma require integers 2darray : SD_HIZ SD_HIZ_FIXED SD_HIZ_GRID SD_HIZ_GRID_FIXED
            #pragma shader_feature_local _ SD_LV SD_LV_SPECULAR
            #pragma target 4.5 SD_LV SD_LV_SPECULAR
            #include "VisibilityVariants.cginc"
            #include "OpaqueUnlit.cginc"
            ENDCG
        }
    }
    Fallback Off
}
