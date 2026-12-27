using System;
using System.Collections.Generic;

namespace Teleology
{
    internal static class SDVisibilityCore
    {
        internal static void Interval(float lo,float hi,out float center,out float extent)
        {
            if(!(lo<=hi && lo>=-1e6f && hi<=1e6f))throw new ArgumentOutOfRangeException(nameof(lo));
            center=(lo+hi)*.5f;
            extent=Math.Max(hi-center,center-lo)+.00002f*(1+Math.Max(Math.Abs(lo),Math.Abs(hi)));
            if(!(center-extent<=lo && center+extent>=hi))throw new ArithmeticException();
        }

        internal static ulong Signature(int[] counts,ulong projected)
        {
            ulong observed=0,measured=0;
            for(int v=0;v<counts.Length && v<8;v++)
            {
                ulong bit=1UL<<(2*v);
                if(counts[v]>=4)observed|=bit;
                if(counts[v]==0 || counts[v]>=4)measured|=bit;
            }
            return observed==0?projected:(projected&~measured)|observed;
        }
        internal static int[] Select(bool[,] hits,double[] work,double[] cost,bool[] blocked,int limit)
        {
            int n=hits.GetLength(0),m=hits.GetLength(1);
            if(work.Length!=m || cost.Length!=m || blocked.Length!=m || limit<0 || limit>4)
                throw new ArgumentException("壁の候補数または検査範囲が不正です。");
            var used=(bool[])blocked.Clone();
            var selected=new List<int>();
            for(int pass=0;pass<limit;pass++)
            {
                int best=-1;
                double score=0;
                for(int i=0;i<n;i++)
                {
                    double net=0;
                    for(int j=0;j<m;j++)
                        if(!used[j])net+=(hits[i,j]?work[j]:0)-cost[j];
                    if(net>score) {best=i;score=net;}
                }
                if(best<0)break;
                selected.Add(best);
                for(int j=0;j<m;j++)used[j]|=hits[best,j];
            }
            return selected.ToArray();
        }
    }
}
