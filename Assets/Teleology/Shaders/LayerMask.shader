Shader "Teleology/Layer Visibility"
{
    Properties
    {
        _MainTex ("Static bounds",2D) = "black" {}
        [NoScaleOffset] _SDL0 ("Depth 64",2D)="black" {}
        [NoScaleOffset] _SDL1 ("Depth 32",2D)="black" {}
        [NoScaleOffset] _SDL2 ("Depth 16",2D)="black" {}
        [NoScaleOffset] _SDL3 ("Depth 8",2D)="black" {}
        _SDGroups ("Target layers",Float)=0
        _SDWalls ("Occluders",Float)=0
        _SDEye ("Eye and radius",Vector)=(0,0,0,0)
        _SDForward ("Forward and far",Vector)=(0,0,0,0)
        _SDNonce ("Sequence",Float)=0
    }
    SubShader
    {
        Pass
        {
            ZTest Always ZWrite Off Cull Off
            CGPROGRAM
            #pragma target 4.5
            #pragma shader_feature_local _ SD_LIVE
            #pragma vertex vert_img
            #pragma fragment frag
            #include "UnityCG.cginc"
            Texture2D<float4> _MainTex;
            float4 _SDEye, _SDForward;
            float _SDWalls, _SDGroups, _SDNonce;
            #if defined(SD_LIVE)
                #include "LiveDepth.cginc"
            #endif
            float4 Row(int i) {return _MainTex.Load(int3(i,0,0));}

            bool Blocked(float3 center,float3 halfBox,int first)
            {
                float3 origin=Row(first).xyz;
                float4 axisN=Row(first+3);
                float3 n=axisN.xyz;
                float3 e=_SDEye.xyz-origin;
                float r=_SDEye.w+0.015;
                float eyeZ=dot(n,e);
                float side=eyeZ<0 ? -1.0 : 1.0;
                float q=abs(eyeZ), t=-side*dot(n,center-origin);
                float hz=dot(abs(n),halfBox)+.015;
                [branch] if (!(q>r+max(.05,axisN.w) && t>hz+.02)) return false;
                float4 u=Row(first+1),v=Row(first+2);
                float3 f=_SDForward.xyz;
                float span=u.w+v.w;
                float distanceBound=length(e)+span+axisN.w;
                float pad=0.12*distanceBound+r+0.08;
                float z=dot(-e,f), reach=abs(dot(f,u.xyz))*u.w+abs(dot(f,v.xyz))*v.w+abs(dot(f,n))*axisN.w;
                if (!(z-reach>pad && z+reach+pad<_SDForward.w)) return false;
                if (!(axisN.w>0 || eyeZ-r>.08*(distanceBound+r))) return false;
                float2 eye=float2(dot(u.xyz,e),dot(v.xyz,e));
                float2 p=float2(dot(u.xyz,center-origin),dot(v.xyz,center-origin));
                float2 h=float2(dot(abs(u.xyz),halfBox),dot(abs(v.xyz),halfBox))+.015;
                float lo=(q-r)/(q-r+t+hz);
                float hi=(q+r)/(q+r+t-hz);
                // The wall intersection is a convex interpolation between eye and target.
                // Its box support function is convex in the interpolation weight.
                float2 a=abs(lerp(eye,p,lo))+lerp(r.xx,h,lo);
                float2 b=abs(lerp(eye,p,hi))+lerp(r.xx,h,hi);
                return all(max(a,b)<float2(u.w,v.w)-.025);
            }
            float4 frag(v2f_img input) : SV_Target
            {
                int index=(int)input.pos.x, groups=(int)_SDGroups, walls=(int)_SDWalls;
                uint width,height;
                _MainTex.GetDimensions(width,height);
                if(groups<1 || groups>9 || walls<1 || walls>128 || index>=groups ||
                   width!=2*groups+4*walls || height!=1 || abs(_SDEye.w-.85)>.001 ||
                   !(abs(dot(_SDForward.xyz,_SDForward.xyz)-1)<.002) || any(abs(_SDEye.xyz)>4096))
                    return float4(0,0,0,0);
                float3 c=Row(2*index).xyz, h=Row(2*index+1).xyz;
                #if defined(SD_LIVE)
                    if(!SDLiveValid()) return 0;
                    if(SDLiveBlocked(c,h)) return float4(1,1,_SDNonce,1);
                #endif
                bool hidden=false;
                [loop] for(int w=0;w<walls;w++)
                {
                    if(Blocked(c,h,2*groups+4*w)) {hidden=true;break;}
                }
                return float4(hidden?1:0,1,_SDNonce,1);
            }
            ENDCG
        }
    }
    Fallback Off
}
