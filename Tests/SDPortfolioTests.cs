using System;
using System.Collections.Generic;
using System.Linq;
using Solver=Teleology.SDPortfolio;
using Pick=Teleology.SDPortfolio.Pick;
using Option=Teleology.SDPortfolio.Option;

static class SDPortfolioTests
{
    static int checks;
    static void Require(bool ok,string label)
    {
        if(!ok)throw new Exception(label);
        checks++;
    }
    static Option O(string key,long bytes,double gain,double validation=1)=>
        new Option{Key=key,Bytes=bytes,Gain=gain,ValidationGain=validation};
    static void Reject(Action test)
    {
        try{test();}
        catch(Exception e) when(e is ArgumentException || e is OverflowException){checks++;return;}
        throw new Exception("Accepted invalid problem");
    }
    static int Compare(Pick x,Pick y,List<Option[]> b)
    {
        int c=y.Gain.CompareTo(x.Gain);
        if(c==0)c=x.Bytes.CompareTo(y.Bytes);
        for(int i=0;i<b.Count && c==0;i++)
        {
            int a=x.Indices[i],d=y.Indices[i];
            c=a<0 || d<0 ? a.CompareTo(d) : string.CompareOrdinal(b[i][a].Key,b[i][d].Key);
        }
        return c;
    }
    static List<Pick> Enumerate(List<Option[]> b,long budget,int k)
    {
        var result=new List<Pick>();
        var state=new int[b.Count];
        void Visit(int i,long cost,double score,double validation)
        {
            if(i==b.Count)
            {
                result.Add(new Pick{Bytes=cost,Gain=score,ValidationGain=validation,Indices=state.ToArray()});
                return;
            }
            state[i]=-1; Visit(i+1,cost,score,validation);
            for(int j=0;j<b[i].Length;j++)
            {
                var o=b[i][j];
                state[i]=j;
                if(o.Bytes<=budget-cost)Visit(i+1,cost+o.Bytes,score+o.Gain,validation+o.ValidationGain);
            }
        }
        Visit(0,0,0,0);
        result.Sort((a,d)=>Compare(a,d,b));
        return result.Take(k).ToList();
    }
    static void Audit(List<Option[]> b,long budget,List<Pick> actual)
    {
        Require(actual.Count>=1,"missing baseline");
        for(int i=0;i<actual.Count;i++)
        {
            var a=actual[i];long bytes=0;double score=0,val=0;
            Require(a.Indices.Length==b.Count,"incomplete assignment");
            for(int j=0;j<b.Count;j++)
            {
                int k=a.Indices[j];
                Require(k>=-1 && k<b[j].Length,"out of range");
                if(k<0)continue;
                var o=b[j][k];
                bytes=checked(bytes+o.Bytes);
                score+=o.Gain;val+=o.ValidationGain;
            }
            Require(bytes==a.Bytes && bytes<=budget && score==a.Gain && val==a.ValidationGain,"wrong portfolio totals");
            if(i>0)Require(Compare(actual[i-1],a,b)<0,"duplicate or unsorted results");
        }
    }
    static void CompareOracle(List<Option[]> b,long budget,int k)
    {
        var expected=Enumerate(b,budget,k);
        var actual=Solver.Solve(b,budget,k);
        Audit(b,budget,actual);
        Require(actual.Count==expected.Count,"wrong result count");
        for(int i=0;i<actual.Count;i++)
            Require(actual[i].Exact && actual[i].Indices.SequenceEqual(expected[i].Indices),"oracle mismatch");
    }
    static void Tiny()
    {
        CompareOracle(new List<Option[]>(),0,4);
        CompareOracle(new List<Option[]>{new Option[0],new[]{O("free",0,10)},new[]{O("costly",2,1)}},0,3);
        var trap=new List<Option[]>{
            new[]{O("big",8,8),O("small",2,4)},
            new[]{O("second",5,7)},
            new[]{O("third",3,3)}
        };
        CompareOracle(trap,10,100);
        var first=Solver.Solve(trap,10,2)[0];
        Require(first.Gain==14 && first.Bytes==10,"knapsack trap");
        // Dominated alternatives are needed when the best layout fails A/B.
        var fallback=new List<Option[]>{new[]{O("a",1,20),O("b",2,19),O("c",3,18)},new[]{O("z",1,1)}};
        CompareOracle(fallback,3,10);
        CompareOracle(new List<Option[]>{new[]{O("b",1,2,9),O("a",1,2,1)},new[]{O("c",1,1)}},2,8);
        var noLeak=new List<Option[]>{new[]{O("a",1,6,1),O("b",1,5,5000)}};
        Require(Solver.Solve(noLeak,1,2)[0].Indices[0]==0,"validation leakage");
        var dup=new List<Option[]>{new[]{O("A",4,3),O("A",4,3)}};
        var pd=Solver.Solve(dup,4,8);
        Require(pd.Count==2 && pd[0].Indices[0]==0 && pd[1].Indices[0]==-1,"dedupe and skip");
        CompareOracle(new List<Option[]>{new[]{O("a",long.MaxValue,2),O("b",long.MaxValue-1,1)},
            new[]{O("c",1,2)}},long.MaxValue,8);
        // 16 binary buckets test the exact frontier threshold. All points trade
        // bytes for proportional gain, so none is strictly better for free.
        var edge=Enumerable.Range(0,16).Select(i=>new[]{O("x",1<<i,1<<i)}).ToList();
        CompareOracle(edge,46389,11);
        var rng=new Random(101107);
        for(int n=0;n<750;n++)
        {
            var b=new List<Option[]>();
            for(int i=rng.Next(8);i>0;i--)
                b.Add(Enumerable.Range(0,rng.Next(5)).Select(j=>O((20-j).ToString(),rng.Next(20),rng.Next(1,20),rng.Next(1,10))).ToArray());
            CompareOracle(b,rng.Next(50),rng.Next(1,24));
        }
        Console.WriteLine("PASS 750 random small scenes and explicit exhaustive controls including 65,536 binary assignments");
    }
    static void Invalid()
    {
        int start=checks;
        Reject(()=>Solver.Solve(null,20,3));
        Reject(()=>Solver.Solve(new List<Option[]>(),-2,3));
        Reject(()=>Solver.Solve(new List<Option[]>(),0,0));
        Reject(()=>Solver.Solve(new List<Option[]>(),0,1025));
        Reject(()=>Solver.Solve(new List<Option[]>{null},0,2));
        foreach(var invalid in new[]{null,O("",1,1),O(" ",0,1),O("x",-1,1),O("x",1,-1),O("x",1,0),O("x",1,1,0),
            O("x",1,double.NaN),O("x",1,double.PositiveInfinity),O("x",1,1,double.NaN),O("x",1,1,double.NegativeInfinity)})
            Reject(()=>Solver.Solve(new List<Option[]>{new[]{invalid}},1,2));
        Reject(()=>Solver.Solve(new List<Option[]>{new[]{O("same",2,3),O("same",4,3)}},5,2));
        foreach(var o in new[]{O("x",0,double.MaxValue),O("x",0,1,double.MaxValue)})
            Reject(()=>Solver.Solve(new List<Option[]>{new[]{o},new[]{o}},0,2));
        Console.WriteLine("PASS "+(checks-start)+" malformed and overflow inputs rejected");
    }
    static void Large()
    {
        var adversary=Enumerable.Range(0,24).Select(i=>new[]{O("p",1<<i,1<<i)}).ToList();
        var beam=Solver.Solve(adversary,10000007,5);
        Audit(adversary,10000007,beam);
        Require(beam.Count==5 && beam.All(x=>!x.Exact),"bounded approximation disclosure");
        var many=new List<Option[]>{Enumerable.Range(1,70000).Select(i=>O(i.ToString(),i,i)).ToArray()};
        var optimal=Solver.Solve(many,70000,7);
        Audit(many,70000,optimal);
        Require(optimal.Count==7 && optimal.All(x=>x.Exact) && optimal[0].Gain==70000,"chunk continuity");
        var rng=new Random(11103);
        var scene=Enumerable.Range(0,2048).Select(i=>Enumerable.Range(0,6)
            .Select(j=>O(j.ToString(),rng.Next(1024,180000),rng.Next(1,100000),rng.Next(1,80000))).ToArray()).ToList();
        const long budget=64L*1024*1024;
        var a=Solver.Solve(scene,budget,6);
        var b=Solver.Solve(scene,budget,6);
        Audit(scene,budget,a);
        Require(a.Count==6 && b.Count==6 && a.All(p=>!p.Exact),"scene budget solution");
        for(int i=0;i<a.Count;i++)Require(a[i].Indices.SequenceEqual(b[i].Indices),"unstable fallback");
        Console.WriteLine("PASS bounded 2,048 buckets, 12,288 alternatives, six repeatable portfolios within 64 MiB, best "+a[0].Bytes+" bytes");
        var unrestricted=Solver.Solve(scene,long.MaxValue,4);
        Audit(scene,long.MaxValue,unrestricted);
        Require(unrestricted.All(p=>p.Exact) && unrestricted[0].Gain==scene.Sum(bucket=>bucket.Max(t=>t.Gain)),"unrestricted budget exactness");
        Console.WriteLine("PASS 70,000-way bucket, constrained adversary, large non-binding budget exactness");
    }
    static void Main()
    {
        Tiny();Invalid();Large();
        Console.WriteLine("PASS "+checks+" assertions, synthetic objective, no frame-time measurement");
    }
}
