#if UNITY_EDITOR && UNITY_6000_0_OR_NEWER
using System;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Teleology
{
    internal static class ParticleMesh
    {
        static bool Unit(float x) => float.IsFinite(x) && x>=-1e-6f && x<=1.000001f;
        static bool Finite(Vector3 v) => float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z);

        static int CheckShape(Mesh mesh)
        {
            if(!mesh) throw new InvalidOperationException("粒子メッシュがありません。");
            int n=mesh.vertexCount/4;
            if(n==0 || mesh.vertexCount%4!=0 || n>int.MaxValue/6 ||
               mesh.blendShapeCount!=0 || mesh.subMeshCount!=1 ||
               mesh.GetTopology(0)!=MeshTopology.Triangles || mesh.GetBaseVertex(0)!=0 ||
               mesh.GetIndexStart(0)!=0 || mesh.GetIndexCount(0)!=6*n ||
               mesh.vertexAttributeCount!=1 || !mesh.HasVertexAttribute(VertexAttribute.Position) ||
               mesh.GetVertexAttributeStream(VertexAttribute.Position)!=0 ||
               mesh.GetVertexAttributeFormat(VertexAttribute.Position)!=VertexAttributeFormat.Float32 ||
               mesh.GetVertexAttributeDimension(VertexAttribute.Position)!=3 ||
               mesh.GetVertexBufferStride(0)!=12)
                throw new InvalidOperationException(mesh.name+" は公式 Simple Particle Mesh Generator の形式と異なります。");
            Bounds b=mesh.bounds;
            if(!Finite(b.center) || !Finite(b.extents) || b.extents.x<0 || b.extents.y<0 || b.extents.z<0)
                throw new InvalidOperationException(mesh.name+" の描画境界が不正です。");
            return n;
        }

        internal static Vector3[] Read(Mesh source)
        {
            int n=CheckShape(source);
            using(var view=MeshUtility.AcquireReadOnlyMeshData(source))
            {
                var data=view[0];
                var vertices=data.GetVertexData<Vector3>(0);
                bool wide=data.indexFormat==IndexFormat.UInt32;
                var u16=wide ? default : data.GetIndexData<ushort>();
                var u32=wide ? data.GetIndexData<uint>() : default;
                if(vertices.Length!=4*n || (wide ? u32.Length : u16.Length)!=6*n)
                    throw new InvalidOperationException(source.name+" の粒子バッファの長さが不正です。");
                uint Index(int k) => wide ? u32[k] : u16[k];
                var seeds=new Vector3[n];
                for(int i=0;i<n;i++)
                {
                    int v=4*i,t=6*i;
                    var p=vertices[v];
                    // Vector3.operator== accepts nearly equal vectors. Distinct
                    // seeds, even very close ones, can shift the animation.
                    if(!Unit(p.x) || !Unit(p.y) || !Unit(p.z) ||
                       !p.Equals(vertices[v+1]) || !p.Equals(vertices[v+2]) || !p.Equals(vertices[v+3]))
                        throw new InvalidOperationException($"{source.name} の粒子 {i} の頂点データが不正です。");
                    if(Index(t)!=v || Index(t+1)!=v+1 || Index(t+2)!=v+2 ||
                       Index(t+3)!=v+2 || Index(t+4)!=v+1 || Index(t+5)!=v+3)
                        throw new InvalidOperationException($"{source.name} の粒子 {i} の三角形の順序が不正です。");
                    seeds[i]=p;
                }
                return seeds;
            }
        }

        internal static Mesh Build(Mesh source,Vector3[] seeds,bool stable=false)
        {
            int n=CheckShape(source);
            if(seeds==null || seeds.Length!=n) throw new InvalidOperationException("粒子の数が変化しました。");
            var ids=new int[n];
            for(int i=0;i<n;i++) ids[i]=i;
            var mesh=new Mesh();
            try
            {
                mesh.name=source.name+"_Points";
                mesh.indexFormat=n>65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
                mesh.vertices=seeds;
                if(stable)
                {
                    var keys=new Color32[n];
                    for(int i=0;i<n;i++)
                        keys[i]=new Color32((byte)(i&255),(byte)((i>>8)&255),(byte)((i>>16)&255),(byte)(i>>24));
                    mesh.colors32=keys;
                }
                mesh.SetIndices(ids,MeshTopology.Points,0,false);
                // Particles are tiled around the current camera in the shader.
                // A bound calculated from seed positions would hide them.
                mesh.bounds=source.bounds;
                return mesh;
            }
            catch
            {
                UnityEngine.Object.DestroyImmediate(mesh);
                throw;
            }
        }
    }
}
#endif
