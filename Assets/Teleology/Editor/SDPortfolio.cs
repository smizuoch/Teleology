#if UNITY_EDITOR && UNITY_6000_0_OR_NEWER
using System;
using System.Collections.Generic;

namespace Teleology
{
    internal static class SDPortfolio
    {
        internal sealed class Option
        {
            public long Bytes;
            public double Gain,ValidationGain;
            public string Key;
        }
        internal sealed class Pick
        {
            public int[] Indices;
            public long Bytes;
            public double Gain,ValidationGain;
            public bool Exact;
        }
        sealed class Step
        {
            internal Step Prev;
            internal int Bucket,Index;
        }
        struct State:IComparable<State>
        {
            internal Step Path;
            internal long Bytes;
            internal double Gain,ValidationGain;
            internal int Parent,Choice;
            public int CompareTo(State other)
            {
                int c=Bytes.CompareTo(other.Bytes);
                if(c==0)c=other.Gain.CompareTo(Gain);
                return c!=0?c:PathOrder(this,other);
            }
        }
        const int Chunk=65536;
        static int PathOrder(State a,State b)
        {
            int c=a.Parent.CompareTo(b.Parent);
            return c!=0 ? c : a.Choice.CompareTo(b.Choice);
        }
        static int ScoreOrder(State a,State b)
        {
            int c=b.Gain.CompareTo(a.Gain);
            if(c==0)c=a.Bytes.CompareTo(b.Bytes);
            return c!=0 ? c : PathOrder(a,b);
        }
        static int[] Choices(Option[] bucket,long budget)
        {
            if(bucket==null)throw new ArgumentException("Missing layout bucket.");
            var byKey=new Dictionary<string,int>(bucket.Length,StringComparer.Ordinal);
            var indices=new List<int>(bucket.Length);
            for(int i=0;i<bucket.Length;i++)
            {
                var o=bucket[i];
                if(o==null || string.IsNullOrWhiteSpace(o.Key) || o.Bytes<0 ||
                   !double.IsFinite(o.Gain) || !double.IsFinite(o.ValidationGain) ||
                   o.Gain<=0 || o.ValidationGain<=0)
                    throw new ArgumentException("Expected a named layout with finite positive gains and non-negative bytes.");
                if(byKey.TryGetValue(o.Key,out var k))
                {
                    var first=bucket[k];
                    if(o.Bytes!=first.Bytes || o.Gain!=first.Gain || o.ValidationGain!=first.ValidationGain)
                        throw new ArgumentException("Conflicting costs for one layout key.");
                    continue;
                }
                byKey.Add(o.Key,i);
                if(o.Bytes<=budget)indices.Add(i);
            }
            indices.Sort((a,b)=>string.CompareOrdinal(bucket[a].Key,bucket[b].Key));
            return indices.ToArray();
        }

        // Any suffix that fits a state also fits each earlier state in cost
        // order. Drop a prefix only if K distinct prefixes already dominate it.
        // A usual one-best Pareto frontier would lose valid fallback choices.
        static void Reduce(List<State> a,State[] top,int width,bool unrestricted,ref bool exact)
        {
            int k=top.Length;
            if(unrestricted)
            {
                if(k>32 || a.Count<=k)a.Sort(ScoreOrder);
                else for(int j=0;j<a.Count;j++)
                {
                    var s=a[j];
                    if(j>=k && ScoreOrder(s,a[k-1])>=0)continue;
                    int at=Math.Min(k-1,j);
                    while(at>0 && ScoreOrder(s,a[at-1])<0){a[at]=a[at-1];at--;}
                    a[at]=s;
                }
                if(a.Count>k)a.RemoveRange(k,a.Count-k);
                return;
            }
            if(a.Count<=k)return;
            a.Sort();
            int n=0,keep=0;
            for(int j=0;j<a.Count;j++)
            {
                var s=a[j];
                if(n==k && top[k-1].Gain>=s.Gain)continue;
                int pos=Math.Min(k-1,n);
                while(pos>0 && top[pos-1].Gain<s.Gain){top[pos]=top[pos-1];pos--;}
                top[pos]=s;
                if(n<k)n++;
                a[keep++]=s;
            }
            if(keep<a.Count)a.RemoveRange(keep,a.Count-keep);
            if(keep<=width)return;

            exact=false;
            // Equal gains already arrive in cost and path order. Extract the K
            // best without re-sorting the remaining cost-ordered sample.
            int end=keep;
            for(int j=keep-1;j>=0;j--)
                if(ScoreOrder(a[j],top[k-1])>0)a[--end]=a[j];
            for(int i=0;i<k;i++)a[i]=top[i];
            int first=2*k,slots=width-first;
            for(int i=0;i<slots;i++)
                a[first+i]=a[first+(int)((long)i*(keep-first-1)/(slots-1))];
            a.RemoveRange(width,keep-width);
        }

