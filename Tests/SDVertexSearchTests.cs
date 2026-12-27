using System;
using System.Linq;
using Teleology;
using Input=Teleology.SDMeshCore.Input;

static class SDVertexSearchTests
{
    static int assertions;
    static void Check(bool ok){if(!ok)throw new Exception("Failed at "+assertions);assertions++;}
    static long Cost(int[][] parts,int[] strides,int line)
    {
        long lines=0;
        foreach(int stride in strides)foreach(var p in parts)
        {
            var tags=Enumerable.Repeat(-1,128).ToArray();
            foreach(int i in p)
            {
                int end=((i+1)*stride-1)/line;
                for(int j=i*stride/line;j<=end;j++)
                    if(tags[j%128]!=j){tags[j%128]=j;lines++;}
            }
        }
        return lines;
    }
    static Input Mesh(Random r,int n,int m,bool wide)
    {
        var ids=Enumerable.Range(0,n).OrderBy(i=>r.Next()).ToArray();
        int hot=r.Next(5,Math.Max(6,n/12));
        int[][] triangles=new int[2][];
        for(int p=0;p<2;p++)
        {
            var sub=triangles[p]=new int[3*m];
            for(int k=0;k<sub.Length;k+=3)
            {
                int i=r.Next(hot,n-1);
                sub[k]=ids[r.Next(hot)];sub[k+1]=ids[i];sub[k+2]=ids[i+1];
            }
        }
        var s=new Input{Indices=triangles,Strides=new[]{12,8},Streams=new[]{new byte[n*12],new byte[n*8]},Wide=wide};
        foreach(var a in s.Streams)r.NextBytes(a);
        return s;
    }
    static void Main()
    {
        int improved=0;
        long before=0,after=0;
        var random=new Random(120);
        for(int k=0;k<64;k++)
        {
            int n=random.Next(256,4200);
            var s=Mesh(random,n,n*2,k%2!=0);
            var identity=SDMeshCore.Exact(s,false,8);
            if(s.Wide)Check(identity!=null && identity.Source.SequenceEqual(Enumerable.Range(0,n)) && identity.Indices==s.Indices && !identity.Wide);
            else Check(identity==null);
            var basePlan=SDMeshCore.Exact(s,true);
            var o=SDMeshCore.Exact(s,true,8);
            var repeat=SDMeshCore.Exact(s,true,8);
            Check((o!=null)==(repeat!=null));
            Check(o!=null || basePlan==null);
            if(o==null)continue;
            Check(o.Bytes(s)<=(basePlan?.Bytes(s)??s.Bytes));
            Check(o.Source.SequenceEqual(repeat.Source));
            Check(o.Indices.Length==s.Indices.Length);
            foreach(int line in new[]{64,128})
            {
                long a=Cost(basePlan?.Indices??s.Indices,s.Strides,line),b=Cost(o.Indices,s.Strides,line);
                Check(b<=a);before+=a;after+=b;
                if(line==64)Check(b==o.FetchAfter);
            }
            if(o.WinningRound>0)improved++;
            for(int sub=0;sub<o.Indices.Length;sub++)
            {
                Check(o.Indices[sub].SequenceEqual(repeat.Indices[sub]));
                Check(o.Indices[sub].Length==s.Indices[sub].Length);
                for(int j=0;j<s.Indices[sub].Length;j++)
                    Check(o.Source[o.Indices[sub][j]]==s.Indices[sub][j]);
            }
        }
        Check(improved>0 && before>after);
        Console.WriteLine($"Refined {improved}/64 synthetic meshes, summed 64/128 byte line estimates {before} -> {after}");
        Console.WriteLine($"PASS {assertions} checks on index order, attributes, submeshes, cost guards and deterministic local search");
    }
}
