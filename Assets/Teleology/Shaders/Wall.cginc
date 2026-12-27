#ifndef TELEOLOGY_WALL_INCLUDED
#define TELEOLOGY_WALL_INCLUDED
#if defined(SD_WALL)
float4 _SDOrigin, _SDU, _SDV, _SDNormal;
#endif
float4 _SDCenter, _SDHalf;
#if defined(SD_PACKET_BOUNDS)
    #define SD_BOUND float3(1,1,1)
#else
    #define SD_BOUND _SDHalf.xyz
#endif
float _VRChatCameraMode, _VRChatMirrorMode, _VRChatFaceMirrorMode;

bool SDBypassOcclusion()
{
    return _VRChatCameraMode!=0 || _VRChatMirrorMode!=0 || _VRChatFaceMirrorMode!=0 || unity_OrthoParams.w!=0;
}
float3 SDWorldHalf(float3x3 axes)
{
    return float3(dot(abs(axes[0]),SD_BOUND),
                   dot(abs(axes[1]),SD_BOUND),
                   dot(abs(axes[2]),SD_BOUND));
}

#if defined(SD_WALL) && defined(SD_MANY)
float4 _SDCount;
float4 _SDOrigin1,_SDNormal1,_SDU1,_SDV1;
float4 _SDOrigin2,_SDNormal2,_SDU2,_SDV2;
float4 _SDOrigin3,_SDNormal3,_SDU3,_SDV3;
#endif

#if defined(SD_HIZ)
    #include "HiZ.cginc"
#endif

#if defined(SD_WALL)
// Origin.w = 0 retains the original two-sided cube mode. Positive selects
// an inscribed opaque front-face patch. Negative is an editor certificate.
bool SDCertified(float3 eye,float3 forward,float3 delta,float3 h,
                 float4 eyeBox,float4 objectBox,float4 extent)
{
    if(!(eyeBox.w<-.5 && objectBox.w>.03 && objectBox.w<=4 &&
         extent.w>0 && extent.w<1 && all(extent.xyz>0) &&
         all(_SDHalf.xyz>=0) && any(_SDHalf.xyz>0))) return false;
    if(!all(abs(eye-eyeBox.xyz)<objectBox.w-.003)) return false;
    if(!all(abs((eye+delta)-objectBox.xyz)+h+.003 < extent.xyz)) return false;
    float front=dot(forward,delta)-dot(abs(forward),h)-.005;
    return front*extent.w>_ProjectionParams.y+.015;
}

bool SDPanelCross(float3 wall,float3 forward,float3 delta,
                  float4 origin,float4 normal,float4 u,float4 v,out float2 z)
{
    float w=dot(normal.xyz,wall), d=dot(normal.xyz,delta);
    z=abs(float2(w,d));
    [branch] if(w*d<=0 || z.x<=normal.w+.01 || z.y<=z.x+.01) return false;
    float front=dot(forward,wall)-abs(dot(forward,u.xyz))*u.w-abs(dot(forward,v.xyz))*v.w;
    if(front-abs(dot(forward,normal.xyz))*normal.w<=_ProjectionParams.y+.01) return false;
    if(origin.w>.5 && !(-w>.05 && -w>.08*(length(wall)+u.w+v.w))) return false;
    return true;
}
bool SDPanelHit(float3 wall,float3 delta,float3 h,float2 z,float4 u,float4 v)
{
    float q=z.x, d=z.y;
    if(d-h.z<=q+.01) return false;
    float2 W=float2(dot(u.xyz,wall),dot(v.xyz,wall));
    float2 D=float2(dot(u.xyz,delta),dot(v.xyz,delta));
    float2 worst=abs(q*D-W*d)+q*h.xy+abs(W)*h.z;
    return all(worst<(float2(u.w,v.w)-.01)*(d-h.z));
}

#ifndef SD_PAIRED
bool SDPanel(float3 eye,float3 forward,float3 delta,float3x3 axes,
             float4 origin,float4 normal,float4 u,float4 v)
{
    [branch] if(origin.w<-.5)
        return SDCertified(eye,forward,delta,SDWorldHalf(axes),origin,normal,u);
    float2 z;
    float3 wall=origin.xyz-eye;
    [branch] if(!SDPanelCross(wall,forward,delta,origin,normal,u,v,z)) return false;
    float3 h=SDWorldHalf(mul(float3x3(u.xyz,v.xyz,normal.xyz),axes));
    return SDPanelHit(wall,delta,h,z,u,v);
}
bool SDHidden(float3 centerWorld, float3x3 worldLinear)
{
    float3 eye=_WorldSpaceCameraPos, delta=centerWorld-eye;
    if(any(abs(eye)>4096.0) || any(abs(delta)>4096.0)) return false;
    float3 forward=-UNITY_MATRIX_V[2].xyz;
    if(SDPanel(eye,forward,delta,worldLinear,_SDOrigin,_SDNormal,_SDU,_SDV)) return true;
    #if defined(SD_MANY)
        [branch] if(!(_SDCount.x>1.5)) return false;
        if(SDPanel(eye,forward,delta,worldLinear,_SDOrigin1,_SDNormal1,_SDU1,_SDV1)) return true;
        [branch] if(!(_SDCount.x>2.5)) return false;
        if(SDPanel(eye,forward,delta,worldLinear,_SDOrigin2,_SDNormal2,_SDU2,_SDV2)) return true;
        [branch] if(!(_SDCount.x>3.5)) return false;
        if(SDPanel(eye,forward,delta,worldLinear,_SDOrigin3,_SDNormal3,_SDU3,_SDV3)) return true;
    #endif
    return false;
}
#endif
#endif

#ifndef SD_PAIRED
bool SDReject(float3 center,float3x3 axes)
{
    if(SDBypassOcclusion() || abs(UNITY_MATRIX_P[3][3])>.00001 ||
       any(abs(UNITY_MATRIX_P[2].xy)>.00001)) return false;
    #if defined(SD_WALL) && defined(SD_WALL_FIRST)
        if(SDHidden(center,axes)) return true;
    #endif
    #ifdef SD_HIZ
        if(SDHiZHidden(center,axes)) return true;
    #endif
    #if defined(SD_WALL) && !defined(SD_WALL_FIRST)
        if(SDHidden(center,axes)) return true;
    #endif
    return false;
}
#endif
#endif
