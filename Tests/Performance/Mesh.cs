using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.Linq;
using P=Prior.SDMeshCore;
using M=Teleology.SDMeshCore;
using L=Prior.SDMeshPartition;
using B=Teleology.SDMeshPartition;
class Comparison
{
    static int count=0;
    static void Same(bool v){if(!v)throw new Exception("mismatch "+count);count++;}
    static void Same(P.Output old,M.Output next)
    {
        Same((old==null)==(next==null));if(old==null)return;
        Same(old.Wide==next.Wide && old.WinningRound==next.WinningRound && old.NormalWeight==next.NormalWeight &&
          old.MaxMove==next.MaxMove && old.FetchAfter==next.FetchAfter && old.FetchBefore==next.FetchBefore);
        Same(old.Source.SequenceEqual(next.Source));
        Same(old.Indices.Length==next.Indices.Length);
        for(int j=0;j<old.Indices.Length;j++)Same(old.Indices[j].SequenceEqual(next.Indices[j]));
    }
    static void Same(L.Result[] a,B.Result[] b){
        Same(a.Length==b.Length);
        for(int i=0;i<a.Length;i++) {
            Same(a[i].TrainGain==b[i].TrainGain && a[i].CheckGain==b[i].CheckGain && a[i].Gain==b[i].Gain &&
             a[i].ValidationGain==b[i].ValidationGain&& a[i].Code==b[i].Code && a[i].Bytes==b[i].Bytes);
            if(a[i].Parts!=null)for(int j=0;j<a[i].Parts.Length;j++)Same(a[i].Parts[j].SequenceEqual(b[i].Parts[j]));
        }
    }
    static void Bench(string label,Func<object> prior,Func<object> now,int steps=3)
    {
        prior();now();
        (double,long) Run(Func<object> f) {
            var sw=new Stopwatch();
            long n=GC.GetAllocatedBytesForCurrentThread();
            sw.Start();
            for(int i=0;i<steps;i++)GC.KeepAlive(f());
            sw.Stop();
            return (sw.Elapsed.TotalMilliseconds/steps,(GC.GetAllocatedBytesForCurrentThread()-n)/steps);
        }
        var old=new List<double>();var cur=new List<double>();long x=0,y=0;
        for(int t=0;t<9;t++){
            if(t%2==0){var a=Run(prior);var b=Run(now); old.Add(a.Item1);cur.Add(b.Item1);x=a.Item2;y=b.Item2;}
            else{var b=Run(now);var a=Run(prior);old.Add(a.Item1);cur.Add(b.Item1);}
        }
        old.Sort();cur.Sort(); Console.WriteLine($"{label,-30} {old[4],8:F3} {cur[4],8:F3} ms {old[4]/cur[4],6:F2}x   {x,10} {y,10} bytes");
    }
    static void Exact(Random r,int n,int[][] indices,int[] strides,int copies,bool wide,int rounds,string title=null)
    {
        byte[][] streams=strides.Select(x=>new byte[n*x]).ToArray();
        foreach(var part in streams){r.NextBytes(part);int bytes=part.Length/n;
            for(int j=n-copies;j<n;j++)Buffer.BlockCopy(part,r.Next(n-copies)*bytes,part,j*bytes,bytes);}
        var p=new P.Input{Streams=streams,Indices=indices,Strides=strides,Wide=wide};
        var m=new M.Input{Streams=streams,Indices=indices,Strides=strides,Wide=wide};
        Same(P.Exact(p,true,rounds),M.Exact(m,true,rounds));
        if(title!=null)Bench(title,()=>P.Exact(p,true,rounds),()=>M.Exact(m,true,rounds),2);
    }
    static int[] Grid(int side) {
        var a=new int[(side-1)*(side-1)*6];int i=0;
        for(int y=0;y<side-1;y++)for(int x=0;x<side-1;x++){
            int b=y*side+x;a[i++]=b;a[i++]=b+1;a[i++]=b+side;a[i++]=b+side;a[i++]=b+1;a[i++]=b+side+1;
        }
        return a;
    }
    static void Main() {
        var r=new Random(164243);
        for(int i=0;i<900;i++){
            int n=r.Next(3,1600),copies=i%3==0?0:r.Next(n);
            var ids=Enumerable.Range(0,r.Next(1,6)).Select(_=>Enumerable.Range(0,r.Next(1,n)*3).Select(_=>r.Next(n)).ToArray()).ToArray();
            var strides=Enumerable.Range(0,r.Next(1,5)).Select(_=>r.Next(1,143)).ToArray();
            Exact(r,n,ids,strides,copies,i%2==0,r.Next(14));
        }
        Console.WriteLine("Exact 900 randomized inputs OK "+count);
        int side=256;int size=side*side;int[] grid=Grid(side);
        var scramble=Enumerable.Range(0,size).OrderBy(_=>r.Next()).ToArray();
        foreach(var rounds in new[]{0,8}) {
            Exact(r,size,new[]{grid},new[]{32},0,true,rounds,"Grid32 R"+rounds);
            Exact(r,size,new[]{grid.Select(i=>scramble[i]).ToArray()},new[]{12,8},0,true,rounds,"Shuffled 12+8 R"+rounds);
            Exact(r,size,new[]{grid},new[]{32},size/4,true,rounds,"Duplicate 32 R"+rounds);
        }
        var vertices=Enumerable.Range(0,size).Select(i=>new P.V(i%side,i/side,3.0*Math.Sin(i/120.0))).ToArray();
        var points=vertices.Select(v=>new M.V(v.x,v.y,v.z)).ToArray();
        ulong View(double lo,double hi) {ulong mask=0;for(int j=0;j<24;j++)if(lo<=j*11&&j*11<=hi)mask|=3UL<<(2*j);return mask;}
        L.Result[] Old()=>L.Options(vertices,grid,(1UL<<48)-1,(x,y)=>View(x.x,y.x),32,640,1);
        B.Result[] New()=>B.Options(points,grid,(1UL<<48)-1,(x,y)=>View(x.x,y.x),32,640,1);
        Same(Old(),New());
        for(int code=1;code<=9;code++){
            var l=L.Replay(vertices,grid,(1UL<<48)-1,(x,y)=>View(x.x,y.x),32,640,1,code);
            var b=B.Replay(points,grid,(1UL<<48)-1,(x,y)=>View(x.x,y.x),32,640,1,code);
            Same((l==null)==(b==null)); if(l!=null)Same(new[]{l},new[]{b});
        }
        Bench("Partition 130050 tris",()=>Old(),()=>New(),1);
        {
            int n=129;int[] indices=Grid(n);
            var p=new P.Input{Streams=new[]{new byte[n*n*12]},Strides=new[]{12},Indices=new[]{indices}};
            var m=new M.Input{Streams=p.Streams,Strides=p.Strides,Indices=p.Indices};
            var pg=new P.Geometry{P=Enumerable.Range(0,n*n).Select(i=>new P.V((i%n)/(double)n,(i/n)/(double)n)).ToArray()};
            var mg=new M.Geometry{P=pg.P.Select(v=>new M.V(v.x,v.y,v.z)).ToArray()};
            Same(P.Simplify(p,pg),M.Simplify(m,mg));
            Bench("LOD 32768 tris",()=>P.Simplify(p,pg),()=>M.Simplify(m,mg),1);
        }
        for(int j=0;j<120;j++){
            int n=j==119?16384:r.Next(1,1800),cap=r.Next(2,128),span=r.Next(2,40);
            var a=Enumerable.Range(0,n).Select(i=>new Prior.Spatial.Item(i,24,36,r.Next(128),r.Next(2+j%4),r.Next(80),.2f,.3f,.2f)).ToArray();
            var b=a.Select(v=>new Teleology.Spatial.Item(v.Id,v.Vertices,v.Indices,v.X,v.Y,v.Z,v.Rx,v.Ry,v.Rz)).ToArray();
            List<int[]> A()=>Prior.Spatial.Partition(a,cap,span);
            List<int[]> B()=>Teleology.Spatial.Partition(b,cap,span);
            var old=A();var cur=B();Same(old.Count==cur.Count);
            for(int k=0;k<old.Count;k++)Same(old[k].SequenceEqual(cur[k]));
            if(j==119)Bench("Spatial 16384",()=>A(),()=>B(),1);
        }
        Console.WriteLine("PASS "+count+" validations");
    }
}