        internal static List<Pick> Solve(List<Option[]> buckets,long budget,int limit)
        {
            if(buckets==null)throw new ArgumentNullException(nameof(buckets));
            if(budget<0)throw new ArgumentOutOfRangeException(nameof(budget));
            if(limit<1 || limit>1024)throw new ArgumentOutOfRangeException(nameof(limit));
            var ids=new int[buckets.Count][];
            bool free=true,exact=true;
            long left=budget;
            int layouts=1,active=0;
            for(int i=0;i<buckets.Count;i++)
            {
                var bucket=buckets[i];
                ids[i]=Choices(bucket,budget);
                if(ids[i].Length==0)continue;
                active++;
                layouts=(int)Math.Min(Chunk+1L,layouts*(1L+ids[i].Length));
                long max=0;
                foreach(int j in ids[i])max=Math.Max(max,bucket[j].Bytes);
                if(max>left)free=false;else left-=max;
            }
            int width=layouts<=Chunk ? Chunk : Math.Max(4*limit,Math.Max(64,Math.Min(2048,262144/active)));
            var frontier=new List<State>{new State()};
            var scratch=new List<State>();
            var top=new State[limit];
            for(int i=0;i<buckets.Count;i++)
            {
                if(ids[i].Length==0)continue;
                active--;
                scratch.Clear();
                for(int p=0;p<frontier.Count;p++)
                {
                    var prev=frontier[p];
                    for(int c=-1;c<ids[i].Length;c++)
                    {
                        var next=prev;
                        next.Parent=p;next.Choice=c;
                        if(c>=0)
                        {
                            var o=buckets[i][ids[i][c]];
                            if(o.Bytes>budget-prev.Bytes)continue;
                            next.Bytes+=o.Bytes;
                            next.Gain+=o.Gain;
                            next.ValidationGain+=o.ValidationGain;
                            if(!double.IsFinite(next.Gain) || !double.IsFinite(next.ValidationGain))
                                throw new OverflowException("Layout cost overflow.");
                        }
                        if(scratch.Count==Chunk)Reduce(scratch,top,width,free || active==0,ref exact);
                        scratch.Add(next);
                    }
                }
                Reduce(scratch,top,width,free || active==0,ref exact);
                if(active>0)scratch.Sort(PathOrder);
                for(int j=0;j<scratch.Count;j++)
                {
                    var s=scratch[j];
                    if(s.Choice<0)continue;
                    s.Path=new Step{Bucket=i,Index=ids[i][s.Choice],Prev=s.Path};
                    scratch[j]=s;
                }
                var swap=frontier;frontier=scratch;scratch=swap;
            }
            var picks=new List<Pick>(frontier.Count);
            foreach(var s in frontier)
            {
                var indices=new int[buckets.Count];
                Array.Fill(indices,-1);
                for(var step=s.Path;step!=null;step=step.Prev)indices[step.Bucket]=step.Index;
                picks.Add(new Pick{Indices=indices,Bytes=s.Bytes,Gain=s.Gain,ValidationGain=s.ValidationGain,Exact=exact});
            }
            return picks;
        }
    }
}
#endif
