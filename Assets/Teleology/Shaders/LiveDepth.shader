Shader "Teleology/Live Depth"
{
    Properties
    {
        _MainTex ("Bounds or previous level",2D)="black" {}
        _SDEye ("Eye and radius",Vector)=(0,0,0,0)
        _SDForward ("Forward and far",Vector)=(0,0,0,0)
        _SDWalls ("Opaque rectangles",Float)=0
        _SDGroups ("Layer count",Float)=0
        _SDNonce ("Request token",Float)=0
    }
    SubShader
    {
        Pass
        {
            ZTest Always ZWrite Off Cull Off
            CGPROGRAM
            #pragma target 4.5
            #pragma vertex vert_img
            #pragma fragment frag
            #include "UnityCG.cginc"
            Texture2D<float4> _MainTex;
            float4 _SDEye,_SDForward;
            float _SDWalls,_SDGroups,_SDNonce;

            bool SDInsidePanel(float4 axis,float3 wall,float3 ray,float3 du,float3 dv,
                               float radius,float2 depths)
            {
                float d=dot(ray,axis.xyz);
                float spread=abs(dot(du,axis.xyz))+abs(dot(dv,axis.xyz))+.00001;
                float lo=d-spread,hi=d+spread;
                float left=lo*(lo<0 ? depths.y : depths.x);
                float right=hi*(hi<0 ? depths.x : depths.y);
                float offset=dot(wall,axis.xyz);
                float allowed=axis.w-radius;
                return left>offset-allowed && right<offset+allowed;
            }
            float4 frag(v2f_img i) : SV_Target
            {
                uint w,h;
                _MainTex.GetDimensions(w,h);
                int walls=(int)_SDWalls, groups=(int)_SDGroups;
                if (!(walls>=1 && walls<=128 && groups>=1 && groups<=9 &&
                      w==2*groups+4*walls && h==1 && all(i.pos.xy<64) &&
                      abs(_SDEye.w-.85)<.001 && all(abs(_SDEye.xyz)<4096) &&
                      abs(dot(_SDForward.xyz,_SDForward.xyz)-1)<.002 &&
                      _SDForward.w>.08 && (_SDNonce==0 || _SDNonce==1))) return 0;

                float3 f=normalize(_SDForward.xyz);
                float3 u=normalize(cross(abs(f.y)<.90 ? float3(0,1,0) : float3(0,0,1),f));
                float3 v=cross(f,u);
                float2 pos=i.pos.xy*(2.0/64.0)-1.0;
                float3 ray=f+u*pos.x+v*pos.y, du=u/64.0, dv=v/64.0;
                float radius=_SDEye.w+.015;
                float2 bound=abs(pos)+1.0/64.0;
                float rayBound=sqrt(1.0+dot(bound,bound));
                float angular=.12*rayBound+.0001;
                float2 best=0;
                [loop] for(int k=0;k<walls;k++)
                {
                    int b=2*groups+4*k;
                    float3 wall=_MainTex.Load(int3(b,0,0)).xyz-_SDEye.xyz;
                    float4 normal=_MainTex.Load(int3(b+3,0,0));
                    float distance=dot(wall,normal.xyz);
                    if (!(abs(distance)>radius+max(.05,normal.w))) continue;
                    if (!(normal.w>0 || distance<0)) continue;
                    float3 n=distance<0 ? -normal.xyz : normal.xyz;
                    float d=dot(n,ray), spread=abs(dot(n,du))+abs(dot(n,dv))+.00001;
                    if (!(d>spread+.0001)) continue;
                    if (normal.w<=0 && d-spread<=.08*rayBound) continue;
                    float2 depths=float2((abs(distance)-radius)/(d+spread),
                                         (abs(distance)+radius)/(d-spread));
                    float front=(abs(distance)-radius-normal.w)/(d+spread);
                    if (!(front*(1-angular)>.08 && depths.y*(1+angular)<_SDForward.w-.08)) continue;
                    if (best.y>0 && depths.y>=best.y) continue;
                    float4 a0=_MainTex.Load(int3(b+1,0,0));
                    [branch] if (!SDInsidePanel(a0,wall,ray,du,dv,radius,depths)) continue;
                    float4 a1=_MainTex.Load(int3(b+2,0,0));
                    if (SDInsidePanel(a1,wall,ray,du,dv,radius,depths))
                        best=depths+float2(-.002,.002);
                }
                return float4(best,_SDNonce,1);
            }
            ENDCG
        }
        Pass
        {
            ZTest Always ZWrite Off Cull Off
            CGPROGRAM
            #pragma target 4.5
            #pragma vertex vert_img
            #pragma fragment frag
            #include "UnityCG.cginc"
            Texture2D<float4> _MainTex;
            float _SDNonce;
            float4 frag(v2f_img i) : SV_Target
            {
                uint w,h;
                _MainTex.GetDimensions(w,h);
                int2 p=(int2)i.pos.xy*2;
                if (w!=h || (w!=64u && w!=32u && w!=16u) || any(p+1>=(int)w) ||
                    !(_SDNonce==0 || _SDNonce==1)) return 0;
                float4 a=_MainTex.Load(int3(p,0));
                float4 b=_MainTex.Load(int3(p+int2(1,0),0));
                float4 c=_MainTex.Load(int3(p+int2(0,1),0));
                float4 d=_MainTex.Load(int3(p+int2(1,1),0));
                if (!all(float4(a.w,b.w,c.w,d.w)==1) || !all(float4(a.z,b.z,c.z,d.z)==_SDNonce)) return 0;
                float4 lo=float4(a.x,b.x,c.x,d.x),hi=float4(a.y,b.y,c.y,d.y);
                if (!all(lo>=0) || !all(hi>=lo)) return 0;
                if (any(lo==0)) return float4(0,0,_SDNonce,1);
                return float4(min(min(a.x,b.x),min(c.x,d.x)),max(max(a.y,b.y),max(c.y,d.y)),_SDNonce,1);
            }
            ENDCG
        }
    }
    Fallback Off
}
