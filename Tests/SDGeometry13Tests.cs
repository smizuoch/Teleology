using System;
using System.Collections.Generic;
using System.Linq;
using Teleology;
using Item=Teleology.Spatial.Item;

class SDGeometry13Tests
{
    static void Require(bool value,string reason)
    {
        if(!value)throw new Exception(reason);
    }
    static SDLayoutCosts.Menu Run(Item[] items,long budget,ulong[] observed=null)
    {
        return SDLayoutCosts.Build(items,Enumerable.Repeat(15UL,items.Length).ToArray(),
            items.Select(_=>new double[]{32,32,32,32}).ToArray(),4,_=>15UL,new SDLayoutCosts.Rates(1,1,1),
            3,12,budget,true,new List<SDLayoutCosts.Move>(),5,120,0,observed);
    }
    static int Grid(int vertices,int stride,long budget)
    {
        var grid=Enumerable.Range(0,4096).Select(i=>new Item(i,vertices,36,i%64*.16f,i/64*.16f,0,
            .07f,.07f,.07f,24,stride)).ToArray();
        var search=Run(grid,budget);
        int maximum=0;
        foreach(var layout in search.Layouts)
        {
            var ids=layout.Moves.SelectMany(m=>m.Ids).ToArray();
            Require(ids.Distinct().Count()==ids.Length,"overlap");
            Require(layout.Price.Bytes==ids.Length*(stride*vertices+72L) && layout.Price.Bytes<=budget,"byte accounting");
            maximum=Math.Max(maximum,ids.Length);
        }
        Console.WriteLine($"vertices={vertices} stride={stride} limit={budget} selectedMax={maximum} bytes={maximum*(stride*vertices+72L)}");
        return maximum;
    }
    static void Main()
    {
        Require(Grid(24,20,1048576L)<2000,"legacy cap");
        Require(Grid(8,12,1048576L)==4096,"solid eligibility");
        Require(Grid(8,12,688128L)==4096,"on boundary");
        Require(Grid(8,12,688127L)<4096,"one byte over");
        Require(Grid(16,20,1048576L)<4096,"textured cap");
        var mixed=Enumerable.Range(0,4).Select(i=>new Item(i,8,36,i,0,0,.1f,.1f,.1f,24,12+4*i)).ToArray();
        var observed=new ulong[]{1,1,5,5};
        var result=Run(mixed,864,observed);
        Require(result.Layouts.Any(l=>l.Price.Bytes==864),"mixed stride");
        Require(Run(mixed,863).Layouts.All(l=>l.Price.Bytes<=863 && l.Moves.Sum(m=>m.Ids.Length)<4),"mixed over budget");
        Require(result.Train==Run(mixed,864).Train && result.Test==Run(mixed,864).Test,"coverage masks changed evaluation");
        bool throws=false;
        try{Run(mixed,864,new ulong[]{1});}catch(ArgumentException){throws=true;}
        Require(throws,"short coverage");
        Console.WriteLine("PASS compact mesh selection, mixed layouts, capacity boundaries and independent coverage hints");
    }
}
