#if UNITY_EDITOR && UNITY_6000_0_OR_NEWER
namespace Teleology
{
    internal static class SDPrecision
    {
        internal static bool Same(ushort[] a,ushort[] b,float[] z,float[] w)
        {
            if(a==null || b==null || z==null || w==null || z.Length==0 ||
                z.Length!=w.Length || a.Length!=b.Length || a.Length!=4L*z.Length)return false;
            for(int i=0;i<z.Length;i++)
                if(z[i]!=w[i] || !(z[i]>=0 && z[i]<=1))return false;
            for(int i=0;i<a.Length;i++)
            {
                if((a[i]&0x7c00)==0x7c00)return false;
                if(a[i]!=b[i] && ((a[i]|b[i])&0x7fff)!=0)return false;
            }
            return true;
        }
    }
}
#endif
