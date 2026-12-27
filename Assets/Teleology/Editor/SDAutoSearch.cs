#if UNITY_EDITOR && UNITY_6000_0_OR_NEWER
using System;

namespace Teleology
{
    internal static class SDAutoSearch
    {
        internal static bool Allow(int profile,bool approximate,int max,int changed,int pixels,int depthEdges,double mean)
        {
            if(profile<0 || profile>2 || max>255 || depthEdges>pixels || changed>pixels || pixels<1 || !double.IsFinite(mean) || mean<0 || max<0 || depthEdges<0 || changed<0) return false;
            if(!approximate || profile<=0) return max==0 && depthEdges==0 && mean==0 && changed==0;
            return profile==1 ? max<=12 && mean<=.025 && changed<=pixels*.001 && depthEdges<=pixels*.0001 :
                max<=32 && mean<=.09 && changed<=pixels*.004 && depthEdges<=pixels*.0005;
        }
        internal static bool Regressed(double before,double after,double noise)
        {
            if(!double.IsFinite(before) || !double.IsFinite(after) || !double.IsFinite(noise) ||
               before<=0 || after<=0 || noise<0) return true;
            return after-before>Math.Max(.8,Math.Max(before*.20,noise*3));
        }
    }
}
#endif
