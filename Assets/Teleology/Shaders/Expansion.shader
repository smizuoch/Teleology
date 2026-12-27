Shader "Teleology/GPU Expansion"
{
    Properties
    {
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
        [HideInInspector] _SDMetallic ("Metallic", Range(0,1)) = 0
        [HideInInspector] _SDSmoothness ("Smoothness", Range(0,1)) = 0.35
        [HideInInspector] _SDBias ("Volume normal bias", Float) = 0
        [HideInInspector] _SDPointShading ("Point light shading", Float) = 3
        [HideInInspector] _SDAdditive ("Additive", Float) = 0
        [HideInInspector] _SDStrength ("Light volume strength", Range(0,1)) = 1
        _MainTex ("Surface", 2D) = "white" {}
        [NoScaleOffset] _Rows ("Transform table", 2D) = "black" {}
        [NoScaleOffset] _SDPackets ("Packet bounds", 2D) = "black" {}
        [NoScaleOffset] _SDFaces ("Triangle data", 2D) = "black" {}
        [HideInInspector] _SDFaceCount ("Triangle count", Float) = 0
        _Color ("Tint", Color) = (1,1,1,1)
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
            #pragma target 5.0
            #pragma only_renderers d3d11
            #pragma vertex vert
            #pragma geometry geom
            #pragma fragment frag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #pragma shader_feature_local _ SD_PACKET_BOUNDS
            #pragma shader_feature_local _ SD_LOCAL
            #pragma shader_feature_local _ SD_PAIR SD_PAIR_DIFFUSE SD_PAIR_EXACT
            #pragma shader_feature_local _ SD_SOLID
            #pragma shader_feature_local _ SD_WALL
            #pragma shader_feature_local _ SD_MANY
            #pragma shader_feature_local _ SD_HIZ SD_HIZ_FIXED SD_HIZ_GRID SD_HIZ_GRID_FIXED
            #pragma shader_feature_local _ SD_LV SD_LV_SPECULAR
            #include "VisibilityVariants.cginc"
            #include "UnityCG.cginc"
            #if defined(SD_LV) || defined(SD_LV_SPECULAR)
                #define SD_LIT 1
                #include "SDNormals.cginc"
                #if defined(UNITY_INSTANCING_ENABLED) && defined(UNITY_INSTANCED_SH) && !defined(LIGHTMAP_ON)
                    #define SD_SH_INSTANCE 1
                #endif
            #endif
            #if defined(UNITY_STEREO_INSTANCING_ENABLED) && defined(SHADER_API_D3D11) && (defined(SD_PAIR) || defined(SD_PAIR_DIFFUSE) || defined(SD_PAIR_EXACT))
                #define SD_PAIRED 1
            #endif
            #if defined(SD_WALL) || defined(SD_HIZ)
                #include "Wall.cginc"
            #else
                float4 _SDCenter, _SDHalf;
            #endif

            #ifdef SD_PAIRED
                #include "StereoOcclusion.cginc"
                #if defined(SD_PAIR_EXACT) && defined(SD_LV) && !defined(SD_LV_SPECULAR)
                    #define SD_EXACT_LIGHT 1
                    #include "StereoLight.cginc"
                #endif
                #if defined(SD_PAIR_DIFFUSE) && defined(SD_LV) && !defined(UNITY_COLORSPACE_GAMMA)
                    #define SD_VERTEX_LIGHT 1
                    #if defined(SHADER_STAGE_GEOMETRY)
                        #include "SDLight.cginc"
                    #endif
                #endif
            #endif
            Texture2D<float4> _Rows, _SDFaces;
            #if !defined(SD_LIT) && (defined(FOG_LINEAR) || defined(FOG_EXP) || defined(FOG_EXP2))
                #define SD_UNLIT_FOG 1
                #define SD_TRANSFER_FOG(o) { UNITY_CALC_FOG_FACTOR(o.pos.z); o.fogCoord.x=unityFogFactor; }
            #else
                #define SD_TRANSFER_FOG(o) UNITY_TRANSFER_FOG(o,o.pos)
            #endif
            sampler2D _MainTex;
            float4 _Color, _MainTex_ST;
            float _SDFaceCount;

            struct Attributes
            {
                float4 vertex : POSITION;
                float3 code : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Packet
            {
                float4 pos : SV_POSITION;
                float4 x : TEXCOORD0;
                float4 y : TEXCOORD1;
                float4 z : TEXCOORD2;
                nointerpolation uint2 range : TEXCOORD3;
                #if defined(SD_SOLID) && !defined(SD_LOCAL)
                    float3 tint : TEXCOORD4;
                #endif
                #ifdef SD_PAIRED
                    float2 eyes : TEXCOORD5;
                    #ifdef SD_EXACT_LIGHT
                        nointerpolation uint2 routes : TEXCOORD6;
                        float3 l0 : TEXCOORD7;
                        float3 lr : TEXCOORD8;
                        float3 lg : TEXCOORD9;
                        float3 lb : TEXCOORD10;
                        float3 lightCenter : TEXCOORD11;
                        float3 lightHalf : TEXCOORD12;
                    #endif
                #else
                    UNITY_VERTEX_OUTPUT_STEREO_EYE_INDEX
                #endif
                #ifdef SD_SH_INSTANCE
                    nointerpolation uint shIndex : TEXCOORD13;
                #endif
            };
            struct Surface
            {
                float4 pos : SV_POSITION;
                #ifdef SD_SOLID
                    float3 tint : COLOR0;
                #else
                    float2 uv : TEXCOORD0;
                #endif
                #if defined(SD_VERTEX_LIGHT)
                    float3 irradiance : TEXCOORD2;
                #elif defined(SD_LIT)
                    float3 ws : TEXCOORD2;
                    float3 normalWS : TEXCOORD3;
                    #ifdef SD_EXACT_LIGHT
                        nointerpolation uint route : TEXCOORD4;
                        nointerpolation float3 diffuse : TEXCOORD5;
                        nointerpolation float3 lightCenter : TEXCOORD6;
                        nointerpolation float3 lightHalf : TEXCOORD7;
                    #endif
                    #ifdef SD_SH_INSTANCE
                        nointerpolation uint shIndex : TEXCOORD8;
                    #endif
                #endif
                // 72 * 14 = 1008 scalars at worst (SM5 limit 1024). For lit
                // solid colors, recover clip z from interpolated ws instead.
                #if defined(SD_PAIRED) && defined(SD_LIT) && defined(SD_SOLID) && !defined(SD_VERTEX_LIGHT)
                    #define SD_FOG_WS 1
                #else
                    UNITY_FOG_COORDS(1)
                #endif
                UNITY_VERTEX_OUTPUT_STEREO
            };

            #ifdef SD_PACKET_BOUNDS
                Texture2D<float4> _SDPackets;
                void SDBounds(uint id,uint total,inout float3 center,inout float3 extent)
                {
                    uint width,height;
                    _SDPackets.GetDimensions(width,height);
                    uint count=(total+11u)/12u;
                    if(width!=min(64u,count)*2u || height!=(count+63u)/64u)return;
                    int3 a=int3((id&63u)*2u,id>>6,0);
                    float4 c=_SDPackets.Load(a);
                    float4 h=_SDPackets.Load(a+int3(1,0,0));
                    if(c.w==id+1u && h.w==total && all(abs(c.xyz)<1e7) && all(h.xyz>0) && all(h.xyz<1e7))
                    {
                        center=c.xyz;
                        extent=h.xyz;
                    }
                }
            #endif

            bool Outside(float4 clip, float3x3 axes, float4x4 viewProjection, float3 h)
            {
                float4x3 vp=(float4x3)viewProjection;
                float4x3 b=mul(vp,axes);
                float4 r=float4(dot(abs(b[0]),h),dot(abs(b[1]),h),dot(abs(b[2]),h),dot(abs(b[3]),h));
                float margin=0.005+0.00002*(abs(clip.w)+r.w);
                return any(abs(clip.xyz)>clip.w+r.w+r.xyz+margin);
            }
            Packet vert(Attributes input)
            {
                Packet o;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_OUTPUT(Packet,o);
                #ifdef SD_PAIRED
                    o.pos=float4(0,0,0.5,1);
                    [branch] if (unity_StereoEyeIndex!=0u) return o;
                #else
                    UNITY_INITIALIZE_OUTPUT_STEREO_EYE_INDEX(o);
                #endif
                uint3 code=(uint3)round(input.code);
                uint first=12u*(code.y+256u*code.z);
                uint total=(uint)_SDFaceCount;
                if (first>=total) return o;
                float4x4 world=unity_ObjectToWorld;
                #ifndef SD_LOCAL
                    float4x4 slot=float4x4(_Rows.Load(int3(0,code.x,0)),
                                           _Rows.Load(int3(1,code.x,0)),
                                           _Rows.Load(int3(2,code.x,0)),float4(0,0,0,1));
                    world=mul(world,slot);
                #endif
                float3 center=mul(world,float4(_SDCenter.xyz,1)).xyz;
                float3x3 axes=(float3x3)world;
                float3 cullCenter=center, extent=_SDHalf.xyz;
                float3x3 occlusionAxes=axes;
                #ifdef SD_PACKET_BOUNDS
                    float3 localCenter=_SDCenter.xyz;
                    SDBounds(first/12u,total,localCenter,extent);
                    cullCenter=mul(world,float4(localCenter,1)).xyz;
                    occlusionAxes=float3x3(axes[0]*extent,axes[1]*extent,axes[2]*extent);
                #endif
                #ifdef SD_PAIRED
                    float4 lc=mul(unity_StereoMatrixVP[0],float4(cullCenter,1));
                    float4 rc=mul(unity_StereoMatrixVP[1],float4(cullCenter,1));
                    float2 keep=1;
                    [branch] if (any(abs(lc.xyz)>lc.w))
                        keep.x=Outside(lc,axes,unity_StereoMatrixVP[0],extent) ? 0 : 1;
                    [branch] if (any(abs(rc.xyz)>rc.w))
                        keep.y=Outside(rc,axes,unity_StereoMatrixVP[1],extent) ? 0 : 1;
                    if (!any(keep)) return o;
                    o.eyes=SDOcclusionPair(cullCenter,occlusionAxes,keep);
                    if (!any(o.eyes)) return o;
                    #if defined(SD_EXACT_LIGHT) && defined(SHADER_STAGE_VERTEX)
                        o.lightCenter=center;
                        float3x3 extentAxes=float3x3(abs(axes[0]),abs(axes[1]),abs(axes[2]));
                        o.lightHalf=mul(extentAxes,abs(_SDHalf.xyz))+.002+abs(center)*.00001;
                        SDPrepareLight(center,o.lightHalf,o.routes,o.l0,o.lr,o.lg,o.lb);
                    #endif
                #else
                    o.pos=mul(UNITY_MATRIX_VP,float4(cullCenter,1));
                    [branch] if (any(abs(o.pos.xyz)>o.pos.w))
                        if (Outside(o.pos,axes,UNITY_MATRIX_VP,extent)) return o;
                    #if defined(SD_HIZ) || defined(SD_WALL)
                        if (SDReject(cullCenter,occlusionAxes)) return o;
                    #endif
                #endif
                o.x=world[0]; o.y=world[1]; o.z=world[2];
                o.range=uint2(first,min(first+12u,total));
                #ifdef SD_SH_INSTANCE
                    o.shIndex=unity_InstanceID;
                #endif
                #if defined(SD_SOLID) && !defined(SD_LOCAL)
                    o.tint=_Rows.Load(int3(3,code.x,0)).rgb;
                    #ifndef UNITY_COLORSPACE_GAMMA
                        o.tint=float3(GammaToLinearSpaceExact(o.tint.r),GammaToLinearSpaceExact(o.tint.g),GammaToLinearSpaceExact(o.tint.b));
                    #endif
                #endif
                return o;
            }

            #if defined(SD_EXACT_LIGHT) || (defined(SD_PAIRED) && defined(SD_SH_INSTANCE) && !defined(SD_VERTEX_LIGHT))
                #define SD_SPLIT_GS 1
                // Two disjoint batches of six, each emitted to BOTH eyes.
                // Keeps flat metadata under the GS limit (36 * 25 <= 1024).
                [instance(2)]
                [maxvertexcount(36)]
            #elif defined(SD_PAIRED)
                [maxvertexcount(72)]
            #else
                [maxvertexcount(36)]
            #endif
            void geom(point Packet batch[1],
                      #ifdef SD_SPLIT_GS
                          uint part : SV_GSInstanceID,
                      #endif
                      inout TriangleStream<Surface> stream)
            {
                Packet p=batch[0];
                if (p.range.y==0u) return;
                #ifdef SD_SPLIT_GS
                    p.range.x+=6u*part;
                    p.range.y=min(p.range.y,p.range.x+6u);
                    if(p.range.x>=p.range.y) return;
                #endif
                #ifndef SD_PAIRED
                    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(p);
                #endif
                Surface o;
                UNITY_INITIALIZE_OUTPUT(Surface,o);
                #ifdef SD_EXACT_LIGHT
                    o.lightCenter=p.lightCenter;
                    o.lightHalf=p.lightHalf;
                #endif
                #ifdef SD_SH_INSTANCE
                    #ifdef SD_VERTEX_LIGHT
                        unity_InstanceID=p.shIndex;
                    #else
                        o.shIndex=p.shIndex;
                    #endif
                #endif
                #ifndef SD_PAIRED
                    UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                #endif
                #ifdef SD_SOLID
                    #ifdef SD_LOCAL
                        o.tint=_Color.rgb;
                    #else
                        o.tint=p.tint;
                    #endif
                #endif
                #if defined(SD_LIT)
                    float3x3 normalFrame=SDNormalFrame(float3x3(p.x.xyz,p.y.xyz,p.z.xyz));
                #endif
                [loop] for (uint face=p.range.x;face<p.range.y;face++)
                {
                    #if defined(SD_LIT)
                        uint2 baseTexel=uint2((face&63u)*6u,face>>6);
                    #else
                        uint2 baseTexel=uint2((face&63u)*4u,face>>6);
                    #endif
                    #if !defined(SD_SOLID) && !defined(SD_LIT)
                        float3 v=_SDFaces.Load(int3(baseTexel+uint2(3,0),0)).xyz;
                    #endif
                    #ifdef SD_PAIRED
                        Surface corner[3];
                    #endif
                    [unroll] for (uint k=0u;k<3u;k++)
                    {
                        float4 data=_SDFaces.Load(int3(baseTexel+uint2(k,0),0));
                        float4 q=float4(data.xyz,1);
                        float3 ws=float3(dot(p.x,q),dot(p.y,q),dot(p.z,q));
                        #ifdef SD_PAIRED
                            o.pos=float4(ws,1);
                        #else
                            o.pos=mul(UNITY_MATRIX_VP,float4(ws,1));
                        #endif
                        #if defined(SD_LIT)
                            float4 nv=_SDFaces.Load(int3(baseTexel+uint2(3u+k,0),0));
                            float3 n=SDApplyNormal(normalFrame,nv.xyz);
                            #if defined(SD_VERTEX_LIGHT)
                                #if defined(SHADER_STAGE_GEOMETRY)
                                    o.irradiance=SDLight(float3(1,1,1),ws,n);
                                #endif
                            #else
                                o.ws=ws;
                                o.normalWS=n;
                            #endif
                        #endif
                        #ifndef SD_SOLID
                            #if defined(SD_LIT)
                                float2 uv=float2(data.w,nv.w);
                            #else
                                float2 uv=float2(data.w,v[k]);
                            #endif
                            o.uv=TRANSFORM_TEX(uv,_MainTex);
                        #endif
                        #ifdef SD_PAIRED
                            corner[k]=o;
                        #else
                            SD_TRANSFER_FOG(o);
                            stream.Append(o);
                        #endif
                    }
                    #ifdef SD_PAIRED
                        #if defined(SD_EXACT_LIGHT) && defined(SHADER_STAGE_GEOMETRY)
                            float3 rgb;
                            uint route=SDResolveLight(p.routes,p.l0,p.lr,p.lg,p.lb,
                                corner[0].normalWS,corner[1].normalWS,corner[2].normalWS,rgb);
                        #endif
                        [unroll] for (uint eye=0u;eye<2u;eye++)
                        {
                            [branch] if (p.eyes[eye]>0.5)
                            {
                                [unroll] for (uint j=0u;j<3u;j++)
                                {
                                    Surface vtx=corner[j];
                                    #if defined(SD_EXACT_LIGHT) && defined(SHADER_STAGE_GEOMETRY)
                                        vtx.route=route;
                                        vtx.diffuse=rgb;
                                    #endif
                                    vtx.pos=mul(unity_StereoMatrixVP[eye],vtx.pos);
                                    vtx.stereoTargetEyeIndex=eye;
                                    #ifndef SD_FOG_WS
                                        SD_TRANSFER_FOG(vtx);
                                    #endif
                                    stream.Append(vtx);
                                }
                                stream.RestartStrip();
                            }
                        }
                    #else
                        stream.RestartStrip();
                    #endif
                }
            }

            #if defined(SD_LIT) && !defined(SD_VERTEX_LIGHT) && defined(SHADER_STAGE_FRAGMENT)
                #include "SDLight.cginc"
            #endif
            fixed4 frag(Surface i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                #ifdef SD_SOLID
                    fixed4 c=fixed4(i.tint.rgb,1);
                #else
                    fixed4 c=tex2D(_MainTex,i.uv);
                #endif
                #if defined(SD_SH_INSTANCE) && !defined(SD_VERTEX_LIGHT) && defined(SHADER_STAGE_FRAGMENT)
                    unity_InstanceID=i.shIndex;
                #endif
                #if defined(SD_EXACT_LIGHT) && defined(SHADER_STAGE_FRAGMENT)
                    uint route=all(abs(i.ws-i.lightCenter)<=i.lightHalf) ? i.route : 0u;
                    c.rgb=SDLight(c.rgb,i.ws,i.normalWS,route,i.diffuse);
                #elif defined(SD_LIT) && !defined(SD_VERTEX_LIGHT) && defined(SHADER_STAGE_FRAGMENT)
                    c.rgb=SDLight(c.rgb,i.ws,i.normalWS);
                #endif
                #ifdef SD_VERTEX_LIGHT
                    c.rgb*=i.irradiance;
                #endif
                #if defined(SD_UNLIT_FOG)
                    UNITY_FOG_LERP_COLOR(c,unity_FogColor,i.fogCoord.x);
                #elif defined(SD_FOG_WS)
                    #if defined(FOG_LINEAR) || defined(FOG_EXP) || defined(FOG_EXP2)
                        float fogZ=dot(UNITY_MATRIX_VP[2],float4(i.ws,1));
                        UNITY_APPLY_FOG(fogZ,c);
                    #endif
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
