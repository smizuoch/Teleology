using System;
using System.Collections.Generic;
using System.Linq;
using Policy=Teleology.SDTrialPolicy;
using Score=Teleology.SDTrialPolicy.Score;
using static Teleology.SDTrialPolicy;

static class SDTrialPolicyTests
{
    static int checks;
    static void Check(bool ok,string label)
    {
        if(!ok)throw new Exception(label);
        checks++;
    }
    static void Near(double a,double b,string label)=>
        Check(double.IsFinite(a) && Math.Abs(a-b)<1e-11*Math.Max(1,Math.Abs(b)),label);
    static void Reject(int mask,int count,int ranks)
    {
        try{Schedule(mask,count,ranks);}
        catch(ArgumentOutOfRangeException){++checks;return;}
        throw new Exception("invalid parameters accepted");
    }
    static void Schedules()
    {
        int attempts=0,variants=0;
        for(int mask=0;mask<128;mask++)
        for(int count=1;count<=8;count++)
        foreach(int ranks in new[]{0,1,2,3,7,8,12,int.MaxValue})
        {
            int allowed=mask;
            if((allowed&Mesh)==0)allowed&=~(Far|Shader);
            if((allowed&Far)==0)allowed&=~Shader;
            if(ranks==0)allowed&=~Layout;
            var a=Policy.Schedule(mask,count,ranks);
            var b=Policy.Schedule(mask,count,ranks);
            ++attempts;variants+=a.Count;
            Check(a.Count<=count && a.Count==b.Count,"candidate limit");
            Check(allowed==0 ? a.Count==0 : a.Count>0 && a[0].Mask==allowed &&
                a[0].Rank==0 && !a[0].Late,"unmodified first candidate");
            var seen=new HashSet<(int,int,bool)>();
            for(int i=0;i<a.Count;i++)
            {
                var v=a[i];
                Check(v.Mask>0 && (v.Mask&~allowed)==0,"unrequested feature");
                Check(!v.Has(Far) || v.Has(Mesh),"far without mesh");
                Check(!v.Has(Shader) || v.Has(Far),"shader without far");
                Check(!v.Late || v.Has(Layout) && v.Has(Walls),"illegal wall order");
                Check(v.Has(Layout)?v.Rank>=0 && v.Rank<ranks:v.Rank==0,"invalid rank");
                Check(seen.Add((v.Mask,v.Rank,v.Late)),"duplicate candidate");
                Check(v.Mask==b[i].Mask && v.Rank==b[i].Rank && v.Late==b[i].Late,"unstable schedule");
                Check(!string.IsNullOrWhiteSpace(v.ToString()),"empty label");
            }
        }
        var order=Schedule(Walls|Layout,8,3);
        Check(order.Any(v=>v.Late) && order.Any(v=>!v.Late && v.Has(Walls) && v.Has(Layout)),"both interaction orders");
        Check(order.Any(v=>v.Mask==Walls) && order.Any(v=>v.Mask==Layout),"each in isolation");
        Check(Schedule(Layout,8,int.MaxValue).Select(v=>v.Rank).SequenceEqual(Enumerable.Range(0,8)),"top eight distinct layouts");
        Check(Schedule(127,8,3).Any(v=>v.Rank==1),"runner-up priority");
        Reject(-1,1,1);Reject(128,8,1);Reject(1,0,1);Reject(1,9,0);Reject(1,1,-1);
        Console.WriteLine("PASS "+attempts+" schedules, "+variants+" variants, mask dependencies, order, count and rank bounds");
    }
    static double[] Constant(double x)=>new[]{x,x,x};
    static Score Pair(double a,double b)=>Compare(Constant(a),Constant(a),Constant(b),Constant(b));
    static void Timings()
    {
        var same=Pair(100,100);var fast=Pair(100,80);var noisy=Pair(100,98);var slow=Pair(100,110);
        Near(same.Noise,.03,"noise floor");
        Check(same.Valid && !same.Improved && !same.Worse,"identity");
        Check(fast.Valid && fast.Improved && !fast.Worse && fast.Beats(same),"clear win");
        Check(!noisy.Beats(same) && !noisy.Improved && !noisy.Worse,"relative near-tie");
        Check(!Pair(100,97).Improved && !Pair(100,103).Worse,"relative threshold equality");
        Check(!slow.Improved && slow.Worse && same.Beats(slow),"clear regression");
        Check(!Pair(1,.95).Improved && Pair(1,.91).Improved,"absolute change floor");
        Near(Pair(1,.98).Noise,.08,"fixed millisecond floor");
        var a=Compare(Constant(105),Constant(95),Constant(83),Constant(83));
        var b=Compare(Constant(100),Constant(100),Constant(87),Constant(101));
        Near(a.Ratio,.83,"reference mean");Near(a.Noise,.20,"reference repeat jitter");
        Near(b.Ratio,.94,"candidate mean");Near(b.Noise,.28,"candidate repeat jitter");
        Check(!a.Improved && !b.Improved && !a.Beats(same) && !fast.Beats(b),"larger uncertainty suppresses wins");
        var original=new[]{1.0,2,100};var candidate=new[]{50.0,1,2};
        var paired=Compare(original,original,candidate,candidate);
        Near(paired.Ratio,.5,"median paired by view, not quotient of separate medians");
        Near(paired.Noise,.72,"odd median absolute deviation");
        Check(original.SequenceEqual(new[]{1.0,2,100}) && candidate.SequenceEqual(new[]{50.0,1,2}),"no input mutation");
        var flat=new[]{10.0,10,10,10};var varied=new[]{5.0,8,9,120};
        var even=Compare(flat,flat,varied,varied);
        Near(even.Ratio,.85,"even median");Near(even.Noise,.3,"even median absolute deviation");
        Check(!even.Improved && even.Worse && even.HardRegression,"dispersed views");
        var bad=Compare(Constant(1),Constant(1),Constant(1),Constant(5));
        Check(bad.HardRegression && bad.Worse && !bad.Improved,"noisy threefold regression");
        Check(same.Beats(bad) && !bad.Beats(same),"unstable comparison cannot lock out a clean alternative");
        Check(paired.Uncertain && !paired.Improved && fast.Beats(paired),"high uncertainty is not evidence");
        var control=Enumerable.Repeat(10d,12).ToArray();
        var tail=Enumerable.Range(0,12).Select(i=>i<2?40d:8d).ToArray();
        var trap=Compare(control,control,tail,tail);
        Check(!trap.Improved && trap.Worse && trap.HardRegression && trap.WorstRatio==4 && trap.WorstView==0,"repeatable local regression");
        var oneSpike=new[]{8.0,8,8,1120,8};
        var stable=new[]{10.0,10,10,10,10};
        var robust=Compare(stable,stable,oneSpike,stable.Select(x=>.8*x).ToArray());
        Check(robust.Improved && robust.Beats(same),"one outlier");
        Check(fast.Beats(default) && !default(Score).Beats(fast) && !fast.Beats(fast),"comparison against invalid, self");
        Check(Pair(60000,60000).Valid,"upper inclusive boundary");
        Console.WriteLine("PASS paired medians, odd/even deviation, 3% and 0.08 ms floors, repeated-view jitter, outlier and winner selection");
    }
    static double Middle(IEnumerable<double> values)
    {
        var sorted=values.OrderBy(x=>x).ToArray();
        return sorted.Skip((sorted.Length-1)/2).Take(sorted.Length%2==0?2:1).Average();
    }
    static void Oracle()
    {
        var rng=new Random(82023);
        for(int j=0;j<500;j++)
        {
            int n=rng.Next(2,34);
            double[] a=new double[n],c=new double[n],b=new double[n],d=new double[n];
            double gain=.1+1.35*rng.NextDouble();
            for(int i=0;i<n;i++)
            {
                a[i]=.1+100*rng.NextDouble();
                c[i]=a[i]*(.93+.14*rng.NextDouble());
                b[i]=a[i]*gain*(.85+.3*rng.NextDouble());
                d[i]=b[i]*(.93+.14*rng.NextDouble());
            }
            var ids=Enumerable.Range(0,n);
            var ratios=ids.Select(i=>(b[i]+d[i])/(a[i]+c[i])).ToArray();
            double center=Middle(ratios);
            double refMedian=Middle(ids.Select(i=>.5*(a[i]+c[i])));
            double repeat=Middle(ids.Select(i=>Math.Max(Math.Abs(a[i]-c[i]),Math.Abs(b[i]-d[i]))*2/(a[i]+c[i])));
            double noise=new[]{.03,.08/refMedian,2*repeat,1.5*Middle(ratios.Select(r=>Math.Abs(r-center)))}.Max();
            var score=Compare(a,c,b,d);
            Check(score.Valid,"random score validity");
            Near(score.Ratio,center,"random median");Near(score.Noise,noise,"random uncertainty");
            bool veto=ids.Any(i=>Math.Min(b[i],d[i])-Math.Max(a[i],c[i])>Math.Max(.25,.2*Math.Max(a[i],c[i])));
            Check(score.Improved==(!veto && noise<=.35 && center+noise<1) &&
                score.Worse==(veto || center-noise>1 || (center>1.2 && (center-1)*refMedian>.25)),"random decisions");
            var swapped=Compare(c,a,d,b);
            Check(!swapped.Beats(score) && !score.Beats(swapped),"symmetry");
        }
        Console.WriteLine("PASS 500 paired timing arrays against independent oracle");
    }
    static void Invalid()
    {
        int start=checks;
        void Bad(Score s)=>Check(!s.Valid && !s.Improved && s.Worse && !s.Beats(default),"invalid data");
        Bad(Compare(Array.Empty<double>(),Array.Empty<double>(),Array.Empty<double>(),Array.Empty<double>()));
        Bad(Compare(new[]{1.0},new[]{1.0},new[]{1.0},new[]{1.0}));
        var malformed=new[]{null,new[]{1.0,2},new[]{1.0,2,3,4}}.Concat(
            new[]{double.NaN,double.NegativeInfinity,double.PositiveInfinity,0,-1,60000.01}.Select(x=>new[]{1.0,x,1}));
        for(int slot=0;slot<4;slot++)
        {
            var times=new[]{Constant(5),Constant(5),Constant(5),Constant(5)};
            foreach(var values in malformed)
            {
                times[slot]=values;Bad(Compare(times[0],times[1],times[2],times[3]));
            }
        }
        Bad(Pair(double.Epsilon,60000));
        Bad(Pair(60000,double.Epsilon));
        Console.WriteLine("PASS "+(checks-start)+" invalid length, timing and overflow cases");
    }
    static void Main()
    {
        Schedules();Timings();Oracle();Invalid();
        Console.WriteLine("PASS "+checks+" assertions on synthetic input, no real frame times");
    }
}
