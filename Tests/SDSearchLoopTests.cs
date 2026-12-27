using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using Loop=Teleology.SDSearchLoop;
using P=Teleology.SDTrialPolicy;
using Score=Teleology.SDTrialPolicy.Score;
using Gene=Teleology.SDSearchLoop.Gene;

static class SDSearchLoopTests
{
    static int checks,iterations,crossed,newChildren,retained;
    static void Check(bool ok,string message)
    {
        if(!ok)throw new Exception(message);
        checks++;
    }
    static void Reject<T>(Action a) where T:Exception
    {
        try{a();}
        catch(T){checks++;return;}
        throw new Exception("Accepted invalid operation");
    }
    static Loop.Context Context(int mask=127,int ranks=8,int slices=127)=>
        new Loop.Context(mask,ranks,slices,1500,3000000,.83,1.6,1.3);
    static Score Good(double ratio=.8)=>new Score(ratio,.03,false);
    static void Transactions()
    {
        var empty=new Loop(Context(0),3,int.MaxValue);
        Check(empty.Next()==null && empty.Count==0 && empty.Cells==0,"empty search");
        var m=new Loop(Context(),1,0);var data=m.Export();
        Reject<InvalidOperationException>(()=>m.Feedback(null,true,Good(),3,4,5));
        var p=m.Next();
        Reject<InvalidOperationException>(()=>m.Next());
        Reject<InvalidOperationException>(()=>m.Feedback(new Loop(Context(),1,1).Next(),true,Good(),3,4,5));
        Reject<ArgumentException>(()=>m.Feedback(p,true,Good(),P.Far,0,1));
        Reject<ArgumentException>(()=>m.Feedback(p,true,Good(),3,0,0));
        Reject<ArgumentException>(()=>m.Feedback(p,true,Good(),3,6,5));
        Reject<ArgumentException>(()=>m.Feedback(p,true,Good(),3,-1,5));
        Check(!m.Load(data) && data==m.Export() && m.Count==0 && m.Cells==0,"pending state");
        m.Feedback(p,true,Good(),3,5,5);
        Reject<InvalidOperationException>(()=>m.Feedback(p,true,Good(),3,5,5));
        Check(!m.Load(data) && m.Next()==null && m.Count==1 && m.Cells==1 && m.Learned==1,"lower trial limit");
        var bad=new Loop(Context(),41,100);int n=0;
        var scores=new[]{default,Good(double.NaN),Good(0),Good(-1),Good(1.5),Good(double.PositiveInfinity),
            new Score(.4,.1,true),new Score(.5,-1,false),new Score(.5,double.NaN,false),
            new Score(.5,double.PositiveInfinity,false),Good(.2),Good(.2)};
        while((p=bad.Next())!=null)
        {
            Check(p.From==0 && p.Other==0,"invalid parent");
            int i=n++%scores.Length;
            bad.Feedback(p,i!=10,scores[i],i==11?0:p.Plan.Mask,0,1);
            Check(n<=24 && bad.Cells==0 && bad.Depth==1,"bad/no-op result archived");
        }
        Check(n==24 && bad.Learned==24,"penalty feedback");
        var clamp=new Loop.Context(127,0,127,int.MaxValue,long.MaxValue,double.NaN,double.PositiveInfinity,-1);
        Check(clamp.Mask==23 && clamp.Slices==19 && clamp.Ranks==1 && clamp.Size==1 && clamp.Density<=1 &&
            clamp.Reuse==0 && clamp.Pixel==0 && clamp.Submit==0,"context boundaries");
    }

