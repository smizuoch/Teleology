using System;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using Item=Teleology.Spatial.Item;
using Search=Teleology.SDAutoSearch;
using Spatial=Teleology.Spatial;

static class SDAutoSearchTests
{
    static class LegacyLayout
    {
        internal sealed class Result
        {
            internal List<int[]> Groups;
            internal string Method;
            internal double Original,Score,HoldOut,OriginalHoldOut;
            internal int Tried;
        }
        internal static Result Choose(Item[] items,ulong[] visibility,int views,
            Func<int[],ulong> boundsVisible,float span,int minimum,int fixedCost)
        {
            if(items==null || visibility==null || boundsVisible==null || !float.IsFinite(span) || minimum<1 || fixedCost<0 || items.Length!=visibility.Length || views<2 || views>63 || span<=0 ||
               items.Where((a,i)=>a.Id!=i).Any()) throw new ArgumentException("invalid samples");
            ulong full=(1UL<<views)-1, train=full&0x5555555555555555UL, test=full^train;
            double Cost(List<int[]> layout,ulong mask)
            {
                double sum=0;
                foreach(var group in layout)
                {
                    double v=0;ulong bits=0;
                    foreach(var id in group) {bits|=visibility[id];v+=items[id].Vertices;}
                    if(group.Length>1) bits|=boundsVisible(group);
                    int count=0;for(ulong m=bits&mask;m!=0;m&=m-1)count++;
                    sum+=(count+.01)*(fixedCost+v);
                }
                return sum;
            }
            var keep=items.Select(a=>new[]{a.Id}).ToList();
            double baseline=Cost(keep,train),holdout=Cost(keep,test);
            var best=new Result{Groups=keep,Method="元の配置",Original=baseline,Score=baseline,
                HoldOut=holdout,OriginalHoldOut=holdout,Tried=1};
            var partitions=items.GroupBy(a=>visibility[a.Id]&train).Select(g=>g.ToArray()).ToArray();
            foreach(int cap in new[]{4,8,16,32,64,128,256})
            foreach(bool signature in new[]{false,true})
            {
                if(cap<minimum || (signature && partitions.Length==1)) continue;
                var groups=new List<int[]>();
                foreach(var subset in signature ? partitions : new[]{items})
                foreach(var ids in Spatial.Partition(subset,cap,span))
                {
                    if(ids.Length>=minimum) groups.Add(ids);
                    else foreach(int id in ids) groups.Add(new[]{id});
                }
                double value=Cost(groups,train);
                best.Tried++;
                if(value>=best.Score || value>=baseline*.99) continue;
                best.Method=(signature?"可視性＋空間":"空間")+" / "+cap;
                best.Score=value;best.Groups=groups;
            }
            best.HoldOut=Cost(best.Groups,test);
            if(best.HoldOut>=holdout*.99)
            {
                best.Groups=keep;best.Score=baseline;best.HoldOut=holdout;best.Method="元の配置（検証視点で改善なし）";
            }
            if(!best.Groups.SelectMany(g=>g).OrderBy(i=>i).SequenceEqual(Enumerable.Range(0,items.Length)))
                throw new InvalidOperationException("分割で対象が欠落または重複しました。");
            return best;
        }
    }

    static int checks;
    static void Check(bool good,string label)
    {
        if(!good) throw new Exception("SDAutoSearch regression: "+label);
        ++checks;
    }
    static Item Box(int id,float x,float z,int vertices=24) =>
        new Item(id,vertices,vertices*3,x,0,z,.125f,.125f,.125f);

