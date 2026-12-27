using System;
using System.Collections.Generic;
using System.Linq;
using Teleology;
using V=Teleology.SDMeshCore.V;
using Geometry=Teleology.SDMeshCore.Geometry;
using Input=Teleology.SDMeshCore.Input;

static class SDMeshTests
{
    static int n;
    static void Assert(bool b,string note){if(!b)throw new Exception(note); n++;}
    static Input Mesh(int count,params int[][] indices)
    {
        var s=new Input{Indices=indices,Strides=new[]{12,8},Streams=new[]{new byte[count*12],new byte[count*8]}};
        for(int i=0;i<count;i++) Binary(s.Streams[0],i*12,i);
        return s;
    }
    static void Binary(byte[] dst,int i,int x) => Buffer.BlockCopy(BitConverter.GetBytes(x),0,dst,i,4);
    static void Validate(Input s)
    {
        var o=SDMeshCore.Exact(s,true); if(o==null)return;
        Assert(o.Bytes(s)<=s.Bytes && o.FetchBefore>=o.FetchAfter,"cost");
        Assert(o.Indices.Length==s.Indices.Length,"submesh count");
        for(int i=0;i<s.Indices.Length;i++)
        {
            Assert(o.Indices[i].Length==s.Indices[i].Length,"index count");
            for(int j=0;j<o.Indices[i].Length;j++)
            for(int k=0;k<s.Streams.Length;k++)
            {
                int stride=s.Strides[k];
                int a=s.Indices[i][j]*stride,b=o.Source[o.Indices[i][j]]*stride;
                if(!s.Streams[k].AsSpan(a,stride).SequenceEqual(s.Streams[k].AsSpan(b,stride))) throw new Exception("vertex changed");
            }
        }
    }
    static int[] Grid(int side)
    {
        var triangles=new List<int>();
        for(int x=0;x<side-1;x++)for(int y=0;y<side-1;y++)
        {
            int k=x+y*side;
            triangles.AddRange(new[]{k,k+1,k+side,k+side,k+1,k+side+1});
        }
        return triangles.ToArray();
    }
    static void LodTest()
    {
        const int side=65;int count=side*side;
        var s=Mesh(count,Grid(side));
        var p=Enumerable.Range(0,count).Select(i=>new V((i%side)/64.0,(i/side)/64.0)).ToArray();
        var g=new Geometry{P=p,N=Enumerable.Repeat(new V(0,0,1),count).ToArray(),UV=p.ToArray(),
            T=Enumerable.Repeat(new V(1,0,0),count).ToArray(),Hand=Enumerable.Repeat(1,count).ToArray()};
        var o=SDMeshCore.Simplify(s,g);
        Assert(o!=null && o.IndexCount<s.IndexCount*.92,"LOD reduction");
        Assert(o.MaxMove<=.035 && o.MaxMove>0,"distance gate");
        Assert(o.Source.Distinct().Count()==o.Source.Length,"unique endpoints");
        var seen=o.Source.ToHashSet();
        for(int i=0;i<count;i++)if(p[i].x==0 || p[i].y==0 || p[i].x==1 || p[i].y==1)
            Assert(seen.Contains(i),"boundary");
        int[] tri=o.Indices[0].Select(i=>o.Source[i]).ToArray();
        double area=0;
        for(int j=0;j<tri.Length;j+=3)
        {
            V a=p[tri[j]],b=p[tri[j+1]],c=p[tri[j+2]];
            double signed=(b-a).Cross(c-a).z;
            if(signed<=0)throw new Exception("triangle flipped");
            area+=signed*.5;
        }
        Assert(Math.Abs(area-1)<1e-9,"planar coverage");
        var next=SDMeshCore.Simplify(s,g);
        Assert(o.Source.SequenceEqual(next.Source) && o.Indices[0].SequenceEqual(next.Indices[0]),"LOD repeatability");
        Console.WriteLine($"Flat 65x65, triangles {s.IndexCount/3} -> {o.IndexCount/3}, area {area}, boundary fixed, movement {o.MaxMove:g4}, candidate {o.NormalWeight}");
        g.UV=Enumerable.Range(0,count).Select(i=>new V(i%side,i/side)).ToArray();
        Assert(SDMeshCore.Simplify(s,g)==null,"UV delta");
        g.UV=p.ToArray();
        g.N=Enumerable.Range(0,count).Select(i=>new V(i%3==0?1:0,i%3==1?1:0,i%3==2?1:0)).ToArray();
        Assert(SDMeshCore.Simplify(s,g)==null,"hard normals");
        g.N[3]=new V(double.NaN,0,0);
        Assert(SDMeshCore.Simplify(s,g)==null,"NaN");
        g.N=null;
        g.Hand=Enumerable.Range(0,count).Select(i=>i%side<33?-1:1).ToArray();
        var repeated=SDMeshCore.Simplify(s,g);
        Assert(repeated!=null,"independent tangent sides");
        int old=s.Indices[0][1];s.Indices[0][1]=0;
        Assert(SDMeshCore.Simplify(s,g)==null,"degenerate triangles");s.Indices[0][1]=old;
        Array.Reverse(s.Indices[0],0,3);
        Assert(SDMeshCore.Simplify(s,g)==null,"inconsistent face winding");
        Array.Reverse(s.Indices[0],0,3);
        var triple=Mesh(count,s.Indices[0].Concat(s.Indices[0].Take(3)).ToArray());
        Assert(SDMeshCore.Simplify(triple,g)==null,"non-manifold edge");
        int[] seamIndices=s.Indices[0].Concat(s.Indices[0].Select(i=>i+count)).ToArray();
        var dup=Mesh(count*2,seamIndices);
        Assert(SDMeshCore.Simplify(dup,new Geometry{P=p.Concat(p).ToArray()})==null,"coincident positions");
    }
    static void Building()
    {
        const int side=65;
        var x=Enumerable.Range(0,side*side).Select(i=>new V(i%side,i/side,0)).ToArray();
        var t=Grid(side);
        ulong Views(V lo,V hi)
        {
            ulong bits=0;
            for(int c=0;c<4;c++)if((8+c*16)>=lo.x && (8+c*16)<=hi.x)bits|=3UL<<(c*2);
            return bits;
        }
        SDMeshPartition.Result Choose(ulong visible,Func<V,V,ulong> mask)
        {
            var best=SDMeshPartition.Options(x,t,visible,mask,12,640,1).FirstOrDefault();
            return best==null ? null : SDMeshPartition.Replay(x,t,visible,mask,12,640,1,best.Code);
        }
        var split=Choose(255,Views);
        Assert(split!=null && split.Parts.Length==4,"expected four sections");
        Assert(split.TrainGain>.5 && split.ValidationGain>.5,"split benefit");
        var triangles=new HashSet<(int,int,int)>();
        for(int j=0;j<t.Length;j+=3) triangles.Add((t[j],t[j+1],t[j+2]));
        foreach(var part in split.Parts)
        for(int j=0;j<part.Length;j+=3)
            if(!triangles.Remove((part[j],part[j+1],part[j+2])))throw new Exception("duplicate or changed face");
        Assert(triangles.Count==0,"lost face");
        Assert(Choose(255,(a,b)=>255)==null,"all visible");
        Assert(Choose(0,Views)==null,"empty views");
        Assert(Choose(255,(a,b)=>Views(a,b)|170UL)==null,"holdout regression");
        Assert(Choose(255,(a,b)=>Views(a,b)|85UL)==null,"training regression");
        // Keep the legacy triangle-based score comparable while exercising the production vertex-based planner.
        double cost=0;
        foreach(var part in split.Parts)
        {
            var mask=Views(new V(part.Min(i=>x[i].x),0),new V(part.Max(i=>x[i].x),0));
            for(int bit=1;bit<8;bit+=2)if((mask&(1UL<<bit))!=0)cost+=640+part.Length/3;
        }
        double reduction=1-cost/(4*(640+t.Length/3));
        Console.WriteLine($"Architecture {t.Length/3} triangles, {split.Parts.Length} chunks, held-out proxy reduction {reduction:F4}");
    }
    static void Main()
    {
        var a=Mesh(4,new[]{0,1,2},new[]{3,1,2});
        Assert(SDMeshCore.Exact(a,true)==null,"already compact");
        Binary(a.Streams[0],36,0);Binary(a.Streams[1],24,1);
        Assert(SDMeshCore.Exact(a,true)==null,"UV/second stream differs");
        Binary(a.Streams[1],24,0);
        Assert(SDMeshCore.Exact(a,true).Source.Length==3,"byte-identical vertices");
        Assert(SDMeshCore.Exact(a,false)==null,"vertex ID guard");
        a.Wide=true;
        var exact=SDMeshCore.Exact(a,false);
        Assert(!exact.Wide && exact.Source.SequenceEqual(new[]{0,1,2,3}) && exact.Indices.SequenceEqual(a.Indices),"width only");
        a.Indices[0][0]=-1;
        try { SDMeshCore.Exact(a,true);throw new Exception("negative index"); }
        catch(ArgumentException) {n++;}
        var rng=new Random(999);
        for(int i=0;i<130;i++)
        {
            int count=rng.Next(30,2500);
            var mesh=Mesh(count,Enumerable.Range(0,count*3).Select(x=>rng.Next(count)).ToArray(),
                Enumerable.Range(0,180).Select(x=>rng.Next(count)).ToArray());
            mesh.Wide=i%3==0;
            for(int v=0;v<count;v++)
            {
                Binary(mesh.Streams[0],v*12,rng.Next(35));
                Binary(mesh.Streams[1],v*8,rng.Next(10));
            }
            Validate(mesh);
        }
        int size=10000;
        int[] scramble=Enumerable.Range(0,size).OrderBy(i=>rng.Next()).ToArray();
        var scrambled=Mesh(size,Grid(100).Select(i=>scramble[i]).ToArray());
        var line=SDMeshCore.Exact(scrambled,true);
        Assert(line!=null && line.FetchBefore>line.FetchAfter,"fetch");
        Console.WriteLine($"Randomized grid, estimated 64-byte line visits {line.FetchBefore} -> {line.FetchAfter}");
        LodTest();Building();Console.WriteLine($"PASS {n} checks");
    }
}
