#if UNITY_EDITOR && UNITY_6000_0_OR_NEWER
using System;
using System.Collections.Generic;
using System.Linq;

namespace Teleology
{
    internal static class SDMeshCore
    {
        internal sealed class Input
        {
            public byte[][] Streams;
            public int[] Strides;
            public int[][] Indices;
            public bool Wide;
            public int Count => Streams[0].Length/Strides[0];
            public int IndexCount => Indices.Sum(x=>x.Length);
            public long Bytes => (long)Count*Strides.Sum()+(long)IndexCount*(Wide?4:2);
            public void Check()
            {
                if(Streams==null || Streams.Length==0 || Strides==null || Strides.Length!=Streams.Length ||
                    Strides.Any(x=>x<=0) || Count<3 || Indices==null || Indices.Length==0)
                    throw new ArgumentException("Invalid vertex layout");
                for(int k=0;k<Streams.Length;k++) if(Streams[k].Length!=(long)Strides[k]*Count)
                    throw new ArgumentException("Vertex stream length mismatch");
                int n=Count;
                foreach(var index in Indices)
                {
                    if(index.Length==0 || index.Length%3!=0) throw new ArgumentException("Not triangles");
                    foreach(int i in index) if((uint)i>=(uint)n) throw new ArgumentException("Index out of range");
                }
            }
        }
        internal sealed class Output
        {
            public int[] Source;
            public int[][] Indices;
            public bool Wide;
            public int IndexCount => Indices.Sum(x=>x.Length);
            public long Bytes(Input src) => (long)Source.Length*src.Strides.Sum()+(long)IndexCount*(Wide?4:2);
            public long FetchBefore,FetchAfter;
            public int WinningRound;
            public double MaxMove,NormalWeight;
        }

        sealed class BytesComparer:IEqualityComparer<int>
        {
            readonly Input src;
            public BytesComparer(Input input) {src=input;}
            public bool Equals(int a,int b)
            {
                if(a==b) return true;
                for(int s=0;s<src.Streams.Length;s++)
                {
                    int stride=src.Strides[s];
                    byte[] data=src.Streams[s];
                    if(!data.AsSpan(a*stride,stride).SequenceEqual(data.AsSpan(b*stride,stride)))return false;
                }
                return true;
            }
            public int GetHashCode(int i)
            {
                unchecked
                {
                    uint h=2166136261u;
                    for(int s=0;s<src.Streams.Length;s++)
                    {
                        int stride=src.Strides[s];
                        byte[] data=src.Streams[s];
                        int k=i*stride,end=k+stride;
                        for(;k<=end-4;k+=4) h=(h^BitConverter.ToUInt32(data,k))*16777619u;
                        for(;k<end;k++) h=(h^data[k])*16777619u;
                    }
                    return (int)h;
                }
            }
        }

        static long TransformMisses(int[][] parts,int vertices,int capacity)
        {
            var seen=new int[vertices]; int count=0; long misses=0;
            foreach(var index in parts)
            {
                count+=capacity+1;
                foreach(int v in index)
                {
                    if(count-seen[v]<capacity) continue;
                    seen[v]=++count; misses++;
                }
            }
            return misses;
        }
        static long FetchLines(int[][] parts,int[] strides,int shift,long cap=long.MaxValue)
        {
            long n=0; var tags=new int[128];
            foreach(int stride in strides)
            foreach(var index in parts)
            {
                Array.Clear(tags,0,tags.Length);
                if(((1<<shift)%stride)==0)
                {
                    foreach(int v in index)
                    {
                        int j=((v*stride)>>shift)+1;
                        if(tags[j&127]!=j) {tags[j&127]=j;if(++n>cap)return n;}
                    }
                }
                else foreach(int v in index)
                {
                    int start=v*stride;
                    int lo=(start>>shift)+1,hi=((start+stride-1)>>shift)+1;
                    for(int j=lo;j<=hi;j++) if(tags[j&127]!=j) {tags[j&127]=j;if(++n>cap)return n;}
                }
            }
            return n;
        }
        internal static Output Pack(Input s,int[][] index,int[] canonical,bool firstUse)
        {
            int n=0;
            var old=new int[s.Count];
            var map=new int[s.Count];
            if(!firstUse)
            {
                foreach(var part in index) foreach(int i in part) map[canonical==null?i:canonical[i]]=-1;
                for(int i=0;i<map.Length;i++) if(map[i]<0){old[n]=i;map[i]=++n;}
            }
            var parts=new int[index.Length][];
            for(int j=0;j<index.Length;j++)
            {
                var src=index[j]; var dst=parts[j]=new int[src.Length];
                for(int k=0;k<src.Length;k++)
                {
                    int v=canonical==null?src[k]:canonical[src[k]];
                    int id=map[v];
                    if(id==0) {old[n]=v;map[v]=id=++n;}
                    dst[k]=id-1;
                }
            }
            if(n!=old.Length)Array.Resize(ref old,n);
            return new Output{Source=old,Indices=parts,Wide=n>65535};
        }

