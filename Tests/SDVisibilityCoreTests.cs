using System;
using System.Linq;
using Teleology;
using Pixel=Teleology.HiZMath.Pixel;

static class SDVisibilityCoreTests
{
    static void Check(bool ok,string test)
    {
        if(!ok)throw new Exception(test);
    }
    static void Main()
    {
        Check(SDVisibilityCore.Signature(new[]{0,0,0},0xDEAD)==0xDEAD,"unobserved");
        Check(SDVisibilityCore.Signature(new[]{5,0,3},0xFE)==0xFB,"alternating and uncertain samples");
        var hits=new bool[,]{{true,false,false,false},{false,true,false,false},
            {true,true,false,false},{false,false,true,false},{false,false,false,true}};
        var work=new[]{12.0,8,30,1};var cost=new[]{2.0,2,2,2};
        var none=new bool[4];
        var picked=SDVisibilityCore.Select(hits,work,cost,none,4);
        Check(picked.SequenceEqual(new[]{3,2}) && !none.Any(x=>x),"overlap, contribution and expensive last wall");
        Check(SDVisibilityCore.Select(hits,work,cost,new[]{false,false,true,false},1).SequenceEqual(new[]{2}),"certificate");
        Check(SDVisibilityCore.Select(hits,work,cost,none,0).Length==0,"zero slots");
        var random=new Random(1391);
        for(int i=0;i<500000;i++)
        {
            float a=(float)(random.NextDouble()*2e6-1e6);
            float b=i%4==0?a:(float)(random.NextDouble()*2e6-1e6);
            SDVisibilityCore.Interval(Math.Min(a,b),Math.Max(a,b),out float c,out float e);
            Check(e>0 && (double)c-e<=Math.Min(a,b) && (double)c+e>=Math.Max(a,b),"bound");
        }
        bool caught=false;
        try{SDVisibilityCore.Interval(float.NaN,1,out _,out _);}catch(ArgumentOutOfRangeException){caught=true;}
        Check(caught,"nan");
        int checks=0;
        foreach(int size in new[]{32,64,128,256})
        for(int slots=1;slots<=4;slots++)
        {
            int w=4*size,h=2*size,k=slots==1?1:2;
            var layers=Enumerable.Range(0,slots).Select(i=>Enumerable.Range(0,w*h)
                .Select(j=>j%193==0?default:new Pixel(1+i,9+i+j%7)).ToArray()).ToArray();
            var atlas=HiZMath.Join(layers,size);
            while(h>=2)
            {
                Check(atlas.Length==k*k*w*h,"dimensions");
                for(int slot=0;slot<k*k;slot++)
                for(int row=0;row<h;row++)
                for(int x=0;x<w;x++)
                {
                    var q=atlas[((slot>>1)*h+row)*k*w+(slot&1)*w+x];
                    Pixel p=slot<slots?layers[slot][row*w+x]:default;
                    Check(p.Near==q.Near && p.Far==q.Far,"probe bleed");checks++;
                }
                layers=layers.Select(l=>HiZMath.Reduce(l,w,h)).ToArray();
                atlas=HiZMath.Reduce(atlas,w*k,h*k);
                w/=2;h/=2;
            }
        }
        Console.WriteLine("PASS signature, marginal wall costs, 500000 bounds, nonfinite guard, "+checks+" probe cells across all sampled mips and 1-4 slots");
    }
}
