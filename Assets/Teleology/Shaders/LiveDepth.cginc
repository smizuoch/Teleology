#ifndef TELEOLOGY_LIVE_DEPTH_INCLUDED
#define TELEOLOGY_LIVE_DEPTH_INCLUDED
Texture2D<float4> _SDL0,_SDL1,_SDL2,_SDL3;
float4 SDReadLevel(int level,int2 p)
{
    if(level==0) return _SDL0.Load(int3(p,0));
    if(level==1) return _SDL1.Load(int3(p,0));
    if(level==2) return _SDL2.Load(int3(p,0));
    return _SDL3.Load(int3(p,0));
}

// The caller must reject the whole request on an interrupted blit sequence,
// even when a fallback test could have classified a particular layer.
bool SDLiveValid()
{
    uint w,h;
    _SDL0.GetDimensions(w,h); if(w!=64 || h!=64) return false;
    _SDL1.GetDimensions(w,h); if(w!=32 || h!=32) return false;
    _SDL2.GetDimensions(w,h); if(w!=16 || h!=16) return false;
    _SDL3.GetDimensions(w,h); if(w!=8 || h!=8) return false;
    float4 a=_SDL0.Load(int3(0,0,0)), b=_SDL1.Load(int3(0,0,0));
    float4 c=_SDL2.Load(int3(0,0,0)), d=_SDL3.Load(int3(0,0,0));
    return (_SDNonce==0 || _SDNonce==1) && all(float4(a.z,b.z,c.z,d.z)==_SDNonce)
           && all(float4(a.w,b.w,c.w,d.w)==1);
}

bool SDLiveBlocked(float3 worldCenter,float3 worldExtents)
{
    if (!all(worldExtents>=0) || !(abs(_SDEye.w-.85)<.001 && _SDForward.w>.08 &&
        (_SDNonce==0 || _SDNonce==1) && abs(dot(_SDForward.xyz,_SDForward.xyz)-1)<.002)) return false;

    float3 f=normalize(_SDForward.xyz);
    float3 u=normalize(cross(abs(f.y)<.90 ? float3(0,1,0) : float3(0,0,1),f));
    float3 v=cross(f,u), delta=worldCenter-_SDEye.xyz;
    float3 c=float3(dot(u,delta),dot(v,delta),dot(f,delta));
    float3 extent=float3(dot(abs(u),worldExtents),dot(abs(v),worldExtents),
                        dot(abs(f),worldExtents))+(_SDEye.w+.015);
    float z0=c.z-extent.z,z1=c.z+extent.z;
    if (!(z0>.08 && all(abs(c.xy)+extent.xy<z0))) return false;
    float2 lo=c.xy-extent.xy,hi=c.xy+extent.xy;
    lo=.5+.5*min(lo/z0,lo/z1)-.00002;
    hi=.5+.5*max(hi/z0,hi/z1)+.00002;
    if (!all(lo>0) || !all(hi<1)) return false;
    float2 size=(hi-lo)*64;
    int level=(int)clamp(ceil(log2(max(1.0,max(size.x,size.y)))),0.0,3.0);
    int n=64>>level;
    int2 a=(int2)floor(lo*n),b=(int2)floor(hi*n);
    if(any(a<0) || any(b>=n) || any(b<a) || any(b-a>=4)) return false;
    [loop] for(int y=a.y;y<=b.y;y++) [loop] for(int x=a.x;x<=b.x;x++)
    {
        float4 s=SDReadLevel(level,int2(x,y));
        if(!(s.w==1 && s.z==_SDNonce && s.x>.08 && s.y>=s.x && s.y+.015<z0 &&
             s.y<_SDForward.w-.08)) return false;
    }
    return true;
}
#endif