        static Output Refine(Input s,Output incumbent,Output first,int rounds,long f64,long f128,
            long best128,BytesComparer cmp)
        {
            int count=first.Source.Length;
            if(count<64 || count>250000 || s.IndexCount>1500000)return incumbent;
            rounds=Math.Min(Math.Min(rounds,12),3000000/Math.Max(1,s.IndexCount));
            long size=first.Bytes(s);
            if(incumbent!=null && size>incumbent.Bytes(s))return incumbent;
            long best64=incumbent?.FetchAfter??f64;
            var frequency=new int[count];
            foreach(var sub in first.Indices)foreach(int v in sub)frequency[v]++;
            int average=Math.Max(1,s.IndexCount/count);
            var limits=new[]{average,1,2*average,3,4,6,7,9,12,16,24,32};
            var order=Enumerable.Range(0,count).ToArray();
            var work=new int[count];
            var remap=new int[count];
            var scratch=first.Indices.Select(x=>new int[x.Length]).ToArray();
            int winner=0;
            for(int r=0;r<rounds;r++)
            {
                int cut=limits[r];
                if(r<3 && Array.IndexOf(limits,cut,0,r)>=0)continue;
                int n=0;
                for(int pass=0;pass<2;pass++)
                {
                    int start=n;
                    foreach(int v in order)if((frequency[v]>cut)==(pass==0))work[n++]=v;
                    int length=n-start,shift=r<3 || length==0?0:((r-2)*3)%length;
                    int slot=start+shift;
                    for(int i=start;i<n;i++)
                    {
                        remap[work[i]]=slot;
                        if(++slot==n)slot=start;
                    }
                }
                for(int sub=0;sub<scratch.Length;sub++)
                {
                    var dest=scratch[sub];var indices=first.Indices[sub];
                    for(int i=0;i<dest.Length;i++)dest[i]=remap[indices[i]];
                }
                long a=FetchLines(scratch,s.Strides,6,best64);
                if(a>best64)continue;
                long b=FetchLines(scratch,s.Strides,7,best128);
                if(b>best128 || (a==best64 && b==best128))continue;
                if(size==s.Bytes && (a*100>f64*97 || b*100>f128*97))continue;
                for(int i=0;i<count;i++)order[remap[i]]=i;
                winner=r+1;best64=a;best128=b;
            }
            if(winner==0)return incumbent;
            for(int i=0;i<count;i++)remap[order[i]]=i;
            var source=new int[count];
            for(int i=0;i<count;i++)source[i]=first.Source[order[i]];
            for(int j=0;j<scratch.Length;j++)
            for(int i=0;i<scratch[j].Length;i++)
            {
                int index=scratch[j][i]=remap[first.Indices[j][i]];
                if(!cmp.Equals(s.Indices[j][i],source[index]))throw new InvalidOperationException("Vertex refinement mismatch");
            }
            return new Output{Source=source,Indices=scratch,Wide=first.Wide,FetchBefore=f64,FetchAfter=best64,WinningRound=winner};
        }
        public static Output Exact(Input s,bool remap,int rounds=0)
        {
            s.Check();
            // Identity is valid for unknown shaders only if baseVertex=0, draw
            // offsets and IDs do not change. Unity wrapper checks those first.
            Output best=null;
            if(s.Wide && s.Count<=65535)
                best=new Output{Source=Enumerable.Range(0,s.Count).ToArray(),Indices=s.Indices,Wide=false};
            if(!remap) return best;
            int count=s.Count;
            int[] map=null;
            var cmp=new BytesComparer(s);
            var identical=new Dictionary<int,int>(count,cmp);
            for(int i=0;i<count;i++)
            {
                if(identical.TryAdd(i,i))
                {
                    if(map!=null) map[i]=i;
                    continue;
                }
                if(map==null)
                {
                    map=new int[count];
                    for(int j=0;j<i;j++)map[j]=j;
                }
                map[i]=identical[i];
            }
            var firstUse=Pack(s,s.Indices,map,true);
            long size=firstUse.Bytes(s);
            bool compacted=firstUse.Source.Length<count;
            bool unchanged=!compacted;
            for(int i=0;unchanged && i<count;i++)unchanged=firstUse.Source[i]==i;
            if(unchanged && rounds<=0 && best==null)return null;
            long f64=FetchLines(s.Indices,s.Strides,6);
            if(best!=null)best.FetchBefore=best.FetchAfter=f64;
            if(size>s.Bytes)return best;
            // A bijective relabeling preserves FIFO misses. Both packing orders
            // induce the same sequence of equalities even when vertices merge.
            if(map!=null && (TransformMisses(firstUse.Indices,firstUse.Source.Length,16)>TransformMisses(s.Indices,count,16) ||
                TransformMisses(firstUse.Indices,firstUse.Source.Length,32)>TransformMisses(s.Indices,count,32)))return best;
            long f128=FetchLines(s.Indices,s.Strides,7),best128=f128;
            for(int pass=compacted?0:1;pass<2 && !unchanged;pass++)
            {
                var o=pass==0?Pack(s,s.Indices,map,false):firstUse;
                long n64=FetchLines(o.Indices,s.Strides,6,f64);
                if(n64>f64)continue;
                long n128=FetchLines(o.Indices,s.Strides,7,f128);
                if(n128>f128)continue;
                bool betterLines=n64*100<=f64*97 && n128*100<=f128*97;
                if(size==s.Bytes && !betterLines) continue;
                if(best!=null)
                {
                    long previous=best.Bytes(s);
                    if(previous<size || previous==size && (n64>=best.FetchAfter || n128>best128)) continue;
                }
                for(int j=0;j<s.Indices.Length;j++)
                for(int k=0;k<s.Indices[j].Length;k++)
                    if(!cmp.Equals(s.Indices[j][k],o.Source[o.Indices[j][k]]))
                        throw new InvalidOperationException("Changed a vertex in the exact pass.");
                o.FetchBefore=f64;o.FetchAfter=n64;best=o;best128=n128;
            }
            return rounds>0?Refine(s,best,firstUse,rounds,f64,f128,best128,cmp):best;
        }

