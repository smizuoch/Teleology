#if UNITY_EDITOR && UNITY_6000_0_OR_NEWER
using System;
using System.Collections.Generic;
using System.Linq;
using V=Teleology.SDMeshCore.V;

namespace Teleology
{
    internal static class SDMeshPartition
    {
        internal sealed class Result
        {
            public readonly int Code;
            public readonly long Bytes;
            public readonly double Gain,CheckGain,TrainGain,ValidationGain;
            public readonly int[][] Parts;
            public int Bins => (Code-1)%3+2;
            public int AxisIndex => (Code-1)/3;
            internal Result(int code,long bytes,double cost,double check,double before,double beforeCheck,int[][] parts)
            {
                Code=code; Bytes=bytes; Parts=parts;
                Gain=before-cost; CheckGain=beforeCheck-check;
                TrainGain=Gain/before; ValidationGain=CheckGain/beforeCheck;
            }
        }
        const ulong Train=0x5555555555555555UL;
        static int Pop(ulong a){int n=0;for(;a!=0;a&=a-1)n++;return n;}
        static double Axis(V v,int a)=>a==0?v.x:a==1?v.y:v.z;
        static V Min(V a,V b)=>new V(Math.Min(a.x,b.x),Math.Min(a.y,b.y),Math.Min(a.z,b.z));
        static V Max(V a,V b)=>new V(Math.Max(a.x,b.x),Math.Max(a.y,b.y),Math.Max(a.z,b.z));

        internal static Result[] Options(V[] pos,int[] indices,ulong whole,Func<V,V,ulong> sample,
            int stride,double submission,double vertex) =>
            Evaluate(pos,indices,whole,sample,stride,submission,vertex,0);

        internal static Result Replay(V[] pos,int[] indices,ulong whole,Func<V,V,ulong> sample,
            int stride,double submission,double vertex,int code)
        {
            if(code<1 || code>9)return null;
            return Evaluate(pos,indices,whole,sample,stride,submission,vertex,code).FirstOrDefault();
        }

        static Result[] Evaluate(V[] pos,int[] indices,ulong whole,Func<V,V,ulong> sample,
            int stride,double submission,double vertex,int replay)
        {
            var none=Array.Empty<Result>();
            if(pos==null || indices==null || indices.Length<4096*3 || indices.Length>2400000 ||
                indices.Length%3!=0 || pos.Length<3 || pos.Length>500000 || sample==null ||
                stride<1 || submission<0 || vertex<=0 || !double.IsFinite(submission) || !double.IsFinite(vertex) ||
                (whole&Train)==0 || (whole&~Train)==0 || pos.Any(v=>!v.Finite)) return none;
            int triangles=indices.Length/3;
            if((uint)indices[0]>=(uint)pos.Length)return none;
            var lo=pos[indices[0]]; var hi=lo;
            int referenced=0;
            var membership=new byte[pos.Length];
            foreach(int i in indices)
            {
                if((uint)i>=(uint)pos.Length)return none;
                if(membership[i]!=0)continue;
                membership[i]=1;referenced++;
                lo=Min(lo,pos[i]);hi=Max(hi,pos[i]);
            }
            double units=submission+vertex*referenced;
            double baseline=units*Pop(whole&Train), originalTest=units*Pop(whole&~Train);
            if(!double.IsFinite(baseline) || !double.IsFinite(originalTest) || baseline<=0 || originalTest<=0)return none;
            var options=new List<Result>(9);
            var assigned=replay==0 ? null : new byte[triangles];
            for(int code=1;code<=9;code++)
            {
                if(replay!=0 && code!=replay)continue;
                int a=(code-1)/3,bins=(code-1)%3+2;
                double min=Axis(lo,a),span=Axis(hi,a)-min;
                if(span<1e-6)continue;
                Array.Clear(membership,0,membership.Length);
                int[] counts=new int[bins], verts=new int[bins];
                for(int f=0;f<triangles;f++)
                {
                    int first=f*3;
                    var p=pos[indices[first]];var q=pos[indices[first+1]];var t=pos[indices[first+2]];
                    double mid=(Axis(p,a)+Axis(q,a)+Axis(t,a))/3;
                    int k=Math.Max(0,Math.Min(bins-1,(int)((mid-min)*bins/span)));
                    if(assigned!=null)assigned[f]=(byte)k;
                    counts[k]++;
                    byte bit=(byte)(1<<k);
                    for(int d=0;d<3;d++)
                    {
                        int i=indices[first+d];
                        if((membership[i]&bit)!=0)continue;
                        membership[i]|=bit;verts[k]++;
                    }
                }
                if(counts.Any(c=>c<512) || verts.Sum()>referenced*1.18)continue;
                double cost=0,test=0;
                long bytes=0;
                bool ok=true;
                for(int k=0;k<bins;k++)
                {
                    int member=1<<k;
                    var low=hi;var high=lo;
                    for(int i=0;i<membership.Length;i++)
                    {
                        if((membership[i]&member)==0)continue;
                        low=Min(low,pos[i]);
                        high=Max(high,pos[i]);
                    }
                    ulong mask=sample(low,high);
                    if((mask&Train)==0){ok=false;break;}
                    double part=submission+vertex*verts[k];
                    cost+=Pop(mask&Train)*part;
                    test+=Pop(mask&~Train)*part;
                    bytes+=(long)verts[k]*stride+3L*counts[k]*(verts[k]>65535 ? 4 : 2);
                }
                if(!ok || cost<=0 || test<=0 || cost>=baseline*.90 || test>=originalTest*.90)continue;
                int[][] parts=null;
                if(assigned!=null)
                {
                    parts=counts.Select(n=>new int[n*3]).ToArray();
                    int[] cursor=new int[bins];
                    for(int f=0;f<triangles;f++)
                    {
                        int k=assigned[f];
                        Array.Copy(indices,3*f,parts[k],cursor[k],3);cursor[k]+=3;
                    }
                }
                options.Add(new Result(code,bytes,cost,test,baseline,originalTest,parts));
            }
            return options.OrderByDescending(x=>x.Gain).ThenBy(x=>x.Bytes).ThenBy(x=>x.Code).ToArray();
        }
    }
}
#endif
