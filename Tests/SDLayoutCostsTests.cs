using System;
using System.Linq;
using System.Collections.Generic;
using Teleology;
using Item=Teleology.Spatial.Item;
using Menu=Teleology.SDLayoutCosts.Menu;
using Move=Teleology.SDLayoutCosts.Move;
using Rates=Teleology.SDLayoutCosts.Rates;
using Costs=Teleology.SDLayoutCosts;

static class SDLayoutCostsTests
{
    static int checks;
    static readonly Rates normal=new Rates(1,1,1);
    static void Check(bool ok,string why)
    {
        if(!ok)throw new Exception(why);
        ++checks;
    }
    static void Near(double x,double y,string why)
    {
        Check(double.IsFinite(x) && double.IsFinite(y) && Math.Abs(x-y)<1e-9*Math.Max(1,Math.Abs(y)),why);
    }
    static void Reject(Action a)
    {
        try{a();}
        catch(Exception e) when(e is InvalidOperationException || e is ArgumentException || e is OverflowException)
        {++checks;return;}
        throw new Exception("invalid input accepted");
    }
    static Item Box(int id,int vertices=8)=>new Item(id,vertices,12,id/4*20+(id%4)*.3f,0,0,.1f,.1f,.1f);
    static Move Split(int id,int code,long bytes,double gain,double check)=>
        new Move{Ids=new[]{id},Code=code,Bytes=bytes,Gain=gain,Check=check};
    static Menu Pair(ulong first,ulong second,double area,double hiddenArea,Rates rates,
        ulong envelope=0,bool oddOnly=false)
    {
        var masks=new[]{first,second};
        var pixels=masks.Select(mask=>Enumerable.Range(0,4).Select(i=>
            oddOnly && i%2==0?0.0:(mask&(1UL<<i))!=0?area:hiddenArea).ToArray()).ToArray();
        return Costs.Build(new[]{Box(0),Box(1)},masks,pixels,4,_=>envelope,rates,2,2,100000,true,new List<Move>());
    }
    static void PixelTests()
    {
        const ulong all=15,bothFirst=3;
        var visible=Pair(all,all,64,0,normal);
        Near(visible.Train,2*2*(384+8+64.0/128),"visible individual cost");
        Near(visible.Layouts.Single().Price.Gain,2*(384-2*64*.005/128),"visible gain");
        Check(Pair(all,all,2000000,0,normal).Layouts.Count==0,"visible high pixel load veto");
        var partial=Pair(all,bothFirst,64,8000,normal);
        Near(partial.Train,3*(384+8+64.0/128),"hidden individual cost");
        Near(partial.Layouts.Single().Price.Gain,partial.Train-2*(384+16)-(3*64*1.005+8000*.04)/128,
            "hidden shading reserve");
        Check(Pair(all,bothFirst,64,1500000,normal).Layouts.Count==0,"occluded pixel penalty");
        var cpu=new Rates(2,.65,.5);var gpu=new Rates(.7,1.5,2);
        Check(Pair(all,bothFirst,64,1500000,cpu).Layouts.Count==1 &&
              Pair(all,bothFirst,64,1500000,gpu).Layouts.Count==0,"CPU/GPU strategy change on same input");
        Check(Pair(all,bothFirst,64,1500000,normal,0,true).Layouts.Count==0,"odd validation pixels veto");
        Check(Pair(all,all,64,0,normal,0,true).Layouts.Single().Price.Gain>
              Pair(all,all,64,0,normal,0,true).Layouts.Single().Price.ValidationGain,"training held separate");
        Check(Pair(5,5,0,0,normal).Layouts.Count==0,"absent holdout veto");
        Check(Pair(0,0,800,800,normal).Layouts.Count==0,"absent on both folds");
        Check(Pair(3,3,0,0,normal).Layouts.Count==1 && Pair(3,3,0,0,normal,8).Layouts.Count==0,
              "combined envelope visible on extra validation camera");
        Console.WriteLine("PASS visibility, projected pixel load, CPU/GPU weights, independent held-out views and merged envelopes");
    }
    static void Audit(Menu menu,Item[] items,ulong[] masks,double[][] pixels,Rates r,
        long budget,Func<int[],ulong> envelope,int views)
    {
        double Score(int[] ids,int fold)
        {
            double total=0;
            for(int v=fold;v<views;v+=2)
            {
                ulong bit=1UL<<v;
                if(!ids.Any(i=>(masks[i]&bit)!=0) && (ids.Length==1 || (envelope(ids)&bit)==0))continue;
                total+=r.Submit;
                foreach(int i in ids)
                {
                    double charge=ids.Length==1 ? 1 : (masks[i]&bit)==0?.04:1.005;
                    total+=items[i].Vertices*r.Vertex+charge*pixels[i][v]*r.Pixel;
                }
            }
            return total;
        }
        double Single(int i,int fold)=>Score(new[]{i},fold);
        Near(menu.Train,items.Sum(x=>Single(x.Id,0)),"original costs / train");
        Near(menu.Test,items.Sum(x=>Single(x.Id,1)),"original costs / holdout");
        var keys=new HashSet<string>(StringComparer.Ordinal);
        foreach(var layout in menu.Layouts)
        {
            Check(layout.Moves.Length>0 && keys.Add(layout.Price.Key),"unique nonempty alternative");
            long bytes=0;
            var touched=new bool[items.Length];
            var totals=new double[2];
            foreach(var move in layout.Moves)
            {
                foreach(var id in move.Ids){Check(!touched[id],"split/merge overlap");touched[id]=true;}
                if(move.Code>0)
                {
                    Check(move.Ids.Length==1,"split cardinality");
                    bytes+=move.Bytes;
                    totals[0]+=Single(move.Ids[0],0)-move.Gain;
                    totals[1]+=Single(move.Ids[0],1)-move.Check;
                    continue;
                }
                Check(move.Ids.Length>=2,"merge cardinality");
                bytes+=move.Ids.Sum(i=>20L*items[i].Vertices+2L*items[i].Indices);
                for(int fold=0;fold<2;fold++)
                {
                    double merged=Score(move.Ids,fold);
                    double baseline=move.Ids.Sum(id=>Single(id,fold));
                    Check(merged<baseline*.99,"unprofitable group admitted");
                    Near(fold==0 ? move.Gain : move.Check,baseline-merged,"merge absolute gain");
                    totals[fold]+=merged;
                }
            }
            for(int i=0;i<items.Length;i++)
                if(!touched[i])for(int fold=0;fold<2;fold++)totals[fold]+=Single(i,fold);
            Check(bytes<=budget && bytes==layout.Price.Bytes,"budget accounting");
            Near(menu.Train-layout.Price.Gain,totals[0],"repriced training cost");
            Near(menu.Test-layout.Price.ValidationGain,totals[1],"repriced validation cost");
            var p=Costs.Reprice(layout.Moves.Reverse(),items.Length,budget);
            Check(p.Key==layout.Price.Key && p.Bytes==bytes,"stable move key");
            Near(p.Gain,layout.Price.Gain,"stable price");
            Near(p.ValidationGain,layout.Price.ValidationGain,"stable validation");
        }
    }
    static void Budget()
    {
        var items=Enumerable.Range(0,12).Select(i=>Box(i)).ToArray();
        var masks=items.Select(i=>15UL).ToArray();
        var pixels=items.Select(i=>new[]{10.0,20,30,40}).ToArray();
        long bytes=4*(8*20+2*12);
        Menu Build(long budget,params Move[] moves)
        {
            var menu=Costs.Build(items,masks,pixels,4,_=>15,normal,2,2,budget,true,moves.ToList());
            Audit(menu,items,masks,pixels,normal,budget,_=>15,4);return menu;
        }
        var full=Build(3*bytes);
        var two=Build(2*bytes);
        var one=Build(bytes);
        Check(Build(bytes-1).Layouts.Count==0,"infeasible plan");
        Check(full.Layouts.Max(x=>x.Price.Bytes)==3*bytes && two.Layouts.Max(x=>x.Price.Bytes)==2*bytes &&
            one.Layouts.Max(x=>x.Price.Bytes)==bytes,"subset sizes");
        Near(two.Layouts.Max(x=>x.Price.Gain),2*one.Layouts.Max(x=>x.Price.Gain),"budget gain recomputation");
        var mixed=Build(3*bytes,Split(0,1,100,200,150),Split(0,2,120,150,190),Split(8,1,170,400,450));
        Check(mixed.Layouts.Any(x=>x.Moves.Any(m=>m.Code>0) && x.Moves.Any(m=>m.Code==0)),"split and merge coexistence");
        Check(mixed.Layouts.Any(x=>x.Moves.Any(m=>m.Code==2)),"fallback split");
        var menus=new[]{mixed,two,one};
        var buckets=menus.Select(menu=>menu.Layouts.Select(l=>l.Price).ToArray()).ToList();
        var picks=SDPortfolio.Solve(buckets,3*bytes,6);
        var again=SDPortfolio.Solve(buckets,3*bytes,6);
        Check(picks.Count==6 && again.Count==6,"runner-up list");
        var keys=new HashSet<string>();
        for(int i=0;i<picks.Count;i++)
        {
            var pick=picks[i];
            Check(pick.Exact && pick.Gain>0 && pick.Bytes<=3*bytes,"runner up budget");
            Check(keys.Add(string.Join(",",pick.Indices)) && pick.Indices.SequenceEqual(again[i].Indices),"repeatable alternative");
            if(i!=0)Check(pick.Gain<=picks[i-1].Gain,"score rank");
            long cost=0;double train=0,test=0;
            for(int j=0;j<menus.Length;j++)if(pick.Indices[j]>=0)
            {
                var price=Costs.Reprice(menus[j].Layouts[pick.Indices[j]].Moves,items.Length,3*bytes-cost);
                cost+=price.Bytes;train+=price.Gain;test+=price.ValidationGain;
            }
            Near(train,pick.Gain,"full scene gains");Near(test,pick.ValidationGain,"full scene holdout");
            Check(cost==pick.Bytes,"whole scene after trimming");
        }
        Console.WriteLine("PASS 3 -> 2 -> 1 -> 0 affordable groups, recomputed costs including all singles, split vs merge, six deterministic whole-scene alternatives");
    }
    static void Randomized()
    {
        var rng=new Random(7401);
        int layouts=0;
        for(int t=0;t<120;t++)
        {
            int views=t==0?63:rng.Next(4,16);
            var items=Enumerable.Range(0,rng.Next(4,30)).Select(i=>Box(i,rng.Next(3,120))).ToArray();
            var masks=items.Select(o=>Enumerable.Range(0,views).Aggregate(0UL,(val,i)=>rng.Next(10)<8?val|(1UL<<i):val)).ToArray();
            var pixels=items.Select(o=>Enumerable.Range(0,views).Select(i=>rng.NextDouble()*28000).ToArray()).ToArray();
            var rates=new Rates(.6+rng.NextDouble(),.7+rng.NextDouble(),.5+rng.NextDouble()*1.5);
            long budget=rng.Next(500,43000);
            ulong Envelope(int[] ids)=>ids[0]%2==0?3UL:6UL;
            var menu=Costs.Build(items,masks,pixels,views,Envelope,rates,2,2,budget,true,new List<Move>());
            Audit(menu,items,masks,pixels,rates,budget,Envelope,views);
            layouts+=menu.Layouts.Count;
        }
        Check(layouts>100,"insufficient test coverage");
        Console.WriteLine("PASS 120 randomized groups, "+layouts+" independently repriced layouts, up to 63 cameras");
    }
    static void Invalid()
    {
        int start=checks;
        Reject(()=>new Rates(double.NaN,1,1));
        Reject(()=>new Rates(1,double.PositiveInfinity,1));
        Reject(()=>new Rates(1,0,1));
        Reject(()=>new Rates(1,1,-1));
        Reject(()=>new Rates(double.MaxValue,1,1));
        Reject(()=>new Rates(1,1,double.Epsilon));
        Reject(()=>Costs.Reprice(new[]{Split(0,1,1,double.MaxValue,1),Split(1,1,1,double.MaxValue,1)},2,2));
        Reject(()=>Pair(3,3,double.MaxValue,0,normal));
        var box=new[]{Box(0)};var mask=new ulong[]{3};var px=new[]{new[]{2.0,3.0}};
        var absent=new List<Move>();
        void Group(Item[] items,ulong[] masks,double[][] pixels,List<Move> splits) =>
            Costs.Build(items,masks,pixels,2,_=>3,normal,2,2,20,true,splits);
        Reject(()=>Group(null,mask,px,absent));
        Reject(()=>Group(box,null,px,absent));
        Reject(()=>Group(box,mask,null,absent));
        Reject(()=>Group(box,mask,new double[][]{null},absent));
        Reject(()=>Group(box,mask,px,null));
        Reject(()=>Costs.Build(box,mask,px,2,null,normal,2,2,20,true,absent));
        foreach(var bad in new[]{null,new Move{Ids=null,Code=1,Bytes=1,Gain=2,Check=3},
            new Move{Ids=new int[0],Code=1,Bytes=1,Gain=2,Check=3},
            Split(-1,1,1,1,1),Split(1,1,1,1,1),Split(0,-1,1,1,1),Split(0,0,1,1,1),
            Split(0,1,-1,1,1),Split(0,1,1,double.NaN,1)})
            Reject(()=>Group(box,mask,px,new List<Move>{bad}));
        var ok=Split(0,1,1,1,1);
        foreach(var bad in new[]{null,Split(2,1,1,1,1),Split(0,1,-1,1,1),Split(0,1,1,double.NaN,1),
            Split(0,1,0,1,1),Split(0,1,1,0,1),Split(0,1,1,1,-1),Split(0,0,1,1,1),Split(0,-1,1,1,1)})
            Reject(()=>Costs.Reprice(new[]{bad},2,100));
        Reject(()=>Costs.Reprice(new[]{ok,ok},2,100));
        Reject(()=>Costs.Reprice(new[]{ok,Split(1,1,long.MaxValue,1,1)},2,long.MaxValue));
        Reject(()=>Costs.Reprice(new[]{ok,new Move{Ids=new[]{0,1},Bytes=6,Gain=4,Check=2}},2,100));
        Reject(()=>Pair(1,1,0,0,default));
        Reject(()=>Pair(1,1,double.NaN,0,normal));
        Reject(()=>Pair(1,1,0,-1,normal));
        Console.WriteLine("PASS "+(checks-start)+" malformed cost and conflict tests");
    }
    static void Main()
    {
        PixelTests();Budget();Randomized();Invalid();
        Console.WriteLine("PASS "+checks+" assertions, modeled costs only");
    }
}
