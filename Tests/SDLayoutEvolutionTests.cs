using System;
using System.Collections.Generic;
using System.Linq;
using Teleology;
using Item=Teleology.Spatial.Item;
using Costs=Teleology.SDLayoutCosts;
using Move=Teleology.SDLayoutCosts.Move;
using Menu=Teleology.SDLayoutCosts.Menu;

static class SDLayoutEvolutionTests
{
    static int assertions;
    static readonly Costs.Rates rate=new Costs.Rates(1,1,1);
    static void Check(bool ok,string reason)
    {
        if(!ok)throw new Exception(reason);
        assertions++;
    }
    static double Best(Menu m)=>m.Layouts.Select(l=>l.Price.Gain).DefaultIfEmpty(0).Max();
    static string Signature(Menu m)=>string.Join(";",m.Layouts.Select(l=>l.Method+"_"+l.Price.Key));

    static void Row()
    {
        // Sixteen blocks in a row. Only ten fit the vertex budget. Median
        // partitioning leaves two affordable blocks unbatched in the best case.
        var items=Enumerable.Range(0,16).Select(i=>new Item(i,8,12,i*.37f,0,0,.1f,.1f,.1f)).ToArray();
        const long bytes=1840;
        Menu Build(int rounds,ulong mask=15,ulong extra=0)=>
            Costs.Build(items,items.Select(t=>mask).ToArray(),items.Select(t=>new double[4]).ToArray(),
                4,ids=>mask|extra,rate,3,10,bytes,true,new List<Move>(),rounds,1,0);
        var fixedPlan=Build(0);
        var evolved=Build(6);
        Check(fixedPlan.Evaluated==0 && fixedPlan.Evolved==0 && fixedPlan.Rounds==0,"opt-out");
        Check(Best(fixedPlan)==7*384*2,"baseline model");
        Check(Best(evolved)==9*384*2,"new exact optimum at the known bound");
        Check(evolved.Layouts.Any(l=>l.Price.Bytes==bytes && l.Method.StartsWith("進化")),"new grouping");
        Check(evolved.Layouts.Count==fixedPlan.Layouts.Count+evolved.Evolved,"new count");
        Check(evolved.Rounds==6 && evolved.Evaluated<=48 && evolved.Evaluated>=40,"bounded evolution loop");
        Check(Signature(evolved)==Signature(Build(6)),"replay");
        Check(Signature(fixedPlan)==Signature(Build(-1)),"disabled search stable");
        Check(Build(10000).Rounds==24,"generation cap");
        Check(Build(6,5).Layouts.Count==0,"invisible validation fold veto");
        Check(Build(6,0).Layouts.Count==0,"invisible train fold veto");
        var gates=Costs.Build(items,items.Select(t=>3UL).ToArray(),items.Select(t=>new double[24]).ToArray(),
            24,ids=>0xaaaaaaUL,rate,3,10,bytes,true,new List<Move>(),6,1,0);
        Check(gates.Layouts.Count==0 && gates.Rejected>0,"validation envelope veto");
        Check(gates.Evaluated==evolved.Evaluated,"validation veto did not steer breeding");
        Console.WriteLine($"PASS 16 blocks, 1840-byte budget, best modeled saving {Best(fixedPlan)} -> {Best(evolved)} relative units");
    }

    static void Large()
    {
        Menu Run(int n)
        {
            var items=Enumerable.Range(0,n).Select(i=>new Item(i,8,12,i*.37f,0,0,.1f,.1f,.1f)).ToArray();
            return Costs.Build(items,new ulong[n],items.Select(t=>new double[2]).ToArray(),2,
                ids=>0,rate,3,10,long.MaxValue,true,new List<Move>(),24,int.MinValue,int.MaxValue);
        }
        var trimmed=Run(2049);
        Check(trimmed.Rounds==7 && trimmed.Evaluated<=7*8,"adaptive evaluation cap");
        var declined=Run(16385);
        Check(declined.Rounds==0 && declined.Evaluated==0,"large bucket keeps fixed policy");
        Console.WriteLine("PASS bounded work and large-bucket fallback");
    }

    static Move Split(int id,int code,int bytes,int gain)=>
        new Move{Ids=new[]{id},Code=code,Bytes=bytes,Gain=gain,Check=gain-.5};
    static void Splits()
    {
        var items=Enumerable.Range(0,2).Select(i=>new Item(i,64,96,i,0,0,.1f,.1f,.1f)).ToArray();
        var options=new List<Move>{Split(0,1,100,200),Split(0,2,90,100),Split(1,1,100,160),Split(1,2,50,130)};
        Menu Build(int generations)=>Costs.Build(items,new[]{3UL,3UL},new[]{new double[2],new double[2]},2,
            ids=>throw new Exception("clustering disabled"),rate,2,1,150,false,options,generations);
        var old=Build(0);var next=Build(5);
        Check(Best(old)==230 && Best(next)==330,"different split ranks per mesh");
        var best=next.Layouts.OrderByDescending(l=>l.Price.Gain).First();
        Check(best.Price.Key=="S0-1|S1-2" && best.Price.Bytes==150,"split selection");
        var pick=SDPortfolio.Solve(new List<SDPortfolio.Option[]>{next.Layouts.Select(l=>l.Price).ToArray()},150,1);
        Check(pick.Count==1 && pick[0].Gain==330,"consumable by portfolio");
        Console.WriteLine("PASS split choices mixed across meshes, 230 -> 330 relative units, portfolio selects the new layout");
    }

