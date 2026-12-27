#if UNITY_EDITOR && UNITY_6000_0_OR_NEWER
using System;
using System.Collections.Generic;
using Item=Teleology.Spatial.Item;
using Move=Teleology.SDLayoutCosts.Move;

namespace Teleology
{
    internal static class SDLayoutEvolution
    {
        const int Batch=8;
        const ulong Train=0x5555555555555555UL;
        static readonly int[] Caps={2,3,5,6,7,9,10,12,15,18,24,30,48,72,128,256};
        static readonly string[] Fields={"x","y","z","vertices","indices","radius","views","pixels"};
        static readonly string[] Ops={"first","add","sub","absdiff","min","max","mul","mix"};
        readonly struct Program
        {
            public readonly uint Bits;
            public Program(uint bits){Bits=bits;}
            int At(int field)=>(int)(Bits>>(4*field))&15;
            public int Left=>At(0)&7;
            public int Right=>At(1)&7;
            public int Op=>At(2)&7;
            public int Mask=>At(3)&3;
            public int Cap=>Caps[At(4)];
            public bool ReserveSplits=>At(7)>=12;
            public long Quota(long budget)
            {
                int k=At(5);
                return k<2?budget-3*(budget/4):k<4?budget-budget/2:k<6?budget-budget/4:budget;
            }
            public double Eval(double a,double b)
            {
                double key=Op switch
                {
                    0=>a, 1=>a+b, 2=>a-b, 3=>Math.Abs(a-b),
                    4=>Math.Min(a,b), 5=>Math.Max(a,b), 6=>a*b, _=>a+.25*b
                };
                return (At(3)&4)==0?key:-key;
            }
            public double Priority(Move m)
            {
                double merit=(At(6)&3) switch
                {
                    0=>m.Gain,1=>m.Gain/m.Bytes,2=>m.Gain/Math.Sqrt(m.Bytes),_=>m.Gain/m.Ids.Length
                };
                return m.Code==0 ? merit : merit*(.5+.125*At(7));
            }
            public string Describe(int minimum)=>
                $"{Bits:X8} {Ops[Op]}({Fields[Left]},{Fields[Right]}) cap={Math.Max(minimum,Cap)}";
        }

