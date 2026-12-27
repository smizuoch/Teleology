// .NET 8 console fixture. Build with SDMeshCore.cs and
// UNITY_EDITOR,UNITY_6000_0_OR_NEWER. Pass output filename as argv[0].
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Teleology;
using V=Teleology.SDMeshCore.V;
static class SDMeshFixture
{
    static V Position(double u,double v)
    {
        double a=.284+.026*Math.Cos(16*u+2*v)+.012*Math.Cos(6*v);
        double r=.688+a*Math.Cos(v);
        return new V(r*Math.Cos(u),r*Math.Sin(u),a*Math.Sin(v));
    }
    static V Normal(double u,double v)
    {
        const double e=1e-5;
        var n=(Position(u+e,v)-Position(u-e,v)).Cross(Position(u,v+e)-Position(u,v-e));
        double s=1/Math.Sqrt(n.Sq);
        return new V(n.x*s,n.y*s,n.z*s);
    }
    static void Main(string[] args)
    {
        const int U=256,W=64,N=U*W;
        var rng=new Random(1337);
        int[] order=Enumerable.Range(0,N).OrderBy(i=>rng.Next()).ToArray();
        int At(int i,int j)=>order[(i%U)*W+j%W];
        var pos=new V[N];var nor=new V[N];
        var list=new List<int>();
        for(int i=0;i<U;i++)
        for(int j=0;j<W;j++)
        {
            double u=2*Math.PI*i/U,v=2*Math.PI*j/W;int k=At(i,j);
            pos[k]=Position(u,v);nor[k]=Normal(u,v);
            int next=At(i+1,j),up=At(i,j+1),diag=At(i+1,j+1);
            list.AddRange(new[]{k,next,diag,k,diag,up});
        }
        var p=pos.SelectMany(v=>new[]{(float)v.x,(float)v.y,(float)v.z}).ToArray();
        var n=nor.SelectMany(v=>new[]{(float)v.x,(float)v.y,(float)v.z}).ToArray();
        var src=new SDMeshCore.Input{Wide=false,Strides=new[]{12,12},Streams=new[]{new byte[N*12],new byte[N*12]},Indices=new[]{list.ToArray()}};
        Buffer.BlockCopy(p,0,src.Streams[0],0,p.Length*4);
        Buffer.BlockCopy(n,0,src.Streams[1],0,n.Length*4);
        double scale=Enumerable.Range(0,3).Max(k=>p.Where((v,i)=>i%3==k).Max()-p.Where((v,i)=>i%3==k).Min());
        for(int i=0;i<N;i++)
        {
            pos[i]=new V(p[3*i]/scale,p[3*i+1]/scale,p[3*i+2]/scale);
            nor[i]=new V(n[3*i],n[3*i+1],n[3*i+2]);
        }
        var exact=SDMeshCore.Exact(src,true);
        var far=SDMeshCore.Simplify(src,new SDMeshCore.Geometry{P=pos,N=nor,Hand=null,T=null,UV=null});
        if(exact==null || far==null) throw new Exception("No accepted generated fixture");
        using var wr=new BinaryWriter(File.Create(args[0]));
        wr.Write(far.MaxMove);wr.Write(far.NormalWeight);wr.Write(scale);
        void Write(int[] map,int[] triangle)
        {
            wr.Write(map.Length);wr.Write(triangle.Length);
            foreach(var i in map) foreach(var data in src.Streams) wr.Write(data,i*12,12);
            foreach(var i in triangle)wr.Write(i);
        }
        Write(Enumerable.Range(0,N).ToArray(),src.Indices[0]);
        Write(exact.Source,exact.Indices[0]);Write(far.Source,far.Indices[0]);
        Console.WriteLine($"Triangles {src.IndexCount/3} -> {far.IndexCount/3}, movement {far.MaxMove}, normal weight {far.NormalWeight}");
    }
}