    static void Validate(Menu menu,Item[] items,ulong[] masks,double[][] pixels,Func<int[],ulong> envelope,
        int views,int minimum,float span,long budget)
    {
        double Cost(int[] ids,int parity)
        {
            ulong mask=ids.Length>1?envelope(ids):0UL;
            foreach(int id in ids)mask|=masks[id];
            double value=0;
            for(int v=parity;v<views;v+=2)
            {
                ulong bit=1UL<<v;
                if((mask&bit)==0)continue;
                value+=384;
                foreach(int id in ids)value+=items[id].Vertices+pixels[id][v]/128*
                    ((masks[id]&bit)==0?.04:ids.Length>1?1.005:1);
            }
            return value;
        }
        var plans=new HashSet<string>(StringComparer.Ordinal);
        foreach(var layout in menu.Layouts)
        {
            Check(plans.Add(layout.Price.Key),"unique");
            if(!layout.Method.StartsWith("進化"))continue;
            var touched=new HashSet<int>();long bytes=0;
            foreach(var move in layout.Moves)
            {
                var ids=move.Ids;
                foreach(int id in ids)Check(touched.Add(id),"disjoint");
                Check(ids.Length>=minimum && ids.Length<=256,"group limit");
                var vertices=ids.Sum(i=>items[i].Vertices);var indices=ids.Sum(i=>items[i].Indices);
                Check(vertices<=60000 && indices<=360000,"vertex/index limits");
                bytes+=vertices*20L+indices*2L;
                for(int axis=0;axis<3;axis++)
                {
                    double max=ids.Max(i=>(double)items[i].Center(axis)+items[i].Radius(axis));
                    double min=ids.Min(i=>(double)items[i].Center(axis)-items[i].Radius(axis));
                    Check(max-min<=span,"span");
                }
                for(int parity=0;parity<2;parity++)
                {
                    double baseline=ids.Sum(i=>Cost(new[]{i},parity)),after=Cost(ids,parity);
                    Check(after<.99*baseline,"both folds profitable");
                    Check(Math.Abs((baseline-after)-(parity==0?move.Gain:move.Check))<1e-6,"independent model");
                }
            }
            Check(bytes==layout.Price.Bytes && bytes<=budget,"real byte sum");
            Check(Costs.Reprice(layout.Moves,items.Length,budget).Key==layout.Price.Key,"replay");
        }
    }

    static void Scenes()
    {
        int improvements=0,later=0,newLayouts=0;
        var codes=new HashSet<string>();
        for(int s=0;s<48;s++)
        {
            int scene=s;
            int n=17+s%20,views=s==47?63:10,minimum=2+s%3;
            int seed=s-28;float span=2+s%7;
            int vtx=10+s%10;
            long budget=(n/2+s%4)*(20*vtx+48L);
            var items=Enumerable.Range(0,n).Select(i=>new Item(i,
                i==2 && scene%5==0?61000:vtx+(i*13+scene)%9,
                i==3 && scene%7==0?360001:24,
                (i%11)*.45f,(i/11)*.25f,(i*7%5)*.3f,.15f,.1f,.12f)).ToArray();
            ulong Envelope(int[] ids)
            {
                double min=ids.Min(i=>items[i].X-items[i].Rx);
                double max=ids.Max(i=>items[i].X+items[i].Rx);
                ulong bits=0;
                for(int v=0;v<views;v++)
                {
                    double x=v/2%5+(v%2)*.05;
                    if(max>x-1.7 && min<x+1.7)bits|=1UL<<v;
                }
                return bits;
            }
            var masks=items.Select(t=>Envelope(new[]{t.Id})).ToArray();
            var pixels=items.Select(t=>Enumerable.Range(0,views).Select(v=>(double)(t.Id*127+v*33+scene)%3000).ToArray()).ToArray();
            Menu Build(int rounds,int recipe)=>Costs.Build(items,masks,pixels,views,Envelope,rate,minimum,span,budget,
                true,new List<Move>(),rounds,seed,recipe);
            int r=s%16;
            var old=Build(0,r);var first=Build(1,r);var final=Build(8,r);
            Check(Signature(final)==Signature(Build(8,r)),"deterministic replay");
            Check(final.Layouts.Count==old.Layouts.Count+final.Evolved && final.Evolved<=12,"bounded extension");
            Check(final.Layouts.Take(old.Layouts.Count).Select(x=>x.Price.Key)
                .SequenceEqual(old.Layouts.Select(x=>x.Price.Key)),"baseline retained");
            Check(Best(final)>=Best(first),"later veto cannot evict an accepted top score");
            Validate(final,items,masks,pixels,Envelope,views,minimum,span,budget);
            if(Best(final)>Best(old)+.001)improvements++;
            if(Best(final)>Best(first)+.001)later++;
            newLayouts+=final.Evolved;
            if(s==0)for(int k=0;k<16;k++)codes.Add(string.Join(";",Build(8,k).Layouts.Select(l=>l.Price.Key)));
        }
        Check(improvements>0 && later>0 && newLayouts>=48,"new solutions from later rounds");
        Check(codes.Count>=3,"trial recipe changes grouping");
        Console.WriteLine($"PASS 48 deterministic scenes, {newLayouts} new layouts, {improvements} higher modeled savings vs fixed, {later} vs one generation");
    }
    static void Main()
    {
        Row();Splits();Scenes();Large();
        Console.WriteLine($"PASS {assertions} assertions, no Unity or GPU timing");
    }
}
