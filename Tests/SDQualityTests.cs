using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Teleology;
using UnityEngine;
using Q=Teleology.SDQuality;

internal static class SDQualityTests
{
    static int checks;
    static void Check(bool ok,string why)
    {
        if(!ok)throw new Exception(why);
        checks++;
    }
    static void Reject(Action test)
    {
        try{test();}catch(InvalidOperationException){checks++;return;}
        throw new Exception("Malformed readback was accepted.");
    }
    static Q PairCamera(int size)
    {
        var qa=(Q)RuntimeHelpers.GetUninitializedObject(typeof(Q));
        var views=new List<SDView>();
        for(int i=0;i<2;i++)views.Add(new SDView(default,default,"eye "+i));
        const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
        typeof(Q).GetField("Views",flags).SetValue(qa,views);
        typeof(Q).GetField("size",flags).SetValue(qa,size);
        return qa;
    }
    static Q.Frame F(double ms,byte r,int size=1)
    {
        var f=new Q.Frame{Color=new Color32[size*size],Depth=new float[size*size],Ms=ms};
        f.Color[0]=new Color32{r=r};
        f.Depth[0]=.5f;
        return f;
    }
    static void Main()
    {
        var set=new Q.Set{Frames=new[]{F(10,1),F(1,2),F(2,4),F(500,8)}};
        Check(set.Median==6,"even median");
        Check(set.Frames[0].Ms==10,"no mutation");
        var pair=PairCamera(1);
        var hiddenBoth=new Q.Set{Frames=new[]{F(5,0),F(5,0)}};
        var hiddenFirst=new Q.Set{Frames=new[]{F(6,4),F(6,8)}};
        Check(!pair.Compare(set.Pair(1),hiddenBoth,0,false).Passed,"whole group masking is not proof");
        Check(pair.Compare(set.Pair(1),hiddenFirst,0,false).Passed,"isolated occluded target");
        Check(!pair.Compare(set.Pair(0),hiddenFirst,0,false).Passed,"first view pair");
        hiddenFirst.Frames[1].Depth[0]=.5000001f;
        var result=pair.Compare(set.Pair(1),hiddenFirst,0,false);
        Check(!result.Passed && result.Index==1 && result.Edges==1,"right eye depth difference");
        Reject(()=>pair.Compare(set,hiddenBoth,0,false));
        foreach(float depth in new[]{float.NaN,float.NegativeInfinity,-.001f,1.001f})
        {
            hiddenFirst.Frames[1].Depth[0]=depth;
            Reject(()=>pair.Compare(set.Pair(1),hiddenFirst,0,false));
            Reject(()=>pair.Compare(hiddenFirst,set.Pair(1),0,false));
        }
        const int size=256;
        var qa=PairCamera(size);
        var a=new Q.Set{Frames=new[]{F(1,0,size),F(2,0,size)}};
        var b=new Q.Set{Frames=new[]{F(2,0,size),F(3,0,size)}};
        for(int i=0;i<2;i++)
        {
            b.Frames[i].Color[size*size-1].a=5;
            Check(qa.Compare(a,b,1,true).Passed,"small difference allowed only with explicit approximation");
            Check(!qa.Compare(a,b,1,false).Passed,"no approximation actually applied");
            Check(!qa.Compare(a,b,0,true).Passed,"exact profile");
            b.Frames[i].Color[size*size-1].a=0;
        }
        b.Frames[0].Depth=null;
        Reject(()=>qa.Compare(a,b,0,false));
        Console.WriteLine($"PASS {checks} SDQuality checks on CPU buffers with Unity references. No camera or GPU.");
    }
}
