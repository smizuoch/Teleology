using System;
using System.Collections.Generic;
using System.Linq;
using V=Teleology.SDMeshCore.V;
using Split=Teleology.SDMeshPartition;

internal static class SDSplitTests
{
    static int checks;
    static void Check(bool ok,string label)
    {
        if(!ok)throw new Exception(label);
        checks++;
    }
    static int[] Grid(int n)
    {
        var a=new List<int>();
        for(int j=0;j<n-1;j++)for(int i=0;i<n-1;i++)
        {
            int k=j*n+i;
            a.AddRange(new[]{k,k+1,k+n,k+n,k+1,k+n+1});
        }
        return a.ToArray();
    }
    static double At(V p,int d)=>d==0?p.x:d==1?p.y:p.z;
    static int Pop(ulong m)
    {
        int n=0;
        for(int i=0;i<64;i++)if((m&(1UL<<i))!=0)n++;
        return n;
    }
    static void Verify(V[] points,int[] indices,ulong all,Func<V,V,ulong> mask,int stride,
        double submit,double vertex,Split.Result summary)
    {
        var r=Split.Replay(points,indices,all,mask,stride,submit,vertex,summary.Code);
        Check(summary.Parts==null && r!=null && summary.Code==r.Code,"scalar plan");
        Check(r.Parts.Length==r.Bins && r.Bins>=2 && r.Bins<=4,"section count");
        Check(summary.Bytes==r.Bytes && summary.Gain==r.Gain && summary.CheckGain==r.CheckGain,"replay");
        var ordered=new Dictionary<(int,int,int),int>();
        for(int j=0;j<indices.Length;j+=3)ordered.Add((indices[j],indices[j+1],indices[j+2]),j);
        const ulong even=0x5555555555555555UL;
        double before=submit+indices.Distinct().Count()*vertex;
        double gain=before*Pop(all&even),checkGain=before*Pop(all&~even);
        long bytes=0;
        foreach(var ix in r.Parts)
        {
            int previous=-1;
            for(int j=0;j<ix.Length;j+=3)
            {
                var tri=(ix[j],ix[j+1],ix[j+2]);
                if(!ordered.Remove(tri,out int offset) || offset<=previous)throw new Exception("changed or repeated face");
                previous=offset;
            }
            int count=ix.Distinct().Count();
            bytes+=stride*(long)count+(count>65535?4L:2L)*ix.Length;
            var lo=new V(ix.Min(i=>points[i].x),ix.Min(i=>points[i].y),ix.Min(i=>points[i].z));
            var hi=new V(ix.Max(i=>points[i].x),ix.Max(i=>points[i].y),ix.Max(i=>points[i].z));
            double cost=submit+vertex*count;
            ulong seen=mask(lo,hi);
            gain-=cost*Pop(seen&even);
            checkGain-=cost*Pop(seen&~even);
        }
        Check(ordered.Count==0,"no missing face");
        Check(bytes==summary.Bytes,"per-section bytes");
        Check(Math.Abs(gain-summary.Gain)<1e-7 && Math.Abs(checkGain-summary.CheckGain)<1e-7,"weighted costs");
        Check(summary.TrainGain>.1 && summary.ValidationGain>.1,"both folds");
    }
    static void GridTests()
    {
        const int side=65;
        int[] tri=Grid(side);
        var codes=new HashSet<int>();
        for(int axis=0;axis<3;axis++)
        {
            var pts=Enumerable.Range(0,side*side).Select(i=>
            {
                int x=i%side,y=i/side;
                return axis==0?new V(x,y):axis==1?new V(y,x):new V(y,0,x);
            }).ToArray();
            ulong Camera(V lo,V hi)
            {
                ulong bits=0;
                for(int c=0;c<4;c++)
                    if(8+c*16>=At(lo,axis) && 8+c*16<=At(hi,axis))bits|=3UL<<(c*2);
                return bits;
            }
            ulong Extra(V a,V b)=>Camera(a,b)|(3UL<<62);
            ulong visible=255UL|(3UL<<62);
            var plans=Split.Options(pts,tri,visible,Extra,44,384,1);
            Check(plans.Length==3 && plans[0].Bins==4,"four bins selected");
            Check(plans.Select(p=>p.Gain).SequenceEqual(plans.Select(p=>p.Gain).OrderByDescending(x=>x)),"training order");
            foreach(var p in plans)
            {
                Check(p.AxisIndex==axis && codes.Add(p.Code),"axis code");
                Verify(pts,tri,visible,Extra,44,384,1,p);
                Check(p.Bytes>44L*pts.Length+2L*tri.Length,"duplicated seam vertices counted");
            }
            var expensive=Split.Options(pts,tri,visible,Extra,44,3000,1);
            Check(expensive.Length>0 && expensive[0].Bins==2,"CPU price reverses ranking");
            Verify(pts,tri,visible,Extra,44,3000,1,expensive[0]);
            var gpu=Split.Options(pts,tri,visible,Extra,44,3000,8);
            Check(gpu.Length>0 && gpu[0].Bins==4,"vertex price reverses ranking");
            var compact=Split.Options(pts,tri,visible,Extra,12,384,1);
            Check(compact.Length==plans.Length && compact[0].Bytes<plans[0].Bytes && compact[0].Gain==plans[0].Gain,"stride sensitivity");
            ulong Veto(V a,V b)=>At(b,axis)-At(a,axis)<17?Camera(a,b)|170UL:Camera(a,b);
            var remaining=Split.Options(pts,tri,255,Veto,44,384,1);
            Check(remaining.Length==2 && remaining[0].Bins==3,"fallback after check-view veto");
            Check(Split.Replay(pts,tri,255,Veto,44,384,1,plans[0].Code)==null,"invalidated option cannot replay");
            foreach(var p in remaining)Verify(pts,tri,255,Veto,44,384,1,p);
            var asym=Split.Options(pts,tri,visible,(a,b)=>Camera(a,b)|(1UL<<63),44,512.25,.73);
            Check(asym.Any(p=>p.Gain!=p.CheckGain),"independent sample weights");
            foreach(var p in asym)Verify(pts,tri,visible,(a,b)=>Camera(a,b)|(1UL<<63),44,512.25,.73,p);
            var spare=Split.Options(pts.Concat(new[]{new V(-999,-999,-999)}).ToArray(),tri,visible,Extra,44,384,1);
            Check(spare.Length==plans.Length && spare[0].Gain==plans[0].Gain && spare[0].Bytes==plans[0].Bytes,"ignore unreferenced");
            if(axis==0)
            {
                Console.WriteLine("8192 triangles, vertex stride 44, ranked split sizes "+string.Join(",",plans.Select(x=>x.Bins))+
                    ", bytes "+string.Join(",",plans.Select(x=>x.Bytes)));
                Console.WriteLine("First choice by relative submission/vertex price, 384/1 -> 4, 3000/1 -> 2, 3000/8 -> 4; holdout veto -> 3");
                Check(Split.Options(pts,tri,255,(a,b)=>255,44,384,1).Length==0,"all visible");
                Check(Split.Options(pts,tri,85,Camera,44,384,1).Length==0,"unobserved holdout");
                Check(Split.Options(pts,tri,170,Camera,44,384,1).Length==0,"unobserved train");
                Check(Split.Options(pts,tri,255,Camera,0,384,1).Length==0,"zero stride");
                Check(Split.Options(pts,tri,255,Camera,12,1,double.PositiveInfinity).Length==0,"infinite rate");
                Check(Split.Options(pts,tri,255,Camera,12,double.NaN,1).Length==0,"NaN rate");
                Check(Split.Options(pts,tri,255,Camera,12,1,double.MaxValue).Length==0,"overflow");
                Check(Split.Replay(pts,tri,255,Camera,12,384,1,0)==null,"merge code");
                Check(Split.Replay(pts,tri,255,Camera,12,384,1,10)==null,"invalid code");
                var bad=(int[])tri.Clone();bad[bad.Length-2]=pts.Length;
                Check(Split.Options(pts,bad,255,Camera,12,384,1).Length==0,"overflow vertex");
                bad[0]=-1;
                Check(Split.Options(pts,bad,255,Camera,12,384,1).Length==0,"negative vertex");
            }
        }
        Check(codes.SetEquals(Enumerable.Range(1,9)),"all nine options");
    }
    static void IndexWidths()
    {
        const int left=65535,right=65536,stride=72;
        var pts=Enumerable.Range(0,left+right).Select(i=>new V((i<left?0:10)+i%3*.01,i%19,i%43)).ToArray();
        var ix=Enumerable.Range(0,pts.Length).Concat(new[]{left,left+1}).ToArray();
        ulong Sample(V a,V b)=>b.x<5?3UL:a.x>5?12UL:15UL;
        var opt=Split.Options(pts,ix,15,Sample,stride,384,1);
        Check(opt.Length==1 && opt[0].Code==1,"mixed index widths");
        Verify(pts,ix,15,Sample,stride,384,1,opt[0]);
        Check(opt[0].Bytes==(left+right)*stride+left*2+(right+2)*4,"65535/65536 boundary");
        Console.WriteLine($"Mixed 16/32-bit submeshes, {left}+{right} distinct source indices, {opt[0].Bytes} bytes");
    }
    static void Main()
    {
        GridTests();IndexWidths();
        Console.WriteLine($"PASS {checks} checks. Synthetic mesh data only, no Unity or GPU timings.");
    }
}
