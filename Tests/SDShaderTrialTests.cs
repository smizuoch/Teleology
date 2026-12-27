#if SD_TRIAL13_TEST
using System;
using System.Linq;
using System.Collections.Generic;
using System.Text;
using Teleology;
using UnityEngine;
using UnityEngine.Rendering;
using Slot=Teleology.WorldShaders.Slot;

namespace UnityEngine.Rendering
{
    public enum MeshUpdateFlags { DontRecalculateBounds }
    public struct SubMeshDescriptor { public Bounds bounds; public int indexCount; }
}
namespace UnityEngine
{
    public class Object
    {
        public static implicit operator bool(Object a)=>a!=null;
        public static Mesh Instantiate(Mesh m){pending++;return new Mesh{indices=(int[])m.indices.Clone()};}
        public static int pending;
        public static void DestroyImmediate(Mesh m)=>pending--;
    }
    public struct Vector3
    {
        public Vector3(float x,float y,float z){this.x=x;this.y=y;this.z=z;}
        public float x,y,z;
        public static Vector3 operator*(Vector3 a,int s)=>a;
        public static Vector3 operator+(Vector3 a,Vector3 b)=>a;
        public float sqrMagnitude=>1;
    }
    public struct Quaternion
    {
        public static Quaternion Euler(int x,int y,int z)=>default;
        public static Vector3 operator*(Quaternion q,Vector3 v)=>v;
    }
    public struct Matrix
    {
        public Vector3 MultiplyVector(Vector3 v)=>v;
        public Vector3 MultiplyPoint3x4(Vector3 v)=>v;
    }
    public class Bounds
    {
        public Bounds(Vector3 a,Vector3 b){}
        public Vector3 center=>default;
        public Vector3 extents=>default;
    }
    public static class Mathf {public static float Abs(float v)=>Math.Abs(v);}
    public class Material
    {
        public int id;
        public int GetInstanceID()=>id;
    }
    public class Mesh:Object
    {
        public int[] indices;
        public int subMeshCount=>indices.Length;
        public SubMeshDescriptor GetSubMesh(int i)=>new SubMeshDescriptor{bounds=new Bounds(default,default),indexCount=indices[i]};
        public void SetSubMesh(int i,SubMeshDescriptor d,MeshUpdateFlags flags)=>indices[i]=d.indexCount;
        public int GetIndexCount(int i)=>indices[i];
    }
    public class MeshFilter {public Mesh sharedMesh;}
    public class GameObject {public int layer=0; public bool activeInHierarchy=true;}
    public class Renderer
    {
        public MeshFilter filter=new MeshFilter();
        public Material[] sharedMaterials;
        public GameObject gameObject=new GameObject();
        public bool forceRenderingOff,enabled=true;
        public string name=>"test";
        public Bounds bounds=>new Bounds(default,default);
        public Matrix localToWorldMatrix=>default;
        public T GetComponent<T>() where T:class=>filter as T;
    }
    public class MeshRenderer:Renderer{}
}
namespace Teleology
{
    internal class WorldShaders
    {
        public enum Route{Keep,Instance}
        public class Slot
        {
            public Mesh Mesh;
            public Renderer R;
            public Material Material;
            public Route Mode;
            public int Index;
            public string Asset,Reason,Path;
            public bool Change=>Mode!=Route.Keep;
        }
        public List<Slot> Rows=new List<Slot>();
        public void FilterGroups(int i){}
        public int Changes=>Rows.Count(r=>r.Change);
    }
    internal class SDAutoPlan
    {
        public WorldShaders World=new WorldShaders();
        public static bool New(Slot a)=>a.Change && a.Material.id!=55;
        public double Priority(Slot x)=>1;
    }
    internal class SDView
    {
        public static SDView Look(Bounds b,Vector3 d,string label)=>new SDView();
    }
    internal class SDQuality
    {
        public static SDAutoPlan plan;
        public static int hidden=-1;
        public static bool fail;
        public SDQuality(SDView[] views,int resolution){}
        internal class Set {public int Value;}
        internal class Check {public bool Passed;}
        internal Set Take(string label)
        {
            int c=plan.World.Rows.Count(x=>x.Index!=hidden && !x.R.forceRenderingOff &&
                x.R.filter.sharedMesh.indices[x.Index]!=0);
            if(fail && c<plan.World.Rows.Count)throw new OperationCanceledException();
            return new Set{Value=c};
        }
        internal Check Compare(Set a,Set b,int profile,bool approx)=>new Check{Passed=a.Value==b.Value};
    }
}
class SDShaderTrialTests
{
    static int count;
    static void Expect(bool b){if(!b)throw new Exception("test "+count);count++;}
    static void Add(int copies,params int[] ids)
    {
        var mesh=new Mesh{indices=ids.Select(x=>3).ToArray()};
        for(int i=0;i<copies;i++)
        {
            var r=new MeshRenderer{sharedMaterials=ids.Select(k=>new Material{id=k}).ToArray()};
            r.filter.sharedMesh=mesh;
            for(int s=0;s<ids.Length;s++)
                SDQuality.plan.World.Rows.Add(new Slot{Index=s,R=r,Material=r.sharedMaterials[s],Asset=ids[s].ToString(),
                    Mesh=mesh,Mode=WorldShaders.Route.Instance,Path="scene"});
        }
    }
    static void Main()
    {
        var a=new SDVariantRules(new[]{"INSTANCING_ON","STEREO_INSTANCING_ON","NORMAL","ALPHA","SD_PARTICLE_IDS"});
        var key=a.Add(new[]{"NORMAL","STEREO_INSTANCING_ON","NORMAL","INSTANCING_ON","ignored"});
        var mono=a.Add(Array.Empty<string>());
        Expect(key=="INSTANCING_ON NORMAL STEREO_INSTANCING_ON");
        Expect(a.Status(key)=="NO_CALLBACK");
        a.Begin();Expect(a.Status(key)=="NO_D3D_DATA");
        a.Observe(new[]{"NORMAL","INSTANCING_ON"},"Tier1");
        Expect(a.Status(key)=="NOT_OBSERVED");
        a.Observe(key.Split(' ').Append("ALPHA"),"Tier3");
        Expect(a.Status(key)=="NOT_OBSERVED");
        a.Observe(key.Split(' ').Reverse(),"Tier3");
        a.Observe(key.Split(' ').Append("outside_pass"),"Tier2");
        Expect(a.Status(key)=="OBSERVED Tier2,Tier3");
        Expect(a.Status(mono)=="NOT_OBSERVED");
        a.Observe(Array.Empty<string>(),"Tier1");
        Expect(a.Status(mono)=="OBSERVED Tier1");
        var saved=a.Add(new[]{"SD_PARTICLE_IDS"});
        Expect(a.Status(saved)=="NOT_OBSERVED");
        a.Observe(new[]{"SD_PARTICLE_IDS"},"Tier3");
        Expect(a.Status(saved)=="OBSERVED Tier3");
        SDAutoPlan Reset()=>SDQuality.plan=new SDAutoPlan();
        bool Run(int pass=0)=>SDMaterialTrial.Select(SDQuality.plan,new List<SDView>(),1,64,2,pass,new StringBuilder(),out _);
        var p=Reset();Add(2,2,3);
        Expect(Run()&&p.World.Changes==4);
        Expect(p.World.Rows.All(x=>x.R.filter.sharedMesh==x.Mesh));
        p=Reset();Add(2,55,4);Expect(Run()&&p.World.Changes==4);
        p=Reset();Add(2,2,3);SDQuality.hidden=1;Expect(!Run());SDQuality.hidden=-1;
        p=Reset();Add(2,2,3);p.World.Rows[1].Mode=WorldShaders.Route.Keep;Expect(!Run());
        p=Reset();Add(2,2);Add(2,3);Expect(Run() && p.World.Rows.First(x=>x.Change).Material.id==2);
        p=Reset();Add(2,2);Add(2,3);Expect(Run(1) && p.World.Rows.First(x=>x.Change).Material.id==3);
        p=Reset();Add(2,2,3);SDQuality.fail=true;
        try{Run();Expect(false);}catch(OperationCanceledException){}
        Expect(p.World.Rows.All(x=>x.R.filter.sharedMesh==x.Mesh) && UnityEngine.Object.pending==0);
        p=Reset();Add(2,2);
        try{Run();Expect(false);}catch(OperationCanceledException){}
        Expect(p.World.Rows.All(x=>!x.R.forceRenderingOff));
        Console.WriteLine($"PASS {count} variant, slot visibility, slicing and cancellation checks.");
    }
}
#endif
