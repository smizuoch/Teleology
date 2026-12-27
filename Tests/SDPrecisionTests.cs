using System;
using Teleology;
internal static class SDPrecisionTests
{
    static int count;
    static void Check(bool b){ count++; if(!b)throw new Exception("Comparison "+count); }
    static void Main()
    {
        ushort[] a={0,0,0,0},b={0,0,0,0};
        float[] z={.5f};
        bool Compare()=>SDPrecision.Same(a,b,z,z);
        for(int i=0;i<=ushort.MaxValue;i++)
        {
            a[0]=b[0]=(ushort)i;
            bool finite=!Half.IsInfinity(BitConverter.UInt16BitsToHalf((ushort)i)) && !Half.IsNaN(BitConverter.UInt16BitsToHalf((ushort)i));
            Check(Compare()==finite);
            b[0]^=0x8000;
            Check(Compare()==((i&0x7fff)==0));
        }
        a[0]=0x4000;b[0]=0x4001;Check(!Compare());
        a[0]=b[0]; Check(Compare());
        Check(!SDPrecision.Same(a,b,z,new[]{.50001f}));
        Check(!SDPrecision.Same(a,b,new[]{float.NaN},new[]{float.NaN}));
        Check(!SDPrecision.Same(a,b,null,z));
        Check(!SDPrecision.Same(a,Array.Empty<ushort>(),z,z));
        Console.WriteLine($"PASS {count} half RGBA and depth checks, including 65536 binary16 bit patterns. CPU buffers only.");
    }
}
