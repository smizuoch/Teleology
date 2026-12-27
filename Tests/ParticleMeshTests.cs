// .NET 8 test of the production ParticleMesh.cs logic with a CPU-only Mesh API.
// Compile both files outside Unity using C# 10+ and define PARTICLE_MESH_TEST,
// UNITY_EDITOR and UNITY_6000_0_OR_NEWER. The optional first argument is
// red.sim.particlevolumes/Meshes/Dust_10000.asset (official version 1.1.0).
#if PARTICLE_MESH_TEST
using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Teleology;
using UnityEngine;
using UnityEngine.Rendering;

namespace UnityEngine.Rendering
{
    enum IndexFormat { UInt16, UInt32 }
    enum VertexAttribute { Position }
    enum VertexAttributeFormat { Float32, Float16 }
}
namespace UnityEngine
{
    readonly record struct Color32(byte r,byte g,byte b,byte a);
    readonly record struct Vector3(float x,float y,float z);
    readonly record struct Bounds(Vector3 center,Vector3 extents);
    enum MeshTopology { Triangles, Points }
    class Object
    {
        public static void DestroyImmediate(Mesh m) {}
    }
    class Mesh
    {
        internal string name="Seeds";
        public static implicit operator bool(Mesh mesh)=>mesh!=null;
        internal int blendShapeCount,vertexAttributeCount=1,subMeshCount=1,stream,stride=12,dimension=3;
        internal uint start,offset;
        internal Vector3[] vertices;
        internal Color32[] colors32;
        internal Array indices;
        internal int vertexCount=>vertices.Length;
        internal MeshTopology topology;
        internal IndexFormat indexFormat;
        internal VertexAttributeFormat type;
        internal Bounds bounds=new Bounds(new Vector3(0,0,0),new Vector3(5000,5000,5000));
        internal MeshTopology GetTopology(int s)=>topology;
        internal uint GetIndexStart(int s)=>start;
        internal uint GetBaseVertex(int s)=>offset;
        internal uint GetIndexCount(int s)=>(uint)indices.Length;
        internal bool HasVertexAttribute(VertexAttribute a)=>true;
        internal int GetVertexAttributeStream(VertexAttribute a)=>stream;
        internal int GetVertexAttributeDimension(VertexAttribute a)=>dimension;
        internal VertexAttributeFormat GetVertexAttributeFormat(VertexAttribute a)=>type;
        internal int GetVertexBufferStride(int i)=>stride;
        internal T[] GetVertexData<T>(int i)=>(T[])(Array)vertices;
        internal T[] GetIndexData<T>()=>(T[])indices;
        internal void SetIndices(int[] ids,MeshTopology t,int submesh,bool calculateBounds)
        {
            if(submesh!=0 || calculateBounds) throw new Exception("unexpected automatic bounds");
            indices=ids; topology=t;
        }
    }
}
namespace UnityEditor
{
    sealed class MeshUtility:IDisposable
    {
        static internal int outstanding;
        Mesh source;
        internal static MeshUtility AcquireReadOnlyMeshData(Mesh m)
        {
            outstanding++; return new MeshUtility{source=m};
        }
        internal Mesh this[int i]=>i==0 ? source : throw new IndexOutOfRangeException();
        public void Dispose()=>outstanding--;
    }
}
static class ParticleMeshTests
{
    static int bad,good;
    static void Check(bool ok) { if(!ok) throw new Exception("Assertion failed"); }
    static Mesh Source(int n)
    {
        var verts=new Vector3[4*n];
        var ids=new uint[6*n];
        var order=new int[]{0,1,2,2,1,3};
        for(int k=0;k<n;k++)
        {
            var p=new Vector3(k/(float)n,k%2,1-k/(float)n);
            for(int i=0;i<4;i++) verts[4*k+i]=p;
            for(int i=0;i<6;i++) ids[6*k+i]=(uint)(4*k+order[i]);
        }
        return new Mesh{vertices=verts,indexFormat=n>16383 ? IndexFormat.UInt32 : IndexFormat.UInt16,
            indices=n>16383 ? ids : ids.Select(x=>(ushort)x).ToArray()};
    }
    static void Verify(Mesh m)
    {
        var seeds=ParticleMesh.Read(m);
        var points=ParticleMesh.Build(m,seeds);
        Check(seeds.Length==m.vertexCount/4 && points.vertexCount==seeds.Length);
        Check(m.topology==MeshTopology.Triangles && points.topology==MeshTopology.Points);
        Check(points.bounds==m.bounds && points.indexFormat==(seeds.Length>65535 ? IndexFormat.UInt32 : IndexFormat.UInt16));
        var ids=(int[])points.indices;
        Check(ids.Length==seeds.Length);
        for(int k=0;k<seeds.Length;k++)
            Check(ids[k]==k && points.vertices[k].Equals(m.vertices[4*k]));
        Check(UnityEditor.MeshUtility.outstanding==0);
        var stable=ParticleMesh.Build(m,seeds,true);
        Check(points.colors32==null && stable.colors32.Length==seeds.Length);
        stable.vertices=(Vector3[])stable.vertices.Clone();
        Array.Reverse(stable.vertices);
        Array.Reverse(stable.colors32);
        for(int k=0;k<seeds.Length;k++)
        {
            var c=stable.colors32[k];
            int id=c.r | c.g<<8 | c.b<<16 | c.a<<24;
            Check(id==seeds.Length-1-k && stable.vertices[k].Equals(seeds[id]));
        }
        good++;
    }
    static void Reject(Action<Mesh> damage,int n=2)
    {
        Mesh m=Source(n);
        damage(m);
        try { ParticleMesh.Read(m); }
        catch(InvalidOperationException) { Check(UnityEditor.MeshUtility.outstanding==0); bad++; return; }
        throw new Exception("Invalid input accepted");
    }
    static void ReadOfficial(string path)
    {
        var lines=File.ReadAllLines(path);
        byte[] Decode(string token)=>Convert.FromHexString(lines.Single(x=>x.TrimStart().StartsWith(token)).Split(':')[1].Trim());
        var data=Decode("_typelessdata:");
        var ids=Decode("m_IndexBuffer:");
        Check(BitConverter.IsLittleEndian && data.Length==480000 && ids.Length==120000);
        Check(lines.Any(x=>x.Trim()=="m_IndexFormat: 0") && lines.Any(x=>x.Trim()=="m_VertexCount: 40000"));
        var m=new Mesh{vertices=MemoryMarshal.Cast<byte,Vector3>(data).ToArray(),
            indices=MemoryMarshal.Cast<byte,ushort>(ids).ToArray()};
        Verify(m);
        Console.WriteLine("PASS Dust_10000.asset   40,000 positions + 60,000 16-bit indices -> 10,000 ordered point seeds");
    }
    static void Main(string[] args)
    {
        foreach(int n in new[]{1,2,16383,16384,65535,65536,100000}) Verify(Source(n));
        var tolerant=Source(1);
        Array.Fill(tolerant.vertices,new Vector3(-.0000002f,1.0000002f,.5f));
        tolerant.bounds=new Bounds(new Vector3(3,7,4),new Vector3(300,50,100));
        Verify(tolerant);
        Reject(m=>{},0);
        Reject(m=>m.vertices=new Vector3[5]);
        Reject(m=>m.indices=new ushort[11]);
        Reject(m=>m.blendShapeCount++);
        Reject(m=>m.subMeshCount++);
        Reject(m=>m.vertexAttributeCount++);
        Reject(m=>m.dimension--);
        Reject(m=>m.stream++);
        Reject(m=>m.stride=16);
        Reject(m=>m.type=VertexAttributeFormat.Float16);
        Reject(m=>m.topology=MeshTopology.Points);
        Reject(m=>m.start++);
        Reject(m=>m.offset++);
        Reject(m=>m.bounds=new Bounds(default,new Vector3(-1,1,1)));
        Reject(m=>m.bounds=new Bounds(new Vector3(0,float.PositiveInfinity,0),default));
        foreach(float x in new[]{float.NaN,float.NegativeInfinity,float.PositiveInfinity,-.001f,1.0001f})
            Reject(m=>Array.Fill(m.vertices,new Vector3(.4f,.5f,x)));
        for(int i=0;i<4;i++) Reject(m=>m.vertices[i]=new Vector3(.0000001f,0,1));
        for(int i=0;i<6;i++) Reject(m=>((ushort[])m.indices)[i+6]++);
        Reject(m=>((uint[])m.indices)[^1]=uint.MaxValue,17000);
        Console.WriteLine($"PASS {good} synthetic conversions, {bad} rejected inputs, no outstanding snapshots");
        if(args.Length>0) ReadOfficial(args[0]);
    }
}
#endif