        struct Stream
        {
            uint state;
            internal Stream(int seed,int recipe)
            {
                state=unchecked(((uint)seed*747796405u)^((uint)recipe*2891336453u)^0x91e10da5u);
                if(state==0)state=1;
            }
            internal uint Next()
            {
                state^=state<<13;state^=state>>17;state^=state<<5;return state;
            }
            internal Program Child(Program a,Program b)
            {
                uint mask=0,choice=Next();
                for(int i=0;i<8;i++)if((choice&(1u<<i))!=0)mask|=15u<<(4*i);
                uint genes=(a.Bits&mask)|(b.Bits&~mask);
                int field=(int)(Next()&7);
                uint range=field<4?7u:field==6?3u:15u;
                return new Program(genes^((1+Next()%range)<<(4*field)));
            }
        }
        struct Entry : IComparable<Entry>
        {
            public int Id;
            public ulong Prefix;
            public double Value;
            public int CompareTo(Entry other)
            {
                int c=Prefix.CompareTo(other.Prefix);
                if(c==0)c=Value.CompareTo(other.Value);
                return c==0?Id.CompareTo(other.Id):c;
            }
        }
        struct Ranked : IComparable<Ranked>
        {
            public Move Move;
            public double Merit;
            public int CompareTo(Ranked other)
            {
                int c=other.Merit.CompareTo(Merit);
                if(c==0)c=Move.Ids[0].CompareTo(other.Move.Ids[0]);
                return c==0?Move.Code.CompareTo(other.Move.Code):c;
            }
        }
        sealed class Elite
        {
            public Program Code;
            public Move[] Moves;
            public double Gain;
            public long Bytes;
            public int Round;
        }
        static double[,] Inputs(Item[] items,ulong[] visible,double[][] pixels,int views)
        {
            int n=items.Length;
            var values=new double[Fields.Length,n];
            for(int i=0;i<n;i++)
            {
                var t=items[i];
                values[0,i]=t.X;values[1,i]=t.Y;values[2,i]=t.Z;
                values[3,i]=t.Vertices;values[4,i]=t.Indices;
                values[5,i]=Math.Max(t.Rx,Math.Max(t.Ry,t.Rz));
                for(int v=0;v<views;v+=2)
                {
                    if((visible[i]&(1UL<<v))==0)continue;
                    values[6,i]++;values[7,i]+=pixels[i][v];
                }
            }
            for(int f=0;f<Fields.Length;f++)
            {
                double lo=values[f,0],hi=lo;
                for(int i=1;i<n;i++){lo=Math.Min(lo,values[f,i]);hi=Math.Max(hi,values[f,i]);}
                for(int i=0;i<n;i++)values[f,i]=lo<hi?(values[f,i]-lo)/(hi-lo):0;
            }
            return values;
        }
        struct Bounds
        {
            double x0,x1,y0,y1,z0,z1;
            long verts,indices;
            public bool Fits(Item t,float span)
            {
                double a=(double)t.X-t.Rx,b=(double)t.X+t.Rx,c=(double)t.Y-t.Ry,
                    d=(double)t.Y+t.Ry,e=(double)t.Z-t.Rz,f=(double)t.Z+t.Rz;
                if(verts!=0)
                {
                    a=Math.Min(a,x0);b=Math.Max(b,x1);c=Math.Min(c,y0);
                    d=Math.Max(d,y1);e=Math.Min(e,z0);f=Math.Max(f,z1);
                }
                if(!(b-a<=span && d-c<=span && f-e<=span) ||
                    verts+t.Vertices>60000 || indices+t.Indices>360000)return false;
                verts+=t.Vertices;indices+=t.Indices;
                x0=a;x1=b;y0=c;y1=d;z0=e;z1=f;return true;
            }
        }
        internal static void Search(Item[] items,ulong[] visible,double[][] pixels,int views,
            int minimum,float span,long budget,bool cluster,Move[][] families,SDLayoutCosts.Menu menu,
            int generations,int seed,int recipe,Func<int[],Move> forecast,Action<string,Move[]> publish)
        {
            int n=items.Length;
            int rounds=Math.Min(Math.Min(24,generations),16384/n);
            if(rounds==0)return;
            recipe&=15;
            var rng=new Stream(seed,recipe);
            var fields=Inputs(items,visible,pixels,views);
            var order=new Entry[n];
            var split=new bool[n];
            foreach(var family in families)split[family[0].Ids[0]]=true;
            var archive=new Elite[12]; // renderer coverage quartile × merge/split/mixed
            // Keep a second copy for publication. A training winner vetoed
            // by the odd views must not evict an already verified alternative.
            var qualified=new Elite[archive.Length];
            var pool=new List<Elite>(12);
            var used=new bool[n];
            var ranked=new List<Ranked>(families.Length+n/2);
            var chosen=new List<Move>();
            var passed=new List<Move>();
            var programs=new HashSet<uint>();
            var ids=new List<int>(256);
            ulong train=Train&((1UL<<views)-1);

            void Save(Elite[] cells,Program code,int round,List<Move> moves)
            {
                if(moves.Count==0)return;
                long bytes=0;double gain=0;int affected=0,types=0;
                foreach(var m in moves)
                {
                    bytes+=m.Bytes;gain+=m.Gain;affected+=m.Ids.Length;
                    types|=m.Code==0?1:2;
                }
                if(!double.IsFinite(gain))return;
                int cell=3*((4*affected-1)/n)+types-1;
                var old=cells[cell];
                if(old==null || gain>old.Gain || gain==old.Gain && bytes<old.Bytes)
                    cells[cell]=new Elite{Code=code,Moves=cells==qualified?moves.ToArray():null,Gain=gain,Bytes=bytes,Round=round};
            }

            void Evaluate(Program p,int round)
            {
                ranked.Clear();
                foreach(var family in families)
                {
                    Move winner=family[0];double merit=p.Priority(winner);
                    for(int j=1;j<family.Length;j++)
                    {
                        double value=p.Priority(family[j]);
                        if(value>merit){winner=family[j];merit=value;}
                    }
                    ranked.Add(new Ranked{Move=winner,Merit=merit});
                }
                if(cluster && n>=minimum && minimum<=256)
                {
                    int count=0,cap=Math.Max(minimum,p.Cap);
                    ulong filter=p.Mask switch{0=>0UL,1=>train,2=>train&0xffUL,_=>train&0xff00UL};
                    for(int i=0;i<n;i++)
                    {
                        if(p.ReserveSplits && split[i])continue;
                        order[count++]=new Entry{Id=i,Prefix=visible[i]&filter,Value=p.Eval(fields[p.Left,i],fields[p.Right,i])};
                    }
                    Array.Sort(order,0,count);
                    Bounds bounds=default;
                    ids.Clear();
                    for(int i=0;i<=count;i++)
                    {
                        bool end=i==count;
                        if(!end && ids.Count<cap && (ids.Count==0 || p.Mask!=1 || order[i].Prefix==order[i-1].Prefix)
                            && bounds.Fits(items[order[i].Id],span))
                        {ids.Add(order[i].Id);continue;}
                        if(ids.Count>=minimum)
                        {
                            ids.Sort();
                            var m=forecast(ids.ToArray());
                            if(m!=null)ranked.Add(new Ranked{Move=m,Merit=p.Priority(m)});
                        }
                        ids.Clear();bounds=default;
                        if(!end && bounds.Fits(items[order[i].Id],span))ids.Add(order[i].Id);
                    }
                }
                ranked.Sort();
                chosen.Clear();passed.Clear();
                Array.Clear(used,0,n);
                long bytes=0,quota=p.Quota(budget);
                foreach(var entry in ranked)
                {
                    var m=entry.Move;
                    if(m.Bytes>quota-bytes)continue;
                    bool conflict=false;
                    foreach(int id in m.Ids)if(used[id]){conflict=true;break;}
                    if(conflict)continue;
                    foreach(int id in m.Ids)used[id]=true;
                    bytes+=m.Bytes;chosen.Add(m);
                    if(m.Check>0)passed.Add(m);else menu.Rejected++;
                }
                Save(archive,p,round,chosen);
                Save(qualified,p,round,passed);
            }
            for(int round=1;round<=rounds;round++)
            {
                pool.Clear();
                foreach(var elite in archive)if(elite!=null)pool.Add(elite);
                for(int index=0;index<Batch;index++)
                {
                    Program p;
                    if(round==1 && index<4)
                    {
                        uint baseCode=index switch{0=>0x10860010u,1=>0x21841021u,2=>0x45850043u,_=>0x31891076u};
                        p=new Program(baseCode^((uint)recipe<<16)^((uint)(recipe&7)<<4));
                    }
                    else if(pool.Count==0 || index==Batch-1)p=new Program(rng.Next());
                    else
                    {
                        int u=(int)(rng.Next()%(uint)pool.Count);
                        int v=pool.Count==1?u:(u+1+(int)(rng.Next()%(uint)(pool.Count-1)))%pool.Count;
                        p=rng.Child(pool[u].Code,pool[v].Code);
                    }
                    if(!programs.Add(p.Bits))continue;
                    menu.Evaluated++;Evaluate(p,round);
                }
                menu.Rounds++;
            }

            foreach(var e in qualified)
            {
                if(e==null)continue;
                menu.Tried++;
                publish($"進化 G{e.Round} {e.Code.Describe(minimum)}",e.Moves);
            }
        }
    }
}
#endif