    static void Bounds(Gene g,Loop.Context c)
    {
        Check(g.Mask>0 && (g.Mask&~c.Mask)==0 && (g.Mask&~31)==0,"requested exact flags only");
        Check(g.Rank>=0 && g.Rank<c.Ranks && g.Recipe>=0 && g.Recipe<=15,"rank & recipe");
        Check((g.Mask&P.Layout)!=0 || (g.Rank==0 && g.Recipe==0),"layout leaked");
        Check(!g.Late || (g.Mask&(P.Layout|P.Walls))==(P.Layout|P.Walls),"order dependency");
        Check(!g.Swap || (g.Mask&3)==3,"material dependency");
        Check(g.Slice==0?g.Side==0:(g.Slice&g.Mask&c.Slices)==g.Slice && (g.Slice&(g.Slice-1))==0 &&
            (g.Side==1 || g.Side==2) && g.First(g.Slice)==g.Side,"slice");
        Check(g.SpanFactor>0 && g.SpanFactor<=1 && g.BudgetFactor>0 && g.BudgetFactor<=1,"cap increase");
    }
    static void Exercise(int mask,int seed,int ranks,int slices)
    {
        var c=Context(mask,ranks,slices);
        var a=new Loop(c,seed,100);var b=new Loop(c,seed,24);
        var seen=new HashSet<int>();
        var accepted=new Dictionary<int,(int number,double reward)>();
        var line=new List<(int cell,bool passed)>();
        var parents=new Dictionary<int,Loop.Proposal>();
        var depth=0;
        while(true)
        {
            var p=a.Next();var q=b.Next();
            if(p==null){Check(q==null && a.Next()==null,"unstable exhaustion for mask "+mask+" seed "+seed);break;}
            iterations++;var g=p.Plan;
            Bounds(g,c);
            Check(q!=null && g.Key==q.Plan.Key && p.Value==q.Value && p.Description==q.Description,"replay");
            Check(double.IsFinite(p.Value) && seen.Add(g.Key) && seen.Count<=24 && p.Number==seen.Count,"unique trials");
            if(a.Count==0)Check(g.Mask==c.Mask && g.Key==c.Mask && p.Operator==-1,"baseline first");
            Check((p.Operator==4)==(p.Other!=0),"crossover arity");
            int generation=1;
            foreach(int id in new[]{p.From,p.Other})if(id!=0)
            {
                Check(accepted.Values.Any(e=>e.number==id),"not current elite");
                generation=Math.Max(generation,parents[id].Generation+1);
            }
            if(p.Other!=0)
            {
                crossed++;
                Check(p.From!=p.Other && p.From>0,"distinct parents");
                var x=parents[p.From].Plan;var y=parents[p.Other].Plan;
                Check((g.Mask&~(x.Mask|y.Mask))==0 && (g.Mask&x.Mask&y.Mask)==(x.Mask&y.Mask),"parent bits");
                if((g.Mask&P.Layout)!=0)
                    Check(g.Recipe==((x.Recipe&3)|(y.Recipe&12)) && (g.Rank==x.Rank || g.Rank==y.Rank),"recombined layout");
            }
            if(p.From!=0 && (g.Slice!=0 || g.Recipe!=0 || g.Swap))newChildren++;
            Check(p.Generation==generation,"ancestry depth");
            depth=Math.Max(generation,depth);
            int i=a.Count;
            int applied=i%11==10?0:i%3==0?g.Mask&-g.Mask:g.Mask;
            int bytes=(i%5)*25;
            bool eligible=i%7!=6;
            double ratio=i%9==8?1.2:.9-.1*(i%5);
            var score=Good(ratio);
            bool pass=eligible && ratio<=1 && applied!=0;
            int cell=pass?applied+32*(bytes==0?0:Math.Min(4,1+bytes/25)):-1;
            double reward=Math.Min(1,Math.Max(0,(1-ratio-.03)*3));
            if(pass)
            {
                if(!accepted.TryGetValue(cell,out var current) || current.reward<reward)
                    accepted[cell]=(p.Number,reward);
                else retained++;
            }
            parents[p.Number]=p;line.Add((cell,pass));
            a.Feedback(p,eligible,score,applied,bytes,100);
            b.Feedback(q,eligible,score,applied,bytes,100);
            Check(a.Cells==accepted.Count && a.Depth==depth && a.Learned==a.Count,"archive count or depth");
        }
        int possible=0;
        for(int m=1;m<32;m++)if((m&c.Mask)==m)
        {
            int sides=1;
            foreach(int bit in new[]{P.Native,P.Custom,P.Mesh})if((c.Slices&m&bit)!=0)sides+=2;
            int order=(m&3)==3?2:1;
            if((m&(P.Layout|P.Walls))==(P.Layout|P.Walls))order*=2;
            int layouts=(m&P.Layout)==0?1:16*c.Ranks;
            possible+=sides*order*layouts;
        }
        Check(a.Count==Math.Min(24,possible),"incomplete search mask "+mask+" seed "+seed);
        Check(a.Table==b.Table && a.Export()==b.Export(),"reproducible trace");
        var lines=a.Table.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries);
        Check(lines.Length==a.Count+1,"log length");
        for(int i=0;i<a.Count;i++)
        {
            var fields=lines[i+1].Split('\t');
            Check(fields.Length==20 && int.Parse(fields[19])==line[i].cell && bool.Parse(fields[13])==line[i].passed,"log attribution");
        }
    }
    static void SmallSpaces()
    {
        foreach(int seed in Enumerable.Range(0,32))
        foreach(var e in new[]{(0,0,0),(P.Mesh,0,1),(P.Mesh,P.Mesh,3),(P.Custom,P.Custom,3),
              (P.Native,127,3),(P.Walls,127,1),(P.Walls|P.Mesh,0,3),(P.Layout,0,16),(P.Native|P.Custom,0,4),(P.Native|P.Custom,127,16)})
        {
            var m=new Loop(Context(e.Item1,1,e.Item2),seed,24);
            var seen=new HashSet<int>();
            for(var p=m.Next();p!=null;p=m.Next())
            {
                Check(seen.Add(p.Plan.Key) && seen.Count<=e.Item3,"small space duplicate");
                m.Feedback(p,true,Good(),p.Plan.Mask,0,1);
            }
            Check(seen.Count==e.Item3,"small space "+e.Item1+" seed "+seed+" count "+seen.Count+"/"+e.Item3);
        }
    }
    static void Learning()
    {
        int changed=0,carry=0;
        for(int seed=0;seed<24;seed++)
        {
            var left=new Loop(Context(),seed,20);var right=new Loop(Context(),seed,20);
            int firstDifference=-1;
            for(int i=0;i<20;i++)
            {
                var a=left.Next();var b=right.Next();
                if(firstDifference<0 && a.Plan.Key!=b.Plan.Key)firstDifference=i;
                left.Feedback(a,true,Good((a.Plan.Mask&P.Mesh)!=0?.6:.99),a.Plan.Mask,0,1);
                right.Feedback(b,true,Good((b.Plan.Mask&P.Mesh)==0?.6:.99),b.Plan.Mask,0,1);
            }
            if(firstDifference>0)changed++;
            var l=new Loop(Context(),seed,5);var r=new Loop(Context(),seed,5);
            Check(l.Load(left.Export()) && r.Load(right.Export()) && l.Learned==20 && l.Cells==0,"load examples, not elites");
            var saved=l.Export();
            Check(!l.Load("garbage") && saved==l.Export(),"bad import mutated model");
            var p=l.Next();var q=r.Next();
            Check(p.Plan.Key==31 && q.Plan.Key==31,"loaded prior bypassed baseline");
            l.Feedback(p,true,Good(),p.Plan.Mask,0,1);r.Feedback(q,true,Good(),q.Plan.Mask,0,1);
            if(l.Next().Plan.Key!=r.Next().Plan.Key)carry++;
        }
        Check(changed>=18 && carry>=12,"learning did not change proposals");
        Console.WriteLine("Opposing synthetic feedback changed "+changed+"/24 searches and "+carry+"/24 first offspring after reload");
    }
    public static void Main()
    {
        CultureInfo.CurrentCulture=CultureInfo.GetCultureInfo("fr-FR");
        Transactions();
        for(int mask=0;mask<128;mask++)Exercise(mask,mask*3,mask%11-1,mask%2==0?127:19);
        Check(crossed>0 && newChildren>0 && retained>0,"missing operator coverage");
        SmallSpaces();Learning();
        Console.WriteLine("PASS "+checks+" loop checks, "+iterations+" paired trials, "+crossed+" crossovers, "+newChildren+" derived slice/recipe/order proposals");
    }
}
