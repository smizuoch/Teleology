#if UNITY_EDITOR && UNITY_6000_0_OR_NEWER
using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Unity.Collections;
using V=Teleology.SDMeshCore.V;

namespace Teleology
{
    internal static class SDArchitecture
    {
        static bool Eligible(MeshRenderer r)
        {
            if(!r || !r.enabled || !r.gameObject.activeInHierarchy || r.forceRenderingOff ||
                r.gameObject.layer!=0 || r.isPartOfStaticBatch || r.HasPropertyBlock() || r.additionalVertexStreams ||
                r.sharedMaterials.Length!=1 || r.sortingLayerID!=0 || r.sortingOrder!=0 ||
                r.GetComponent<Camera>() || r.GetComponentInParent<LODGroup>() ||
                !(r.localToWorldMatrix.determinant>1e-10f) || !float.IsFinite(r.bounds.size.sqrMagnitude) ||
                r.bounds.size.sqrMagnitude<64) return false;
            var m=r.sharedMaterial;
            if(!m || !m.shader || !m.shader.isSupported || !SDAutoPlan.Unlit(r)) return false;
            for(var t=r.transform;t;t=t.parent)
                if(t.CompareTag("EditorOnly") || t.GetComponent<Behaviour>() || t.GetComponent<Rigidbody>() || t.GetComponent<Joint>()) return false;
            return true;
        }
        internal static SDMeshPartition.Result[] Options(MeshRenderer r,Func<Bounds,ulong> visible,double submission,double vertex)
            => Evaluate(r,visible,0,submission,vertex,out _);

        static SDMeshPartition.Result[] Evaluate(MeshRenderer r,Func<Bounds,ulong> visible,
            int code,double submission,double vertex,out Mesh mesh)
        {
            var none=Array.Empty<SDMeshPartition.Result>();
            mesh=null;
            if(visible==null || !Eligible(r)) return none;
            var mf=r.GetComponent<MeshFilter>();mesh=mf?mf.sharedMesh:null;
            if(!SDMeshOptimizer.Supported(mesh) || mesh.subMeshCount!=1 || mesh.GetIndexCount(0)<12288 ||
               mesh.GetIndexCount(0)>2400000 || mesh.vertexCount>500000) return none;
            var world=r.localToWorldMatrix;
            ulong Sample(V lo,V hi)
            {
                Vector3 a=new Vector3((float)lo.x,(float)lo.y,(float)lo.z),b=new Vector3((float)hi.x,(float)hi.y,(float)hi.z);
                var box=new Bounds(world.MultiplyPoint3x4(a),Vector3.zero);
                for(int i=1;i<8;i++)
                    box.Encapsulate(world.MultiplyPoint3x4(new Vector3((i&1)==0?a.x:b.x,(i&2)==0?a.y:b.y,(i&4)==0?a.z:b.z)));
                box.Expand(.01f);
                return visible(box);
            }
            V[] pts;int[] idx;
            using(var data=MeshUtility.AcquireReadOnlyMeshData(mesh))
            using(var x=new NativeArray<Vector3>(mesh.vertexCount,Allocator.Temp))
            using(var indices=new NativeArray<int>((int)mesh.GetIndexCount(0),Allocator.Temp))
            {
                data[0].GetVertices(x); data[0].GetIndices(indices,0,true);
                pts=new V[x.Length];
                for(int i=0;i<x.Length;i++){var p=x[i];pts[i]=new V(p.x,p.y,p.z);}
                idx=indices.ToArray();
            }
            int stride=SDMeshOptimizer.Stride(mesh);ulong mask=visible(r.bounds);
            if(code==0)return SDMeshPartition.Options(pts,idx,mask,Sample,stride,submission,vertex);
            var selected=SDMeshPartition.Replay(pts,idx,mask,Sample,stride,submission,vertex,code);
            return selected==null ? none : new[]{selected};
        }

        internal static MeshRenderer[] TrySplit(MeshRenderer r,string folder,Func<Bounds,ulong> visible,
            int code,double submission,double vertex,out string reason)
        {
            reason="分割対象外または検証視点で十分な分割効果なし";
            if(code<1 || code>9)return null;
            var choice=Evaluate(r,visible,code,submission,vertex,out var mesh).FirstOrDefault();
            if(choice==null)return null;
            if(string.IsNullOrEmpty(folder) || !AssetDatabase.IsValidFolder(folder))
                throw new InvalidOperationException("建築分割メッシュの保存先がありません。");
            var result=new MeshRenderer[choice.Parts.Length];
            var source=SDMeshOptimizer.Read(mesh);
            long written=0;
            for(int i=0;i<result.Length;i++)
            {
                var sub=SDMeshOptimizer.Subset(mesh,source,choice.Parts[i]);
                written+=SDMeshOptimizer.BufferBytes(sub);
                SDMeshOptimizer.Store(mesh,sub,folder,"SD_Building");
                var go=new GameObject("Teleology | Section "+(i+1)){layer=r.gameObject.layer};
                go.transform.SetParent(r.transform,false);
                go.AddComponent<MeshFilter>().sharedMesh=sub;
                var renderer=go.AddComponent<MeshRenderer>();
                EditorUtility.CopySerialized(r,renderer);
                renderer.sharedMaterial=r.sharedMaterial;
                renderer.enabled=true;
                result[i]=renderer;
            }
            if(written!=choice.Bytes)
                throw new InvalidOperationException("分割メッシュの頂点・インデックス容量が推定値と一致しません。");
            if(result.Sum(t=>(long)t.GetComponent<MeshFilter>().sharedMesh.GetIndexCount(0))!=mesh.GetIndexCount(0))
                throw new InvalidOperationException("建築分割で三角形数が変化しました。");
            r.enabled=false;
            Builder.Record(r);
            reason=$"大型メッシュを {result.Length} 分割、候補 {choice.Code}、{written:N0} B、推定コスト低下 {choice.TrainGain:P1}、検証 {choice.ValidationGain:P1}（実測時間ではありません）";
            return result;
        }
    }
}
#endif
