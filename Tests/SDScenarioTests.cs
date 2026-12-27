using System;
using System.Text;
using Teleology;
namespace Teleology
{
    sealed class SDQuality
    {
        internal class Frame
        {
            internal uint[] Color=new uint[3];
            internal ushort[] Linear=new ushort[12];
            internal float[] Depth=new float[3];
        }
        internal class Set{ internal Frame[] Frames={new Frame(),new Frame()}; }
        internal static bool SupportsHdr=>true;
        internal Set rgb=new Set(),hdr=new Set();
        internal double[] b={9,9};
        internal Set Take(string label,bool linear=false)=>linear?hdr:rgb;
        internal double[] Benchmark(string label)=>b;
    }
}
static class SDScenarioTests
{
    static int n;
    static void Check(bool condition){if(!condition)throw new Exception("Scenario assertion "+n);n++;}
    static void Main()
    {
        var qa=new SDQuality();var suite=new SDScenarioSuite();suite.Fixture(qa);
        bool Valid()=>suite.Verify(new StringBuilder(),out _);
        Check(Valid());
        foreach(var i in new[]{0,1})
        {
            var a=qa.rgb.Frames[i];var b=qa.hdr.Frames[i];
            for(int j=0;j<3;j++)
            {
                a.Color[j]=1;Check(!Valid());a.Color[j]=0;
                a.Depth[j]=.00001f;Check(!Valid());a.Depth[j]=0;
                b.Depth[j]=.00001f;Check(!Valid());b.Depth[j]=0;
            }
            for(int j=0;j<12;j++)
            {
                b.Linear[j]=1;Check(!Valid());
                b.Linear[j]=0x7c00;
                bool rejected=false;
                try{Valid();}catch(InvalidOperationException){rejected=true;}
                Check(rejected);b.Linear[j]=0;
            }
            qa.b[i]=40;Check(!Valid());qa.b[i]=9;
            Check(Valid());
        }
        Console.WriteLine($"PASS {n} independent eye, color, HDR, depth and regression checks with injected frames. No Unity camera.");
    }
}
