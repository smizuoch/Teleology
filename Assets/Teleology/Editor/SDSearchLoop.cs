#if UNITY_EDITOR && UNITY_6000_0_OR_NEWER
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using P=Teleology.SDTrialPolicy;

namespace Teleology
{
    internal sealed class SDSearchLoop
    {
        const int Allowed=P.Native|P.Custom|P.Walls|P.Layout|P.Mesh;
        const int Arms=6,Features=32;
        static readonly string[] Names={"機能選択","順序","配置","部分集合","交配","再出発"};
        static readonly int[] Flags={P.Native,P.Custom,P.Walls,P.Layout,P.Mesh};
        internal readonly struct Context
        {
            internal readonly int Mask,Ranks,Slices;
            internal readonly double Size,Density,Reuse,Pixel,Submit;
            static double Unit(double x)=>double.IsFinite(x)?Math.Max(0,Math.Min(1,x)):0;
            internal Context(int mask,int ranks,int slices,int renderers,long vertices,double shared,double pixel,double submit)
            {
                Mask=mask&Allowed;
                if(ranks<1)Mask &= ~P.Layout;
                Ranks=Math.Min(8,Math.Max(1,ranks));
                Slices=slices&Mask&(P.Mesh|P.Native|P.Custom);
                Size=Unit(Math.Log(1.0+Math.Max(0,renderers))/11);
                Density=Unit(Math.Log(1.0+Math.Max(0,vertices)/(double)Math.Max(1,renderers))/13);
                Reuse=Unit(shared);Pixel=Unit(pixel/2);Submit=Unit(submit/2);
            }
        }
        internal struct Gene
        {
            public int Mask,Rank,Recipe,Slice,Side;
            public bool Late,Swap;
            public P.Variant Variant=>new P.Variant(Mask,Rank,Late);
            public int First(int flag)=>Slice==flag?Side:0;
            public int Key=>Mask|(Rank<<5)|(Recipe<<8)|(Slice<<12)|(Side<<17)|(Late?1<<19:0)|(Swap?1<<20:0);
            public float SpanFactor=>1f-.2f*(Recipe&3);
            public double BudgetFactor=>1-.15*((Recipe>>2)&3);
            public override string ToString()=>Variant+"   式 "+Recipe+"   部分 "+Slice+"/"+Side+(Swap?"   未知材質を先に":"");
        }
        internal sealed class Proposal
        {
            internal Gene Plan;
            internal int From,Other,Generation,Number,Operator;
            internal double Value;
            internal bool Eligible;
            internal string Label=>Operator<0?"基準":Names[Operator];
            internal string Description=>$"世代 {Generation}   {Label}   親 {From}/{Other}   "+Plan;
        }
        sealed class Elite
        {
            internal Proposal Candidate;
            internal double Reward;
        }
        readonly Context ctx;
        readonly Random rng;
        readonly int limit;
        readonly SDSurrogate model=new SDSurrogate(Features,Arms);
        readonly double[] features=new double[Features];
        readonly HashSet<int> proposed=new HashSet<int>();
        readonly HashSet<int> seen=new HashSet<int>();
        readonly SortedDictionary<int,Elite> archive=new SortedDictionary<int,Elite>();
        readonly List<Proposal> history=new List<Proposal>();
        readonly StringBuilder trace=new StringBuilder("trial\tdepth\tparent1\tparent2\toperator\tmask\trank\trecipe\tlate\tswap\tslice\tside\tacquisition\teligible\tapplied\tbytes\tratio\tnoise\treward\tcell\n");
        Proposal pending;
        internal int Count=>history.Count;
        internal int Cells=>archive.Count;
        internal int Depth{get;private set;}
        internal int Learned=>model.Count;
        internal string Table=>trace.ToString();
        internal string FinalTable(int selected,ISet<int> vetoed)
        {
            if(pending!=null || selected<0 || selected>Count ||
                (selected>0 && (!history[selected-1].Eligible || vetoed.Contains(selected))))
                throw new ArgumentException("Unverified trial");
            var rows=Table.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries);
            var output=new StringBuilder(rows[0]+"\tresult").AppendLine();
            foreach(var p in history)
            {
                string result=p.Number==selected?"selected":vetoed.Contains(p.Number)?"vetoed":
                    p.Eligible?"qualified":"rejected";
                output.Append(rows[p.Number]).Append('\t').AppendLine(result);
            }
            return output.ToString();
        }
        internal string Export()=>model.Export();
        internal bool Load(string data)=>Count==0 && pending==null && model.TryImport(data);
        internal SDSearchLoop(Context context,int seed,int max)
        {
            ctx=context;rng=new Random(seed);
            limit=Math.Max(1,Math.Min(24,max));
        }
        Gene Repair(Gene g)
        {
            g.Mask&=ctx.Mask;
            if((g.Mask&P.Layout)==0)g.Recipe=g.Rank=0;
            g.Rank=Math.Max(0,Math.Min(g.Rank,ctx.Ranks-1));
            g.Recipe&=15;
            g.Late&=(g.Mask&(P.Layout|P.Walls))==(P.Layout|P.Walls);
            g.Swap&=(g.Mask&(P.Custom|P.Native))==(P.Custom|P.Native);
            if((g.Slice&g.Mask&ctx.Slices)==0 || (g.Side!=1 && g.Side!=2))g.Slice=g.Side=0;
            return g;
        }
        double[] Vector(Gene g)
        {
            double N(int flag)=>(g.Mask&flag)!=0?1:0;
            double n=N(P.Native),c=N(P.Custom),w=N(P.Walls),l=N(P.Layout),m=N(P.Mesh);
            var f=features;
            f[0]=1;f[1]=n;f[2]=c;f[3]=w;f[4]=l;f[5]=m;
            f[6]=g.Late?1:0;f[7]=g.Swap?1:0;f[8]=g.Rank/7.0;f[9]=l*g.SpanFactor;f[10]=l*g.BudgetFactor;
            f[11]=g.First(P.Native)/2.0;f[12]=g.First(P.Custom)/2.0;f[13]=g.First(P.Mesh)/2.0;
            f[14]=n*c;f[15]=w*l;f[16]=m*l;f[17]=m*c;f[18]=m*n;
            f[19]=ctx.Size;f[20]=ctx.Density;f[21]=ctx.Reuse;f[22]=ctx.Pixel;f[23]=ctx.Submit;
            f[24]=ctx.Size*l;f[25]=ctx.Reuse*n;f[26]=ctx.Reuse*c;f[27]=ctx.Density*m;
            f[28]=ctx.Pixel*w;f[29]=ctx.Submit*l;f[30]=l*(g.Recipe%4)/3.0;f[31]=l*(g.Recipe/4)/3.0;
            return f;
        }
        static int Distance(Gene a,Gene b)
        {
            int bits=a.Mask^b.Mask,d=0;
            for(;bits!=0;bits&=bits-1)d++;
            if(a.Recipe!=b.Recipe)d++;
            if(a.Rank!=b.Rank)d++;
            if(a.Late!=b.Late)d++;
            if(a.Swap!=b.Swap)d++;
            if(a.Slice!=b.Slice || a.Side!=b.Side)d++;
            return d;
        }
        Proposal Parent(Elite[] pool)
        {
            if(pool.Length==0)return null;
            var a=pool[rng.Next(pool.Length)];
            if(rng.Next(2)==0)return a.Candidate;
            var b=pool[rng.Next(pool.Length)];
            return (a.Reward>b.Reward?a:b).Candidate;
        }
        Gene Vary(Gene a,Gene b,int op)
        {
            switch(op)
            {
                case 0:a.Mask^=Flags[rng.Next(Flags.Length)];break;
                case 1:if(rng.Next(2)==0)a.Late=!a.Late;else a.Swap=!a.Swap;break;
                case 2:
                    if(ctx.Ranks>1 && rng.Next(3)==0)a.Rank=rng.Next(ctx.Ranks);
                    else a.Recipe^=1<<rng.Next(4);
                    break;
                case 3:
                    a.Slice=Flags[rng.Next(Flags.Length)];a.Side=rng.Next(3);break;
                case 4:
                    int bits=rng.Next(32);
                    a.Mask=(a.Mask&bits)|(b.Mask&~bits);
                    if(rng.Next(2)==0)a.Rank=b.Rank;
                    a.Recipe=(a.Recipe&3)|(b.Recipe&12);
                    if(rng.Next(2)==0){a.Slice=b.Slice;a.Side=b.Side;}
                    if(rng.Next(2)==0)a.Swap=b.Swap;
                    if(rng.Next(2)==0)a.Late=b.Late;
                    break;
                case 5:
                    a=new Gene{Mask=rng.Next(1,32),Rank=rng.Next(ctx.Ranks),Recipe=rng.Next(16),
                        Late=rng.Next(2)==0,Swap=rng.Next(2)==0,Slice=Flags[rng.Next(Flags.Length)],Side=rng.Next(3)};
                    break;
            }
            return Repair(a);
        }
        internal Proposal Next()
        {
            if(pending!=null)throw new InvalidOperationException("Missing evaluation");
            if(ctx.Mask==0 || Count>=limit)return null;
            var baseline=new Gene{Mask=ctx.Mask};
            var pool=archive.Values.ToArray();
            proposed.Clear();
            double exploration=.32/Math.Sqrt(1+Count*.08);
            double best=double.NegativeInfinity;
            void Offer(Gene g,int op,Proposal a=null,Proposal b=null)
            {
                if(g.Mask==0 || seen.Contains(g.Key) || !proposed.Add(g.Key))return;
                double predicted=model.Acquisition(Vector(g),exploration);
                int nearest=Count==0?0:int.MaxValue;
                foreach(var past in history)nearest=Math.Min(nearest,Distance(g,past.Plan));
                double utility=predicted+nearest*.018;
                if(utility<=best)return;
                best=utility;
                pending??=new Proposal{Number=Count+1};
                pending.Plan=g;pending.Operator=op;pending.Value=predicted;
                pending.From=a?.Number??0;pending.Other=b?.Number??0;
                pending.Generation=1+Math.Max(a?.Generation??0,b?.Generation??0);
            }
            if(Count==0)Offer(baseline,-1);
            else
            {
                for(int i=0;i<96 && proposed.Count<32;i++)
                {
                    int op=model.SelectOperator(rng);
                    var a=op==5?null:Parent(pool);
                    var b=op==4?Parent(pool):null;
                    if(op==4 && (a==null || b==null || a==b))continue;
                    var g=Vary(a?.Plan??baseline,b?.Plan??baseline,op);
                    Offer(g,op,a,b);
                }
                if(pending==null)
                {
                    for(int mask=1;mask<=Allowed && proposed.Count<32;mask++)
                    {
                        if((mask&ctx.Mask)!=mask)continue;
                        bool layout=(mask&P.Layout)!=0;
                        for(int rank=0;rank<(layout?ctx.Ranks:1) && proposed.Count<32;rank++)
                        for(int recipe=0;recipe<(layout?16:1) && proposed.Count<32;recipe++)
                        for(int order=0;order<4;order++)
                        {
                            var g=Repair(new Gene{Mask=mask,Rank=rank,Recipe=recipe,
                                Late=(order&1)!=0,Swap=(order&2)!=0});
                            Offer(g,5);
                            foreach(int bit in Flags)
                            {
                                if((bit&mask&ctx.Slices)==0)continue;
                                g.Slice=bit;
                                for(int i=1;i<=2;i++){g.Side=i;Offer(g,5);}
                            }
                        }
                    }
                }
            }
            if(pending!=null)seen.Add(pending.Plan.Key);
            return pending;
        }
        static string Num(double d)=>double.IsFinite(d)?d.ToString("G7",CultureInfo.InvariantCulture):"-";
        internal void Feedback(Proposal p,bool eligible,P.Score score,int applied,long bytes,long cap)
        {
            if(p==null || pending!=p)throw new InvalidOperationException("Unexpected evaluation");
            var g=p.Plan;
            if(bytes<0 || cap<=0 || bytes>cap || (applied&~g.Mask)!=0)
                throw new ArgumentException("Invalid edit attribution");
            bool valid=score.Valid && double.IsFinite(score.Ratio) && score.Ratio>0 &&
                double.IsFinite(score.Noise) && score.Noise>=0;
            bool pass=eligible && valid && !score.Worse && applied!=0;
            double weight=1,reward;
            int cell=-1;
            if(!valid) {reward=applied==0?-.18:-.42;weight=.45;}
            else
            {
                double margin=Math.Max(0,Math.Abs(1-score.Ratio)-score.Noise);
                reward=score.Uncertain?0:Math.Sign(1-score.Ratio)*Math.Min(1,margin*3);
                weight=score.Uncertain?.06:1/(1+4*score.Noise);
                if(!pass)reward=Math.Min(reward,-.10);
            }
            if(pass)
            {
                int memory=bytes==0?0:Math.Min(4,1+(int)(4.0*bytes/cap));
                cell=applied+32*memory;
                if(!archive.TryGetValue(cell,out var old) || reward>old.Reward)
                    archive[cell]=new Elite{Reward=reward,Candidate=p};
            }
            model.Observe(Vector(g),reward,weight);
            if(p.Operator>=0)model.RewardOperator(p.Operator,reward);
            Depth=Math.Max(Depth,p.Generation);
            trace.AppendLine(string.Join("\t",p.Number,p.Generation,p.From,p.Other,p.Label,g.Mask,g.Rank,g.Recipe,
                g.Late,g.Swap,g.Slice,g.Side,Num(p.Value),pass,applied,bytes,valid?Num(score.Ratio):"-",
                valid?Num(score.Noise):"-",Num(reward),cell));
            p.Eligible=pass;history.Add(p);pending=null;
        }
    }
}
#endif