    static void Validate(LegacyLayout.Result r,Item[] src,ulong[] visible,int views,Func<int[],ulong> bounds,
        float span,int min,int fixedCost)
    {
        Check(r.Groups.SelectMany(a=>a).OrderBy(i=>i).SequenceEqual(Enumerable.Range(0,src.Length)),"exact coverage");
        Check(r.Tried>=1 && r.Tried<=15,"search budget");
        foreach(var g in r.Groups)
        {
            Check(g.Length==1 || (g.Length>=min && g.Length<=256),"minimum, capacity");
            if(g.Length==1)continue;
            Check(g.Sum(i=>src[i].Vertices)<=60000 && g.Sum(i=>src[i].Indices)<=360000,"geometry limits");
            for(int axis=0;axis<3;axis++)
            {
                double lo=g.Min(i=>(double)src[i].Center(axis)-src[i].Radius(axis));
                double hi=g.Max(i=>(double)src[i].Center(axis)+src[i].Radius(axis));
                Check(hi-lo<=span,"group span");
            }
        }
        double Count(IEnumerable<int[]> groups,int split)
        {
            double cost=0;
            foreach(var g in groups)
            {
                double charge=fixedCost+g.Sum(i=>(double)src[i].Vertices);
                cost+=charge/100;
                ulong extra=g.Length==1?0:bounds(g);
                for(int view=split;view<views;view+=2)
                {
                    ulong bit=1UL<<view;
                    if((extra & bit)!=0 || g.Any(i=>(visible[i]&bit)!=0))cost+=charge;
                }
            }
            return cost;
        }
        bool Near(double a,double b)=>Math.Abs(a-b)<=1e-9*Math.Max(1,Math.Abs(b));
        var original=src.Select(a=>new[]{a.Id}).ToArray();
        Check(Near(r.Original,Count(original,0)) && Near(r.OriginalHoldOut,Count(original,1)),"original cost");
        Check(Near(r.Score,Count(r.Groups,0)) && Near(r.HoldOut,Count(r.Groups,1)),"selected cost");
        Check(r.Groups.Count==src.Length || (r.Score<.99*r.Original && r.HoldOut<.99*r.OriginalHoldOut),"both folds improve");
    }
    static void Rooms(int rooms,int perSide)
    {
        int n=perSide*perSide;
        var items=Enumerable.Range(0,rooms*n).Select(i=>Box(i,
            (i/n%64)*32+(i%perSide)*.5f,(i/n/64)*32+(i%n/perSide)*.5f)).ToArray();
        var visibility=items.Select(a=>3UL<<(2*((a.Id/n)%16))).ToArray();
        ulong Bounds(int[] ids)=>visibility[ids[0]];
        var r=LegacyLayout.Choose(items,visibility,32,Bounds,12,3,384);
        Validate(r,items,visibility,32,Bounds,12,3,384);
        Check(r.Groups.Count==rooms && r.Groups.All(g=>g.Length==n && g.All(i=>i/n==g[0]/n)),"room separation");
        Check(r.Original==r.OriginalHoldOut && r.Score==r.HoldOut,"paired camera equality");
        Console.WriteLine($"{rooms} rooms, {items.Length} objects, 16 paired views, {r.Tried} layouts, {r.Groups.Count} groups, estimated cost per fold {r.Original:F2} -> {r.Score:F2}");
    }
    static void Counterexamples()
    {
        int start=checks;
        var a=Enumerable.Range(0,12).Select(i=>Box(i,i*.1f,0,4096)).ToArray();
        ulong Zero(int[] g)=>0;
        var seen=a.Select(x=>3UL).ToArray();
        var control=LegacyLayout.Choose(a,seen,2,Zero,8,3,384);
        Check(control.Groups.Count==1,"positive control");
        // Training input remains unchanged. All but one object disappear only
        // in the held-out view. Merging would submit all 12 objects in that view.
        var held=a.Select(x=>x.Id==0?3UL:1UL).ToArray();
        var veto=LegacyLayout.Choose(a,held,2,Zero,8,3,384);
        Validate(veto,a,held,2,Zero,8,3,384);
        Check(veto.Original==control.Original && veto.Groups.Count==a.Length &&
              veto.HoldOut==veto.OriginalHoldOut && veto.Score==veto.Original,"holdout veto");
        // A merged bounding box can become visible even if NONE of its members are.
        var sparse=a.Select(x=>1UL).ToArray();
        Check(LegacyLayout.Choose(a,sparse,2,Zero,8,3,384).Groups.Count==1,"without expanded bounds");
        Check(LegacyLayout.Choose(a,sparse,2,ids=>2,8,3,384).Groups.Count==a.Length,"bounds only in held-out view");
        Check(LegacyLayout.Choose(a,seen,2,Zero,8,3,1).Groups.Count==a.Length,"sub-percent gain rejected");
        Check(LegacyLayout.Choose(a,seen,2,Zero,8,13,384).Groups.Count==a.Length,"minimum not reached");
        Validate(LegacyLayout.Choose(a,seen,2,Zero,8,3,int.MaxValue),a,seen,2,Zero,8,3,int.MaxValue);
        var mixed=a.Select(x=>x.Id%2==0?3UL:12UL).ToArray();
        var split=LegacyLayout.Choose(a,mixed,4,Zero,8,3,384);
        Validate(split,a,mixed,4,Zero,8,3,384);
        Check(split.Groups.Count==2 && split.Groups.All(g=>g.All(i=>i%2==g[0]%2)),"visibility partitions");
        var last=a.Select(x=>3UL<<61).ToArray();
        Validate(LegacyLayout.Choose(a,last,63,Zero,8,3,384),a,last,63,Zero,8,3,384);
        var invisible=new ulong[a.Length];
        Validate(LegacyLayout.Choose(a,invisible,2,Zero,8,3,384),a,invisible,2,Zero,8,3,384);
        var empty=Array.Empty<Item>();
        Validate(LegacyLayout.Choose(empty,Array.Empty<ulong>(),2,Zero,8,3,384),empty,Array.Empty<ulong>(),2,Zero,8,3,384);
        Console.WriteLine($"PASS {checks-start} checks for holdout veto, merged bounds, visibility signatures, empty input, invisible objects and camera 63");
    }
    static void RandomScenes()
    {
        var rng=new Random(946012);
        int total=0,reduced=0;
        for(int trial=0;trial<160;trial++)
        {
            int n=rng.Next(1,321), views=rng.Next(2,64), min=rng.Next(2,20), cost=rng.Next(0,800);
            float span=rng.Next(3,33);
            var items=new Item[n];var flags=new ulong[n];
            int classes=rng.Next(1,9);
            for(int i=0;i<n;i++)
            {
                float Pos()=>(float)(rng.NextDouble()*((trial%4)*16+1));
                int v=trial%4==3?rng.Next(3,29001):rng.Next(3,129);
                items[i]=new Item(i,v,rng.Next(1,7)*v,Pos(),Pos(),Pos(),.25f,.25f,.25f);
                for(int k=0;k<views;k+=2)
                    if((k/2)%classes==i%classes) flags[i]|=3UL<<k;
                if(i%13==0)flags[i]=0;
                if(trial%3==2)flags[i]^=1UL<<(rng.Next(views/2)*2+1);
            }
            ulong Extra(int[] g)=>trial%5==1 ? 1UL<<(g.Min()%views):0;
            var unmodified=items.ToArray();var masks=flags.ToArray();
            LegacyLayout.Result Run()=>LegacyLayout.Choose(items,flags,views,Extra,span,min,cost);
            var result=Run();
            Validate(result,items,flags,views,Extra,span,min,cost);
            var again=Run();
            Check(result.Method==again.Method && result.Groups.Count==again.Groups.Count &&
                  result.Groups.Zip(again.Groups,(x,y)=>x.SequenceEqual(y)).All(b=>b),"repeatable result");
            Check(items.SequenceEqual(unmodified) && masks.SequenceEqual(flags),"inputs not modified");
            total+=n;if(result.Groups.Count<n) reduced++;
        }
        Check(reduced>0 && reduced<160,"both outcomes covered");
        Console.WriteLine($"PASS 160 seeded scenes, {total} objects, {reduced} reductions, {160-reduced} original layouts, deterministic coverage and independently recomputed costs");
    }
    static void Invalid()
    {
        int start=checks;
        var one=new[]{Box(0,0,0)};var v=new[]{3UL};
        void Expect(Action a)
        {
            try{a();}catch(ArgumentException){checks++;return;}
            throw new Exception("invalid input accepted");
        }
        Expect(()=>LegacyLayout.Choose(null,v,2,g=>0,1,1,0));
        Expect(()=>LegacyLayout.Choose(one,null,2,g=>0,1,1,0));
        Expect(()=>LegacyLayout.Choose(one,v,2,null,1,1,0));
        Expect(()=>LegacyLayout.Choose(one,Array.Empty<ulong>(),2,g=>0,1,1,0));
        Expect(()=>LegacyLayout.Choose(new[]{Box(1,0,0)},v,2,g=>0,1,1,0));
        Expect(()=>LegacyLayout.Choose(new[]{one[0],one[0]},new ulong[2],2,g=>0,1,1,0));
        foreach(int bad in new[]{-1,0,1,64})Expect(()=>LegacyLayout.Choose(one,v,bad,g=>0,1,1,0));
        foreach(float bad in new[]{0,-1,float.NaN,float.PositiveInfinity})Expect(()=>LegacyLayout.Choose(one,v,2,g=>0,bad,1,0));
        Expect(()=>LegacyLayout.Choose(one,v,2,g=>0,1,0,0));
        Expect(()=>LegacyLayout.Choose(one,v,2,g=>0,1,1,-1));
        Console.WriteLine($"PASS {checks-start} malformed planner inputs rejected");
    }
    static void Quality()
    {
        int start=checks;
        bool OK(int profile,bool approx,int peak=0,int count=0,int depth=0,double mean=0,int size=10000)
            =>Search.Allow(profile,approx,peak,count,size,depth,mean);
        foreach(int p in new[]{0,1,2})
        foreach(bool approx in new[]{false,true})
        {
            Check(OK(p,approx),"identical images");
            if(approx && p>0)continue;
            Check(!OK(p,approx,1,0,0,.0001),"strict color");
            Check(!OK(p,approx,depth:1),"strict depth");
            Check(!OK(p,approx,count:1) && !OK(p,approx,mean:.001),"inconsistent exact metrics");
        }
        foreach(int p in new[]{1,2})
        {
            int peak=p==1?12:32,count=p==1?10:40,depth=p==1?1:5;
            double mean=p==1?.025:.09;
            Check(OK(p,true,peak,count,depth,mean),"opt-in inclusive limit");
            Check(!OK(p,true,peak+1,count,depth,mean),"peak over budget");
            Check(!OK(p,true,peak,count+1,depth,mean),"pixel count over budget");
            Check(!OK(p,true,peak,count,depth+1,mean),"depth over budget");
            Check(!OK(p,true,peak,count,depth,mean+.0001),"mean over budget");
            Check(!OK(p,true,peak,count,depth,mean,9999),"fractional pixel limit");
        }
        Check(!OK(-1,true) && !OK(3,true),"unknown preset");
        Check(!OK(2,true,-1) && !OK(2,true,256) && !OK(2,true,size:0),"invalid range");
        Check(!OK(2,true,count:-1) && !OK(2,true,depth:-1),"negative counts");
        foreach(double bad in new[]{-1,double.NaN,double.PositiveInfinity})Check(!OK(2,true,mean:bad),"invalid mean");
        Console.WriteLine($"PASS {checks-start} strict and opt-in color, depth, profile and input-boundary checks");
    }
    static void Timings()
    {
        int start=checks;
        Check(!Search.Regressed(10,8,0),"improvement");
        Check(!Search.Regressed(1,1.79,0) && Search.Regressed(1,1.81,0),"absolute margin");
        Check(!Search.Regressed(10,12,0) && Search.Regressed(10,12.00001,0),"relative margin");
        Check(!Search.Regressed(10,16,2) && Search.Regressed(10,16.00001,2),"noise margin");
        foreach(double bad in new[]{-1,0,double.PositiveInfinity,double.NaN})
        {
            Check(Search.Regressed(bad,1,0),"invalid before");
            Check(Search.Regressed(1,bad,0),"invalid after");
            if(bad!=0) Check(Search.Regressed(1,1,bad),"invalid noise");
        }
        Console.WriteLine($"PASS {checks-start} timing-veto checks with synthetic values");
    }
    static void Main()
    {
        CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
        Console.WriteLine("Standalone C# policy tests. No Unity, VRChat, rendered frames or GPU performance measurements.");
        Rooms(16,16); Rooms(4096,2); Counterexamples(); RandomScenes(); Invalid(); Quality(); Timings();
        Console.WriteLine($"PASS {checks} assertions");
    }
}
