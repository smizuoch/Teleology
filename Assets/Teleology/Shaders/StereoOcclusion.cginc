#ifndef TELEOLOGY_STEREO_OCCLUSION_INCLUDED
#define TELEOLOGY_STEREO_OCCLUSION_INCLUDED
#if defined(SD_PAIRED)

#if defined(SD_WALL) || defined(SD_HIZ)
bool SDPairPerspective(float4x4 p)
{
    return abs(p[3][3])<=.00001 && all(abs(p[2].xy)<=.00001);
}
#endif

#if defined(SD_WALL)
float2 SDPairPanel(float2 active,float3 dl,float3 dr,float3x3 axes,
                   float4 origin,float4 normal,float4 u,float4 v)
{
    [branch] if(origin.w<-.5)
    {
        float3 halfWorld=SDWorldHalf(axes);
        if(active.x>.5 && SDCertified(unity_StereoWorldSpaceCameraPos[0],-unity_StereoMatrixV[0][2].xyz,
                                      dl,halfWorld,origin,normal,u)) active.x=0;
        if(active.y>.5 && SDCertified(unity_StereoWorldSpaceCameraPos[1],-unity_StereoMatrixV[1][2].xyz,
                                      dr,halfWorld,origin,normal,u)) active.y=0;
        return active;
    }
    float3 wl=origin.xyz-unity_StereoWorldSpaceCameraPos[0];
    float3 wr=origin.xyz-unity_StereoWorldSpaceCameraPos[1];
    float2 zl=0,zr=0;
    bool left=false,right=false;
    [branch] if(active.x>.5) left=SDPanelCross(wl,-unity_StereoMatrixV[0][2].xyz,dl,origin,normal,u,v,zl);
    [branch] if(active.y>.5) right=SDPanelCross(wr,-unity_StereoMatrixV[1][2].xyz,dr,origin,normal,u,v,zr);
    [branch] if(!(left || right)) return active;
    float3 h=SDWorldHalf(mul(float3x3(u.xyz,v.xyz,normal.xyz),axes));
    [branch] if(left) active.x=SDPanelHit(wl,dl,h,zl,u,v)?0:active.x;
    [branch] if(right) active.y=SDPanelHit(wr,dr,h,zr,u,v)?0:active.y;
    return active;
}
#endif

#if defined(SD_HIZ)
float2 SDPairHiZ(float2 active,float3 dl,float3 dr,float3x3 axes)
{
    #ifdef SD_GRID
    int ls=SDProbe(unity_StereoWorldSpaceCameraPos[0]);
    int rs=SDProbe(unity_StereoWorldSpaceCameraPos[1]);
    bool leftOK=active.x>.5 && ls>=0;
    bool rightOK=active.y>.5 && rs>=0;
    #else
    float3 ol=unity_StereoWorldSpaceCameraPos[0]-_SDHEye.xyz;
    float3 oright=unity_StereoWorldSpaceCameraPos[1]-_SDHEye.xyz;
    float radiusSq=_SDHEye.w*_SDHEye.w;
    bool leftOK=active.x>.5 && dot(ol,ol)<radiusSq;
    bool rightOK=active.y>.5 && dot(oright,oright)<radiusSq;
    #endif
    if(!(leftOK || rightOK)) return active;
    if(!SDHiZValid()) return active;
    float3x3 frame=float3x3(_SDHU.xyz,_SDHV.xyz,_SDHN.xyz);
    float3 h=SDWorldHalf(mul(frame,axes))+.005;
    SDHiZQuery l=(SDHiZQuery)0,r=(SDHiZQuery)0;
    if(leftOK) leftOK=SDHiZQueryAt(mul(frame,dl),h,l);
    if(rightOK) rightOK=SDHiZQueryAt(mul(frame,dr),h,r);
    #ifdef SD_GRID
    if(leftOK)SDOffset(l,ls);
    if(rightOK)SDOffset(r,rs);
    #endif
    float2 depths=0;
    bool sameQuery=leftOK && rightOK && l.level==r.level && all(l.rect==r.rect);
    [branch] if(leftOK)
    {
        depths=SDHiZRead(l,sameQuery?max(l.z.x,r.z.x):l.z.x);
        if(SDHiZDepthHit(depths,l.z,-unity_StereoMatrixV[0][2].xyz,dl,axes)) active.x=0;
    }
    [branch] if(rightOK)
    {
        [branch] if(!sameQuery) depths=SDHiZRead(r,r.z.x);
        if(SDHiZDepthHit(depths,r.z,-unity_StereoMatrixV[1][2].xyz,dr,axes)) active.y=0;
    }
    return active;
}
#endif

float2 SDOcclusionPair(float3 center,float3x3 axes,float2 visible)
{
    #if defined(SD_WALL) || defined(SD_HIZ)
    if(SDBypassOcclusion()) return visible;
    float2 eligible=float2(SDPairPerspective(unity_StereoMatrixP[0]) ? 1:0,
                           SDPairPerspective(unity_StereoMatrixP[1]) ? 1:0);
    float2 active=visible*eligible;
    float2 keep=visible-active;
    if(!any(active>.5)) return visible;
    float3 dl=center-unity_StereoWorldSpaceCameraPos[0],dr=center-unity_StereoWorldSpaceCameraPos[1];
    #if defined(SD_HIZ)
        active=SDPairHiZ(active,dl,dr,axes);
    #endif
    #if defined(SD_WALL)
        if(any(abs(unity_StereoWorldSpaceCameraPos[0])>4096.0) || any(abs(dl)>4096.0)) {keep.x+=active.x;active.x=0;}
        if(any(abs(unity_StereoWorldSpaceCameraPos[1])>4096.0) || any(abs(dr)>4096.0)) {keep.y+=active.y;active.y=0;}
        [branch] if(any(active>.5)) active=SDPairPanel(active,dl,dr,axes,_SDOrigin,_SDNormal,_SDU,_SDV);
        #if defined(SD_MANY)
            [branch] if(_SDCount.x>1.5 && any(active>.5)) active=SDPairPanel(active,dl,dr,axes,_SDOrigin1,_SDNormal1,_SDU1,_SDV1);
            [branch] if(_SDCount.x>2.5 && any(active>.5)) active=SDPairPanel(active,dl,dr,axes,_SDOrigin2,_SDNormal2,_SDU2,_SDV2);
            [branch] if(_SDCount.x>3.5 && any(active>.5)) active=SDPairPanel(active,dl,dr,axes,_SDOrigin3,_SDNormal3,_SDU3,_SDV3);
        #endif
    #endif
    return keep+active;
    #else
    return visible;
    #endif
}
#endif
#endif
