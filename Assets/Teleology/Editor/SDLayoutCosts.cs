#if UNITY_EDITOR && UNITY_6000_0_OR_NEWER
using System;
using System.Collections.Generic;
using System.Linq;
using Item=Teleology.Spatial.Item;

namespace Teleology
{
    internal static class SDLayoutCosts
    {
        internal readonly struct Rates
        {
            public readonly double Submit,Vertex,Pixel;
            public Rates(double submit,double vertex,double pixel)
            {
                if(!(submit>0 && vertex>0 && pixel>0) || !double.IsFinite(submit+vertex+pixel))
                    throw new ArgumentException("Invalid cost multipliers.");
                Submit=384*submit; Vertex=vertex; Pixel=pixel/128;
                if(!double.IsFinite(Submit+Vertex+Pixel) || Pixel<=0)throw new ArgumentException("Unsupported rates.");
            }
        }
        internal sealed class Move
        {
            internal int[] Ids;
            internal int Code;
            internal long Bytes;
            internal double Gain,Check;
            internal string Key => Code>0 ? "S"+Ids[0]+"-"+Code : "M"+string.Join(",",Ids);
        }
        sealed class IdComparer:IEqualityComparer<int[]>
        {
            internal static readonly IdComparer Instance=new IdComparer();
            public bool Equals(int[] a,int[] b)=>a.AsSpan().SequenceEqual(b);
            public int GetHashCode(int[] ids)
            {
                int hash=ids.Length;
                foreach(int i in ids)hash=unchecked(hash*31+i);
                return hash;
            }
        }
        internal sealed class Layout
        {
            internal string Method;
            internal Move[] Moves;
            internal SDPortfolio.Option Price;
        }
        internal sealed class Menu
        {
            internal int Tried,Rejected;
            internal int Evolved,Evaluated,Rounds;
            internal double Train,Test,Pixels;
            internal readonly List<Layout> Layouts=new List<Layout>();
        }
        static (double train,double check) Cost(int[] ids,Item[] items,ulong[] visible,double[][] pixels,
            ulong union,Rates rates,int count)
        {
            double vertices=0,train=0,check=0;
            foreach(int i in ids){vertices+=items[i].Vertices;union|=visible[i];}
            int trainViews=0,checkViews=0;
            for(int j=0;j<count;j++)
            {
                ulong bit=1UL<<j;
                if((bit&union)==0)continue;
                bool validation=(j&1)!=0;
                if(validation)checkViews++;else trainViews++;
                ref double shade=ref (validation?ref check:ref train);
                foreach(int i in ids)
                    shade+=pixels[i][j]*((visible[i]&bit)==0?.04:1.005);
            }
            double draw=rates.Submit+vertices*rates.Vertex;
            return (trainViews*draw+train*rates.Pixel,checkViews*draw+check*rates.Pixel);
        }
        static Move ForecastSorted(int[] ids,Item[] items,ulong[] visible,double[][] pixels,int views,
            Func<int[],ulong> envelope,Rates rates,double[] individual,double[] validation)
        {
            var combined=envelope(ids);
            double a=0,b=0;long bytes=0;
            foreach(int i in ids)
            {
                a+=individual[i];b+=validation[i];
                bytes=checked(bytes+items[i].PackedBytes);
            }
            var (x,y)=Cost(ids,items,visible,pixels,combined,rates,views);
            if(x>=.99*a)return null;
            return new Move{Ids=ids,Bytes=bytes,Gain=a-x,Check=y<.99*b?b-y:0};
        }
        internal static SDPortfolio.Option Reprice(IEnumerable<Move> moves,int n,long budget)
            =>Reprice(moves,n,budget,new HashSet<int>(),new List<string>(),null);
        static SDPortfolio.Option Reprice(IEnumerable<Move> moves,int n,long budget,
            HashSet<int> touched,List<string> keys,Dictionary<Move,string> names)
        {
            touched.Clear();keys.Clear();
            var price=new SDPortfolio.Option();
            foreach(var m in moves)
            {
                if(m==null || m.Ids==null || m.Code<0 || (m.Code==0?m.Ids.Length<2:m.Ids.Length!=1) ||
                    m.Bytes<=0 || m.Bytes>budget-price.Bytes || !(m.Gain>0 && m.Check>0) ||
                    !double.IsFinite(m.Gain+m.Check))throw new InvalidOperationException("不正な費用または予算超過");
                foreach(int i in m.Ids)if(i<0 || i>=n || !touched.Add(i))
                    throw new InvalidOperationException("同じ Renderer が複数の操作に含まれています。");
                price.Bytes+=m.Bytes;price.Gain+=m.Gain;price.ValidationGain+=m.Check;
                if(names==null)keys.Add(m.Key);
                else
                {
                    if(!names.TryGetValue(m,out string name))names[m]=name=m.Key;
                    keys.Add(name);
                }
            }
            if(!double.IsFinite(price.Gain+price.ValidationGain))throw new ArgumentException("Layout cost overflow.");
            keys.Sort(StringComparer.Ordinal);
            price.Key=string.Join("|",keys);
            return price;
        }
        internal static Menu Build(Item[] items,ulong[] visible,double[][] pixels,int views,
            Func<int[],ulong> envelope,Rates rates,int minimum,float span,long budget,bool cluster,List<Move> splits,
            int generations=0,int seed=1,int recipe=0,ulong[] observed=null)
        {
            var menu=new Menu();
            if(items==null || visible==null || pixels==null || splits==null || envelope==null ||
                views<2 || views>63 || minimum<2 || !float.IsFinite(span) || span<=0 || budget<0 ||
                (observed!=null && items.Length!=observed.Length) || items.Length!=visible.Length || items.Length!=pixels.Length || rates.Submit<=0)
                throw new ArgumentException("Invalid layout input.");
            const ulong train=0x5555555555555555UL;
            int n=items.Length;
            var a=new double[n];var b=new double[n];
            for(int i=0;i<n;i++)
            {
                if(items[i].Id!=i || items[i].PackedStride<=0 || items[i].OriginalVertices<items[i].Vertices || items[i].Vertices<=0 || items[i].Indices<=0 ||
                    pixels[i]==null || pixels[i].Length!=views)
                    throw new ArgumentException("Invalid renderer.");
                double total=0,left=0,right=0;
                int even=0,odd=0;
                for(int j=0;j<views;j++)
                {
                    double x=pixels[i][j];
                    if(!double.IsFinite(x) || x<0)throw new ArgumentException("Invalid renderer.");
                    total+=x;
                    if((visible[i]&(1UL<<j))==0)continue;
                    if((j&1)==0){even++;left+=x;}
                    else {odd++;right+=x;}
                }
                double draw=rates.Submit+items[i].OriginalVertices*rates.Vertex;
                a[i]=even*draw+left*rates.Pixel;b[i]=odd*draw+right*rates.Pixel;
                menu.Train+=a[i];menu.Test+=b[i];menu.Pixels+=total;
            }
            if(!double.IsFinite(menu.Train+menu.Test+menu.Pixels) ||
               splits.Any(m=>m==null || m.Code<=0 || m.Ids==null || m.Ids.Length!=1 || m.Ids[0]<0 || m.Ids[0]>=n ||
                   m.Bytes<=0 || !(m.Gain>0 && m.Check>0) || !double.IsFinite(m.Gain+m.Check)))
                throw new ArgumentException("Invalid layout scores.");
            var seen=new HashSet<string>(StringComparer.Ordinal);
            var touched=new HashSet<int>();
            var keys=new List<string>();
            var names=new Dictionary<Move,string>();
            void Add(string name,Move[] proposed)
            {
                if(proposed.Length==0)return;
                Array.Sort(proposed,(x,y)=>x.Ids[0].CompareTo(y.Ids[0]));
                var price=Reprice(proposed,n,budget,touched,keys,names);
                if(!seen.Add(price.Key))return;
                menu.Layouts.Add(new Layout{Moves=proposed,Price=price,Method=name});
            }
            void Fit(string name,List<Move> candidates)
            {
                if(candidates.Count==0)return;
                menu.Tried++;
                if(candidates.Count<=6)
                {
                    var subset=new List<Move>(candidates.Count);
                    for(int mask=1;mask<(1<<candidates.Count);mask++)
                    {
                        subset.Clear();long available=budget;
                        for(int i=0;i<candidates.Count;i++)
                        {
                            if((mask&(1<<i))==0)continue;
                            var move=candidates[i];
                            if(move.Bytes>available){available=-1;break;}
                            available-=move.Bytes;subset.Add(move);
                        }
                        if(available>=0)Add(name+(subset.Count==candidates.Count?"":" 部分"),subset.ToArray());
                    }
                    return;
                }
                var byRatio=candidates.OrderByDescending(x=>x.Gain/x.Bytes).ThenBy(x=>x.Ids[0]).ToArray();
                long previous=-1;
                var taken=new List<Move>(candidates.Count);
                for(int pass=0;pass<2;pass++)
                {
                    var order=byRatio;
                    if(pass!=0)
                    {
                        order=candidates.ToArray();
                        Array.Sort(order,(x,y)=>{
                            int c=y.Gain.CompareTo(x.Gain);
                            return c!=0?c:x.Ids[0].CompareTo(y.Ids[0]);
                        });
                    }
                    taken.Clear();long bytes=0;
                    foreach(var m in order)
                    {
                        if(m.Bytes>budget-bytes)continue;
                        bytes+=m.Bytes;taken.Add(m);
                    }
                    if(taken.Count==0)continue;
                    Add(name,taken.ToArray());
                    if(taken.Count>1 && taken.Count<=8)
                    {
                        foreach(var m in taken)Add(name+" 部分",new[]{m});
                        if(taken.Count>2)for(int i=0;i<taken.Count;i++)Add(name+" 部分",taken.Where((_,j)=>i!=j).ToArray());
                    }
                    if(bytes==previous)continue;
                    previous=bytes;
                    bool all=taken.Count==candidates.Count;
                    for(long cap=bytes/2;cap>0;cap/=2)
                    {
                        long used=0;taken.Clear();
                        foreach(var m in byRatio)
                        {
                            if(m.Bytes>cap-used)continue;
                            used+=m.Bytes;taken.Add(m);
                        }
                        if(taken.Count==0)break;
                        Add(name+" 予算別",taken.ToArray());
                    }
                    if(all)break;
                }
            }
            var families=splits.Where(m=>m.Bytes<=budget).GroupBy(m=>m.Ids[0]).Select(g=>g.OrderByDescending(m=>m.Gain).ToArray()).ToArray();
            var primary=families.Select(g=>g[0]).ToList();
            Fit("建築分割",primary);
            int levels=families.Select(g=>g.Length).DefaultIfEmpty(0).Max();
            for(int k=1;k<levels;k++)
                Fit("建築分割 "+(k+1),families.Select(g=>g.Length>k?g[k]:g[0]).ToList());
            var cache=new Dictionary<int[],Move>(IdComparer.Instance);
            Move Forecast(int[] ids,bool baseline)
            {
                if(!cache.TryGetValue(ids,out var m))
                {
                    m=ForecastSorted(ids,items,visible,pixels,views,envelope,rates,a,b);
                    if(baseline && (m==null || m.Check<=0))menu.Rejected++;
                    cache.Add(ids,m);
                }
                return m;
            }
            if(cluster && n>=minimum)
            {
                var parts=items.GroupBy(t=>(observed??visible)[t.Id]&train).Select(g=>g.ToArray()).ToArray();
                var divided=primary.Count>0?new bool[n]:null;
                var packed=primary.Count>0?new bool[n]:null;
                foreach(var m in primary)divided[m.Ids[0]]=true;
                foreach(int cap in new[]{4,8,16,32,64,128,256})
                foreach(bool signature in new[]{false,true})
                {
                    if(cap<minimum || (signature && parts.Length==1))continue;
                    var moves=new List<Move>();
                    foreach(var set in signature?parts:new[]{items})
                    foreach(var ids in Spatial.Partition(set,cap,span))
                    {
                        if(ids.Length<minimum)continue;
                        Array.Sort(ids);
                        var move=Forecast(ids,true);
                        if(move!=null && move.Check>0)moves.Add(move);
                    }
                    string name=(signature?"可視性＋空間":"空間")+" / "+cap;
                    Fit(name,moves);
                    if(primary.Count==0 || moves.Count==0)continue;
                    Array.Clear(packed,0,n);
                    var mixed=new List<Move>(moves.Count+primary.Count);
                    mixed.AddRange(moves);
                    foreach(var m in moves)foreach(int id in m.Ids)packed[id]=true;
                    foreach(var m in primary)if(!packed[m.Ids[0]])mixed.Add(m);
                    if(mixed.Count==moves.Count)menu.Tried++;
                    else Fit(name+" → 分割",mixed);
                    mixed.Clear();mixed.AddRange(primary);
                    foreach(var m in moves)
                    {
                        bool overlap=false;
                        foreach(int id in m.Ids)if(divided[id]){overlap=true;break;}
                        if(!overlap)mixed.Add(m);
                    }
                    if(mixed.Count==primary.Count)menu.Tried++;
                    else Fit("分割 → "+name,mixed);
                }
            }
            if(generations>0 && budget>0 && n>0 && (families.Length>1 || cluster && n>=minimum))
            {
                int before=menu.Layouts.Count;
                SDLayoutEvolution.Search(items,visible,pixels,views,minimum,span,budget,cluster,families,
                    menu,generations,seed,recipe,ids=>Forecast(ids,false),Add);
                menu.Evolved=menu.Layouts.Count-before;
            }
            return menu;
        }
    }
}
#endif
