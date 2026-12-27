#if UNITY_EDITOR && UNITY_6000_0_OR_NEWER
using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Collections;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using V=Teleology.SDOccMath.V;
using Panel=Teleology.SDOccMath.Panel;

namespace Teleology
{
    internal static class SDOccPanels
    {
        internal static V D(Vector3 a)=>new V(a.x,a.y,a.z);
        internal static Vector3 F(V a)=>new Vector3((float)a.X,(float)a.Y,(float)a.Z);
        internal static IEnumerable<Renderer> LodMembers(Scene s) => s.GetRootGameObjects()
            .SelectMany(g=>g.GetComponentsInChildren<LODGroup>(true))
            .SelectMany(g=>g.GetLODs()).SelectMany(l=>l.renderers).Where(r=>r);
        internal static HashSet<Renderer> Lods(Scene s) => new HashSet<Renderer>(LodMembers(s));
        internal static bool SafeMaterial(Material m)
        {
            if(!m || !m.shader || !m.shader.isSupported || ShaderUtil.ShaderHasError(m.shader) ||
                m.renderQueue!=2000 || m.GetTag("RenderType",false,"")!="Opaque" ||
                !ShaderCatalog.IsBuiltIn(AssetDatabase.GetAssetPath(m.shader))) return false;
            if(m.shader.name=="Unlit/Color" || m.shader.name=="Unlit/Texture") return m.GetShaderPassEnabled("Always");
            return (m.shader.name=="Standard" || m.shader.name=="Standard (Specular setup)") &&
                m.HasProperty("_Mode") && m.GetFloat("_Mode")==0 && m.GetFloat("_ZWrite")==1 &&
                m.GetFloat("_DstBlend")==0 && m.GetFloat("_SrcBlend")==1 &&
                !m.IsKeywordEnabled("_ALPHATEST_ON") && !m.IsKeywordEnabled("_ALPHABLEND_ON") &&
                !m.IsKeywordEnabled("_ALPHAPREMULTIPLY_ON") && m.GetShaderPassEnabled("FORWARD") &&
                m.GetShaderPassEnabled("ForwardBase") && m.GetShaderPassEnabled("DEFERRED");
        }
        internal static bool IsCube(Mesh mesh) => mesh && mesh==Resources.GetBuiltinResource<Mesh>("Cube.fbx") &&
            mesh.vertexCount==24 && mesh.subMeshCount==1 && mesh.GetIndexCount(0)==36 &&
            mesh.GetTopology(0)==MeshTopology.Triangles;
        internal static bool Encloses(MeshRenderer r,Bounds local)
        {
            var box=r.bounds;
            var m=r.localToWorldMatrix;
            var h=local.extents;
            if(!(h.x>=0 && h.y>=0 && h.z>=0 && float.IsFinite(box.size.sqrMagnitude))) return false;
            box.Expand(.002f);
            for(int i=0;i<8;i++)
            {
                var corner=new Vector3((i&1)==0?-h.x:h.x,(i&2)==0?-h.y:h.y,(i&4)==0?-h.z:h.z);
                if(!box.Contains(m.MultiplyPoint3x4(local.center+corner))) return false;
            }
            return true;
        }
        internal static bool Eligible(MeshRenderer r,bool explicitCube,HashSet<Renderer> lods,out Mesh mesh,out Material[] materials)
        {
            mesh=null;materials=null;
            if(!r || !r.enabled || !r.gameObject.activeInHierarchy || r.forceRenderingOff)return false;
            bool marked=(GameObjectUtility.GetStaticEditorFlags(r.gameObject)&StaticEditorFlags.OccluderStatic)!=0;
            if(!marked && !explicitCube)return false;
            if(r.HasPropertyBlock() ||
                r.isPartOfStaticBatch || r.additionalVertexStreams || r.enlightenVertexStream ||
                r.shadowCastingMode==ShadowCastingMode.ShadowsOnly ||
                lods.Contains(r) || !(r.localToWorldMatrix.determinant>1e-8f)) return false;
            var filter=r.GetComponent<MeshFilter>();
            mesh=filter?filter.sharedMesh:null;
            if(!mesh || mesh.blendShapeCount!=0 || mesh.vertexCount>500000 || mesh.vertexCount<3 || mesh.subMeshCount==0 ||
                mesh.subMeshCount>128 ||
                !mesh.HasVertexAttribute(VertexAttribute.Position) ||
                mesh.GetVertexAttributeDimension(VertexAttribute.Position)!=3) return false;
            if(!marked && !IsCube(mesh))return false;
            materials=r.sharedMaterials;
            if(mesh.subMeshCount!=materials.Length)return false;
            for(var t=r.transform;t;t=t.parent)
            {
                if(t.CompareTag("EditorOnly") || t.GetComponent<Behaviour>() || t.GetComponent<Rigidbody>() ||
                    t.GetComponent<Joint>() || t.GetComponents<MonoBehaviour>().Length!=0) return false;
            }
            return true;
        }
        internal static WallData[] Read(MeshRenderer r,HashSet<Renderer> lods,bool explicitCube=false)
        {
            if(!Eligible(r,explicitCube,lods,out Mesh mesh,out var mats)) return Array.Empty<WallData>();
            bool[] use=new bool[mats.Length];
            long indices=0;
            for(int i=0;i<mats.Length;i++)
            {
                use[i]=mesh.GetTopology(i)==MeshTopology.Triangles && SafeMaterial(mats[i]);
                if(use[i]) indices+=mesh.GetIndexCount(i);
            }
            if(indices<3 || indices>900000) return Array.Empty<WallData>();
            var dst=new List<Panel>();
            var m=r.localToWorldMatrix;
            // An undersized custom renderer bound can hide an apparently
            // solid wall via camera culling before the mesh ever draws.
            Bounds bounds=r.bounds;
            if(!D(bounds.center).Valid || !D(bounds.extents).Valid) return Array.Empty<WallData>();
            bounds.Expand(.002f);
            V ox=D(m.GetColumn(0)),oy=D(m.GetColumn(1)),oz=D(m.GetColumn(2)),bias=D(m.GetColumn(3));
            if(!ox.Valid || !oy.Valid || !oz.Valid || !bias.Valid) return Array.Empty<WallData>();
            using(var view=MeshUtility.AcquireReadOnlyMeshData(mesh))
            using(var v=new NativeArray<Vector3>(mesh.vertexCount,Allocator.Temp))
            {
                var src=view[0]; src.GetVertices(v);
                var vertices=new V[v.Length];
                for(int i=0;i<v.Length;i++)
                {
                    Vector3 p=v[i];
                    V x=ox*p.x,y=oy*p.y,z=oz*p.z,point=x+y+z;
                    if(!x.Valid || !y.Valid || !z.Valid || !point.Valid ||
                        !bounds.Contains(F(point+bias))) return Array.Empty<WallData>();
                    vertices[i]=point+bias;
                }
                for(int k=0;k<mats.Length;k++) if(use[k])
                using(var ix=new NativeArray<int>((int)mesh.GetIndexCount(k),Allocator.Temp))
                {
                    src.GetIndices(ix,k,true);
                    var edges=new Dictionary<(int,int),(int opposite,int slot)>();
                    for(int i=0;i+2<ix.Length;i+=3)
                    {
                        int a=ix[i],b=ix[i+1],c=ix[i+2];
                        if((uint)a>=(uint)vertices.Length || (uint)b>=(uint)vertices.Length || (uint)c>=(uint)vertices.Length)
                            return Array.Empty<WallData>();
                        SDOccMath.Append(vertices,a,b,c,edges,dst);
                    }
                }
            }
            return dst.OrderByDescending(x=>x.HalfU*x.HalfV).Take(128)
                .Select(x=>WallData.Surface(x,r.gameObject.layer)).ToArray();
        }
        internal static IEnumerable<WallData> All(Scene scene,HashSet<Renderer> lods,GameObject exclude=null)
        {
            foreach(var root in scene.GetRootGameObjects())
                foreach(var r in root.GetComponentsInChildren<MeshRenderer>(false))
                {
                    if(exclude && (r.transform.IsChildOf(exclude.transform) || exclude.transform.IsChildOf(r.transform))) continue;
                    WallData[] panels;
                    try {panels=Read(r,lods);}
                    catch(InvalidOperationException) {continue;}
                    catch(ArgumentException) {continue;}
                    catch(UnityException) {continue;}
                    foreach(var panel in panels) yield return panel;
                }
        }
    }
}
#endif
