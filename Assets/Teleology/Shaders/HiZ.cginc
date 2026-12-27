#ifndef TELEOLOGY_HIZ_INCLUDED
#define TELEOLOGY_HIZ_INCLUDED
float4 _SDHEye, _SDHU, _SDHV, _SDHN;
Texture2D<float2> _SDHDepth;
#ifdef SD_GRID
float4 _SDHEye1,_SDHEye2,_SDHEye3;

void SDTestProbe(float3 eye,float4 probe,int slot,inout int selected,inout float nearest)
{
    float3 offset=eye-probe.xyz;
    float distanceSq=dot(offset,offset);
    if(probe.w>=.1 && probe.w<=4 && distanceSq<probe.w*probe.w && distanceSq<nearest)
    {
        nearest=distanceSq;
        selected=slot;
    }
}
int SDProbe(float3 eye)
{
    int selected=-1;
    float nearest=17;
    SDTestProbe(eye,_SDHEye,0,selected,nearest);
    SDTestProbe(eye,_SDHEye1,1,selected,nearest);
    SDTestProbe(eye,_SDHEye2,2,selected,nearest);
    SDTestProbe(eye,_SDHEye3,3,selected,nearest);
    return selected;
}
#endif

// Six 90-degree faces in a 4x2 atlas. Each RG pair encloses the axial depth
// of an opaque hit for EVERY ray in the tile from EVERY eye in the probe.
// Empty (0,0) propagates all the way up its branch, including tiny holes.
bool SDHiZValid()
{
    if(!(_SDHEye.w>0) || !any(_SDHalf.xyz>0) || any(_SDHalf.xyz<0)) return false;
    uint width,height,levels;
    _SDHDepth.GetDimensions(0,width,height,levels);
    #ifdef SD_GRID
    return width>=256u && width<=2048u && width==2u*height && width==_SDHU.w*8 &&
           _SDHV.w>=5 && _SDHV.w<=8 && levels==_SDHV.w+4 &&
           (width & (width-1u))==0u && (1u<<(uint)_SDHV.w)*8u==width;
    #else
    return width>=128u && width<=1024u && width==2u*height && width==(uint)_SDHU.w*4u &&
           levels==(uint)_SDHV.w+3u && (width & (width-1u))==0u && (1u<<(uint)_SDHV.w)*4u==width;
    #endif
}
// Coordinates are absolute in the six-face atlas. A matching rectangle
// and mip therefore imply the same texture addresses, even at face seams.
struct SDHiZQuery { int4 rect; int level; float2 z; };
#ifdef SD_GRID
void SDOffset(inout SDHiZQuery query,int slot)
{
    int size=(int)_SDHU.w>>query.level;
    int2 offset=int2(slot&1,slot>>1)*int2(4,2)*size;
    query.rect+=offset.xyxy;
}
#endif
bool SDHiZQueryAt(float3 d,float3 h,out SDHiZQuery query)
{
    query=(SDHiZQuery)0;
    float3 ad=abs(d);
    if(!all(ad<4096.0)) return false;
    // Face bases must agree with HiZMath.Axis.ForFace.
    int face;
    if(ad.x>ad.y && ad.x>ad.z)
    {
        face=d.x>0 ? 1 : 3;
        d=d.x>0 ? float3(-d.z,d.y,d.x) : float3(d.z,d.y,-d.x);
        h=h.zyx;
    }
    else if(ad.y>ad.z)
    {
        face=d.y>0 ? 4 : 5;
        d=d.y>0 ? float3(d.x,-d.z,d.y) : float3(d.x,d.z,-d.y);
        h=h.xzy;
    }
    else
    {
        face=d.z>0 ? 0 : 2;
        if(face==2) d.xz=-d.xz;
    }
    float z0=d.z-h.z,z1=d.z+h.z;
    if(!(z0>.02 && all(abs(d.xy)+h.xy<z0))) return false;
    float2 lo=d.xy-h.xy,hi=d.xy+h.xy;
    lo=.5+.5*min(lo/z0,lo/z1)-.00001;
    hi=.5+.5*max(hi/z0,hi/z1)+.00001;
    if(any(lo<=0) || any(hi>=1)) return false;
    float2 span=(hi-lo)*_SDHU.w;
    int mip=(int)ceil(log2(max(1.0,max(span.x,span.y))));
    if(mip<0 || mip>(int)_SDHV.w) return false;
    int size=(int)_SDHU.w>>mip;
    int2 a=(int2)floor(lo*size),b=(int2)floor(hi*size);
    if(any(b-a>1) || any(b>=size) || any(a<0)) return false;
    int2 tile=int2(face%4,face/4)*size;
    query.rect=int4(a+tile,b+tile);
    query.level=mip;
    query.z=float2(z0,z1);
    return true;
}
float2 SDHiZRead(SDHiZQuery query,float zLimit)
{
    int4 r=query.rect; int mip=query.level;
    float2 a=_SDHDepth.Load(int3(r.xy,mip));
    #ifndef SD_FIXED
    [branch] if (!(a.x>0) || a.y+.01>=zLimit || all(r.xy==r.zw)) return a;
    #endif
    float2 d=_SDHDepth.Load(int3(r.zw,mip));
    #ifndef SD_FIXED
    [branch] if (!(d.x>0) || d.y+.01>=zLimit || any(r.xy==r.zw)) return float2(min(a.x,d.x),max(a.y,d.y));
    #endif
    float2 b=_SDHDepth.Load(int3(r.zy,mip));
    #ifndef SD_FIXED
    [branch] if (!(b.x>0) || b.y+.01>=zLimit) return b;
    #endif
    float2 c=_SDHDepth.Load(int3(r.xw,mip));
    return float2(min(min(a.x,b.x),min(c.x,d.x)),max(max(a.y,b.y),max(c.y,d.y)));
}
bool SDHiZDepthHit(float2 depths,float2 z,float3 forward,float3 delta,float3x3 axes)
{
    if(!(depths.x>0 && depths.x<=depths.y && depths.y+.01<z.x)) return false;
    // Every hit must be beyond this camera's near clip. For any covered point
    // P, world hit = eye + (P-eye)*(hitDepth / dot(P-eye,faceForward)).
    float front=dot(forward,delta)-dot(abs(mul(forward,axes)),SD_BOUND)-.01;
    return depths.x*front>(_ProjectionParams.y+.01)*z.y;
}

#ifndef SD_PAIRED
bool SDHiZHidden(float3 centerWorld, float3x3 worldLinear)
{
    float3 eye=_WorldSpaceCameraPos;
    #ifdef SD_GRID
    int slot=SDProbe(eye);
    if(slot<0)return false;
    #else
    float3 offset=eye-_SDHEye.xyz;
    if(!(dot(offset,offset)<_SDHEye.w*_SDHEye.w)) return false;
    #endif
    if(!SDHiZValid()) return false;
    float3 delta=centerWorld-eye;
    float3x3 frame=float3x3(_SDHU.xyz,_SDHV.xyz,_SDHN.xyz);
    float3 h=SDWorldHalf(mul(frame,worldLinear))+.005;
    SDHiZQuery query;
    if(!SDHiZQueryAt(mul(frame,delta),h,query)) return false;
    #ifdef SD_GRID
    SDOffset(query,slot);
    #endif
    return SDHiZDepthHit(SDHiZRead(query,query.z.x),query.z,-UNITY_MATRIX_V[2].xyz,delta,worldLinear);
}
#endif
#endif
