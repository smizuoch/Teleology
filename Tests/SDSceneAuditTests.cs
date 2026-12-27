using System;
using System.Collections.Generic;
using Teleology;
namespace Teleology
{
    class Mesh {public int vertexCount;public static implicit operator bool(Mesh m)=>m!=null;}
    class MeshFilter {public Mesh sharedMesh;}
    class Renderer
    {
        public bool enabled=true,forceRenderingOff,activeInHierarchy=true;
        public Renderer gameObject=>this;
        public MeshFilter filter;
        public bool TryGetComponent<T>(out T value)where T:class{value=filter as T;return value!=null;}
        public static implicit operator bool(Renderer r)=>r!=null;
    }
    class SDAutoPlan {public readonly Dictionary<Renderer,object> Targets=new Dictionary<Renderer,object>();}
}
static class SDSceneAuditTests
{
    static int n;
    static void Assert(bool ok){if(!ok)throw new Exception("Renderer accounting");n++;}
    static void Main()
    {
        var p=new SDAutoPlan();
        Renderer Add(Mesh mesh){var r=new Renderer{filter=new MeshFilter{sharedMesh=mesh}};p.Targets.Add(r,null);return r;}
        var a=new Mesh{vertexCount=30};var b=new Mesh{vertexCount=42};
        Assert(SDSceneAudit.Geometry(p)==(0,0,0));
        Add(a);var r=Add(b);
        Assert(SDSceneAudit.Geometry(p)==(2,72,0));
        r.filter.sharedMesh=a;
        Assert(SDSceneAudit.Geometry(p)==(2,60,.5));
        Add(b).enabled=false;Add(b).activeInHierarchy=false;Add(b).forceRenderingOff=true;Add(null);Add(a).filter=null;
        Assert(SDSceneAudit.Geometry(p)==(2,60,.5));
        a.vertexCount=int.MaxValue;
        Assert(SDSceneAudit.Geometry(p)==(2,4294967294L,.5));
        var rng=new Random(13);
        for(int i=0;i<1000;i++)
        {
            p.Targets.Clear();
            int count=rng.Next(1,100);
            long sum=0;
            var seen=new HashSet<Mesh>();
            for(int j=0;j<count;j++)
            {
                Mesh m=rng.Next(2)==0?a:b;
                Add(m);seen.Add(m);sum+=m.vertexCount;
            }
            Assert(SDSceneAudit.Geometry(p)==(count,sum,1-seen.Count/(double)count));
        }
        Console.WriteLine($"PASS {n} geometry accounting checks. Unlit mock renderers, no material slot meshes, no Unity.");
    }
}