        // Coordinates normalized by the longest local bound. The far mesh
        // contains only unmodified endpoints. A one-ring independent set keeps
        // the displacement bound valid for every original triangle.
        internal readonly struct V
        {
            public readonly double x,y,z;
            public V(double x,double y,double z=0) {this.x=x;this.y=y;this.z=z;}
            public static V operator -(V a,V b) => new V(a.x-b.x,a.y-b.y,a.z-b.z);
            public double Dot(V b) => x*b.x+y*b.y+z*b.z;
            public double Sq => Dot(this);
            public V Cross(V b) => new V(y*b.z-z*b.y,z*b.x-x*b.z,x*b.y-y*b.x);
            public bool Finite => double.IsFinite(Sq);
            public double Cos(V b) => Dot(b)/Math.Sqrt(Math.Max(1e-38,Sq*b.Sq));
        }
        internal sealed class Geometry
        {
            public V[] P,N,UV,T;
            public int[] Hand;
        }
        static (int lo,int hi) Edge(int a,int b) => a<b?(a,b):(b,a);
        internal static Output Simplify(Input src,Geometry g)
        {
            src.Check();
            if(src.Indices.Length!=1 || g==null || g.P==null || g.P.Length!=src.Count || src.IndexCount<3*256) return null;
            int[] ix=src.Indices[0]; int n=src.Count;
            if(g.P.Any(p=>!p.Finite) || (g.N!=null && (g.N.Length!=n || g.N.Any(p=>!p.Finite || p.Sq<1e-10))) ||
                (g.UV!=null && (g.UV.Length!=n || g.UV.Any(p=>!p.Finite))) ||
                (g.T!=null && (g.T.Length!=n || g.Hand==null || g.Hand.Length!=n || g.T.Any(p=>!p.Finite || p.Sq<1e-10)))) return null;
            var protect=new bool[n]; var positions=new Dictionary<(double,double,double),int>(n);
            for(int i=0;i<n;i++)
            {
                var p=g.P[i];
                if(positions.TryGetValue((p.x,p.y,p.z),out int prev)) protect[i]=protect[prev]=true;
                else positions.Add((p.x,p.y,p.z),i);
            }
            var count=new Dictionary<(int lo,int hi),int>(ix.Length/2);
            var offsets=new int[n+1];
            foreach(int i in ix)offsets[i+1]++;
            for(int i=1;i<=n;i++)offsets[i]+=offsets[i-1];
            var cursor=(int[])offsets.Clone();
            var adjacent=new int[ix.Length];
            ReadOnlySpan<int> Faces(int v) => adjacent.AsSpan(offsets[v],offsets[v+1]-offsets[v]);
            var planes=new V[ix.Length/3];
            for(int f=0;f<ix.Length;f+=3)
            {
                V normal=(g.P[ix[f+1]]-g.P[ix[f]]).Cross(g.P[ix[f+2]]-g.P[ix[f]]);
                if(normal.Sq<1e-26 || !normal.Finite) return null;
                planes[f/3]=normal;
                for(int k=0;k<3;k++)
                {
                    int i=ix[f+k],j=ix[f+(k+1)%3];
                    adjacent[cursor[i]++]=f;
                    var e=Edge(i,j);
                    int direction=i<j?1:-1;
                    if(!count.TryGetValue(e,out int old)) count.Add(e,direction);
                    else if(old==-direction) count[e]=2;
                    else return null;
                }
            }
            foreach(var kv in count) if(kv.Value!=2) protect[kv.Key.lo]=protect[kv.Key.hi]=true;
            for(int i=0;i<n;i++) if(Faces(i).Length<4 || Faces(i).Length>16) protect[i]=true;
            var marked=new int[n]; int stamp=1;
            bool Allowed(int a,int b)
            {
                stamp+=2;
                int removed=0; V first=planes[Faces(a)[0]/3];
                foreach(int f in Faces(a))
                {
                    int i=ix[f],j=ix[f+1],k=ix[f+2];
                    if(i!=a) { if(j==a){j=k;k=i;} else {k=j;j=i;} }
                    marked[j]=marked[k]=stamp;
                    if(first.Cos(planes[f/3])<.8) return false;
                    if(j==b || k==b) {removed++;continue;}
                    V after=(g.P[j]-g.P[b]).Cross(g.P[k]-g.P[b]);
                    if(after.Sq<planes[f/3].Sq*.01 || after.Cos(planes[f/3])<.985) return false;
                    if(g.UV!=null)
                    {
                        V u=g.UV[j],v=g.UV[k];
                        double oldUV=(u-g.UV[a]).Cross(v-g.UV[a]).z;
                        double newUV=(u-g.UV[b]).Cross(v-g.UV[b]).z;
                        if(Math.Abs(oldUV)<1e-14 ? Math.Abs(newUV)>1e-14 : newUV/oldUV<.2 || newUV/oldUV>5) return false;
                    }
                }
                if(removed!=2) return false;
                int shared=0;
                foreach(int f in Faces(b)) for(int k=f;k<f+3;k++)
                {
                    int j=ix[k]; if(j!=a && j!=b && marked[j]==stamp) {shared++;marked[j]++;}
                }
                return shared==2;
            }
            var edges=new List<(int a,int b,double dist,double err,double shade)>(ix.Length);
            foreach(var kv in count)
            {
                int i=kv.Key.lo,j=kv.Key.hi;
                if(protect[i] || protect[j]) continue;
                V delta=g.P[i]-g.P[j];
                if(delta.Sq>.035*.035) continue;
                double shade=g.N==null?0:Math.Max(0,1-g.N[i].Cos(g.N[j]));
                if(shade>.025) continue;
                if(g.UV!=null)
                {
                    double d=(g.UV[i]-g.UV[j]).Sq;
                    if(d>.045*.045) continue;
                    shade+=d;
                }
                if(g.T!=null)
                {
                    double cos=g.T[i].Cos(g.T[j]);
                    if(cos<.975 || g.Hand[i]!=g.Hand[j]) continue;
                    shade+=Math.Max(0,1-cos);
                }
                double Cost(int a)
                {
                    double q=0;
                    foreach(int f in Faces(a))
                    {
                        var plane=planes[f/3];double d=delta.Dot(plane);
                        q+=d*d/plane.Sq;
                    }
                    return q/Faces(a).Length+.0001*delta.Sq;
                }
                if(Allowed(i,j)) edges.Add((i,j,delta.Sq,Cost(i),shade));
                if(Allowed(j,i)) edges.Add((j,i,delta.Sq,Cost(j),shade));
            }
            Output best=null; double bestMerit=0;
            foreach(double weight in new[]{.03,1.0})
            {
                double cutoff=weight<.5?.035:.018;
                var locks=(bool[])protect.Clone(); var remap=Enumerable.Range(0,n).ToArray();
                double max=0,sum=0; int removed=0;
                foreach(var edge in edges.Where(e=>e.dist<=cutoff*cutoff)
                    .OrderBy(e=>e.err+weight*.0001*e.shade).ThenBy(e=>e.a).ThenBy(e=>e.b))
                {
                    int a=edge.a,b=edge.b;
                    if(locks[a] || locks[b]) continue;
                    remap[a]=b; removed++;
                    foreach(int f in Faces(a)) for(int k=f;k<f+3;k++) locks[ix[k]]=true;
                    max=Math.Max(max,edge.dist);sum+=edge.shade;
                }
                if(removed*6<ix.Length*.08 || max<=0) continue;
                var output=new List<int>(ix.Length);
                var seen=new HashSet<(int,int,int)>(); bool valid=true;
                for(int f=0;f<ix.Length;f+=3)
                {
                    int i=remap[ix[f]],j=remap[ix[f+1]],k=remap[ix[f+2]];
                    if(i==j || j==k || k==i) continue;
                    int lo=Math.Min(i,Math.Min(j,k)),hi=Math.Max(i,Math.Max(j,k));
                    if(!seen.Add((lo,i+j+k-lo-hi,hi))) {valid=false;break;}
                    output.Add(i);output.Add(j);output.Add(k);
                }
                if(!valid || output.Count==0 || ix.Length-output.Count!=6*removed) continue;
                double merit=removed/(1+Math.Sqrt(max)*15+sum/removed*100);
                if(merit<=bestMerit) continue;
                var candidate=Pack(src,new[]{output.ToArray()},remap,true);
                if(candidate.Bytes(src)>=src.Bytes) continue;
                candidate.MaxMove=Math.Sqrt(max);candidate.NormalWeight=weight;
                best=candidate;bestMerit=merit;
            }
            return best;
        }
    }
}
#endif
