// Compile alongside Assets/Teleology/Editor/Spatial.cs, outside Unity.
using System;
using System.Linq;
using System.Collections.Generic;
using Teleology;
using Item=Teleology.Spatial.Item;

static class SpatialTests
{
    static void Require(bool ok,string name)
    {if(!ok) throw new Exception(name);}

    static Item Cube(int i,float x,float z) => new Item(i,24,36,x,0,z,.25f,.25f,.25f);
    static void Randomized()
    {
        Random rng=new Random(446);
        for(int seed=0;seed<250;seed++)
        {
            int cap=rng.Next(2,257), num=rng.Next(1,1025);
            float span=rng.Next(2,65);
            var items=new Item[num];
            for(int i=0;i<num;i++)
            {
                float Pos()=> (float)(rng.NextDouble()-.5)*(seed%5)*14;
                float Rad()=> (float)rng.NextDouble();
                int v=seed%2==0?24:rng.Next(20,28000);
                items[i]=new Item(i,v,3*v,Pos(),Pos(),Pos(),Rad(),Rad(),Rad());
            }
            var groups=Spatial.Partition(items,cap,span);
            Require(groups.SelectMany(g=>g).OrderBy(i=>i).SequenceEqual(Enumerable.Range(0,num)),"conservation");
            var again=Spatial.Partition(items.Reverse().ToArray(),cap,span);
            string Key(List<int[]> batches) => string.Join("/",batches.Select(g=>string.Join(",",g.OrderBy(i=>i))));
            Require(Key(groups)==Key(again),"input order invariance");
            foreach(var g in groups)
            {
                Require(g.Length>0 && g.Length<=cap,"count");
                Require(g.Sum(i=>items[i].Vertices)<=60000 && g.Sum(i=>items[i].Indices)<=360000,"mesh");
                for(int k=0;k<3;k++)
                    Require(g.Max(i=>items[i].Center(k)+items[i].Radius(k))-
                            g.Min(i=>items[i].Center(k)-items[i].Radius(k))<=span+.00001f,"span");
            }
        }
    }
    static void Main()
    {
        Require(Spatial.Partition(Array.Empty<Item>(),2,2).Count==0,"empty");
        var rooms=Enumerable.Range(0,100).Select(i=>Cube(i,i<30?0:100,0)).ToArray();
        var r=Spatial.Partition(rooms,128,12);
        Require(r.Count==2 && r.First().Length==30 && r.Last().Length==70,"gap");
        var big=Enumerable.Range(0,8).Select(i=>new Item(i,24,180000,0,0,0,1,1,1)).ToArray();
        Require(Spatial.Partition(big,128,12).Count==4,"index cap");
        Require(!Spatial.PreferTable(648*8,552*8,8,1),"small group waste");
        Require(Spatial.PreferTable(648*128,552*4096,4096,32),"repeated template");
        Randomized();
        Console.WriteLine("PASS 250 randomized trials, empty, room gap, index limit, table cost checks");
        var grid=Enumerable.Range(0,4096).Select(i=>Cube(i,i%64,i/64)).ToArray();
        Console.WriteLine("cap,span_m,groups,mean_groups_in_16m_view,mean_objects_submitted,extra_vs_256,template_table_bytes,direct_bytes");
        foreach(int cap in new[]{16,32,64,128,256})
        {
            var chunks=Spatial.Partition(grid,cap,16);
            int cameras=0,submitted=0,drawn=0;
            for(int x=0;x<=48;x++) for(int z=0;z<=48;z++)
            {
                cameras++;
                foreach(var c in chunks)
                {
                    if(c.Min(i=>grid[i].X)>=x+16||c.Max(i=>grid[i].X)<x||
                       c.Min(i=>grid[i].Z)>=z+16||c.Max(i=>grid[i].Z)<z) continue;
                    drawn++; submitted+=c.Length;
                }
            }
            int bytes=chunks.Select(c=>c.Length).Distinct().Sum()*648+grid.Length*64;
            double mean=submitted/(double)cameras;
            Console.WriteLine(FormattableString.Invariant($"{cap},16,{chunks.Count},{drawn/(double)cameras:F2},{mean:F2},{mean-256:F2},{bytes},{grid.Length*552}"));
        }
    }
}
