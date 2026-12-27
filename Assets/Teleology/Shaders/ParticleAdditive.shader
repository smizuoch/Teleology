// Teleology adaptation of GPU Particle Volumes 1.1.0 by RED_SIM.
// See ../GPUParticleVolumes-LICENSE.txt. This is a separate point-input shader.
Shader "Teleology/Particles/Simple Additive"
{
    Properties {
        [HDR] _Color ("Color", Color) = (1,1,1,1)
        _MainTex ("Texture", 2D) = "white" {}
        _DrawDistance ("Draw distance", Float) = 20
        _Size ("Particle Size", Float)  = 0.01
        _SizeRandomize ("Particle Size Randomize", Range(0,1))  = 0.75
        _Amplitude ("Amplitude", Float) = 1
        _Frequency ("Frequency", Float) = 1
        _EdgeFade ("Edge Fade", Range(0,1)) = 0.015
        _VisibleAmount ("Visible Amount", Range(0,1)) = 1
        _ClipBrightness ("Clip Brightness", Float) = 1.5
        [Toggle(SNOW_USE_LIGHTVOLUMES)] _UseLightVolumes ("Use Light Volumes", Float) = 1
        [HideInInspector] _SDOrigin ("Wall center",Vector) = (0,0,0,0)
        [HideInInspector] _SDNormal ("Wall normal",Vector) = (0,0,0,0)
        [HideInInspector] _SDU ("Wall tangent",Vector) = (0,0,0,0)
        [HideInInspector] _SDV ("Wall bitangent",Vector) = (0,0,0,0)
        [HideInInspector] _SDCenter ("Mesh center",Vector) = (0,0,0,0)
        [HideInInspector] _SDHalf ("Unit bound",Vector) = (1,1,1,0)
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
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" "DisableBatching"="True" }
        LOD 100
        Pass
        {
            Tags { "LightMode"="ForwardBase" }
            Blend One One
            ZWrite Off
            ZTest LEqual
            Cull Off
            CGPROGRAM
            #pragma target 5.0
            #pragma only_renderers d3d11
            #pragma vertex vert
            #pragma geometry geom
            #pragma fragment frag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #pragma shader_feature_local _ SD_PARTICLE_IDS
            #pragma multi_compile_local __ SNOW_USE_LIGHTVOLUMES
            #pragma shader_feature_local _ SD_WALL
            #pragma shader_feature_local _ SD_MANY
            #pragma shader_feature_local _ SD_HIZ SD_HIZ_FIXED SD_HIZ_GRID SD_HIZ_GRID_FIXED
            #define SD_PARTICLE_ADD 1
            #include "VisibilityVariants.cginc"
            #include "Particle.cginc"
            ENDCG
        }
    }
    Fallback Off
}
