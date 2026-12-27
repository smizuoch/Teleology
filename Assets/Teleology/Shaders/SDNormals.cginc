#ifndef TELEOLOGY_NORMAL_INCLUDED
#define TELEOLOGY_NORMAL_INCLUDED
// Rows of the cofactor matrix. For a positive determinant this gives the
// inverse transpose up to a common scale, including non-uniform scale and shear.
float3x3 SDNormalFrame(float3x3 m)
{
    float3 a=cross(m[1],m[2]);
    float3 b=cross(m[2],m[0]);
    float3 c=cross(m[0],m[1]);
    return float3x3(a,b,c);
}
float3 SDApplyNormal(float3x3 frame,float3 n)
{
    float3 v=float3(dot(frame[0],n),dot(frame[1],n),dot(frame[2],n));
    return v*rsqrt(max(1.0e-30,dot(v,v)));
}
float3 SDNormal(float3x3 m,float3 n)
{
    return SDApplyNormal(SDNormalFrame(m),n);
}
#endif
