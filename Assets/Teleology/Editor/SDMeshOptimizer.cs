#if UNITY_EDITOR && UNITY_6000_0_OR_NEWER
using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Collections;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Input=Teleology.SDMeshCore.Input;
using Output=Teleology.SDMeshCore.Output;
using V=Teleology.SDMeshCore.V;

namespace Teleology
{
    internal sealed class SDMeshOptimizer
    {
        readonly string folder;
        internal int Refinement;
        internal float LodPixelBudget=.6f;
        internal SDMeshOptimizer(string folder) {this.folder=folder;}
        sealed class Result
        {
            internal Output near,far;
            internal Mesh nearAsset,farAsset;
            internal long saved;
            internal int triangles;
        }
        readonly Dictionary<(Mesh,bool),Mesh> shared=new Dictionary<(Mesh,bool),Mesh>();
        readonly Dictionary<(Mesh,bool,bool),Result> cache=new Dictionary<(Mesh,bool,bool),Result>();

        internal static int Stride(Mesh mesh)
        {
            int stride=0;
            for(int i=0;i<mesh.vertexBufferCount;i++)stride=checked(stride+mesh.GetVertexBufferStride(i));
            return stride;
        }
        internal static long BufferBytes(Mesh mesh)
        {
            long bytes=(long)mesh.vertexCount*Stride(mesh);
            int width=mesh.indexFormat==IndexFormat.UInt32?4:2;
            for(int i=0;i<mesh.subMeshCount;i++)bytes=checked(bytes+(long)mesh.GetIndexCount(i)*width);
            return bytes;
        }
        internal static bool Supported(Mesh m)
        {
            if(!m || m.vertexCount<3 || m.vertexCount>1000000 || m.subMeshCount<1 || m.subMeshCount>256 ||
                m.vertexBufferCount<1 || m.blendShapeCount!=0 || m.HasVertexAttribute(VertexAttribute.BlendWeight) ||
                m.HasVertexAttribute(VertexAttribute.BlendIndices) || !m.HasVertexAttribute(VertexAttribute.Position) ||
                m.GetVertexAttributeDimension(VertexAttribute.Position)!=3 ||
                m.GetVertexAttributeFormat(VertexAttribute.Position)!=VertexAttributeFormat.Float32 ||
                !float.IsFinite(m.bounds.size.sqrMagnitude) || !float.IsFinite(m.bounds.center.sqrMagnitude) ||
                m.bounds.size.sqrMagnitude<=0) return false;
            long count=0,bytes=(long)m.vertexCount*Stride(m);
            for(int i=0;i<m.subMeshCount;i++)
            {
                if(m.GetTopology(i)!=MeshTopology.Triangles || m.GetIndexCount(i)==0 || m.GetIndexCount(i)%3!=0 ||
                    m.GetBaseVertex(i)!=0 || m.GetIndexStart(i)!=count) return false;
                count+=m.GetIndexCount(i);
            }
            return count<=6000000 && bytes<=128L*1024*1024;
        }

        internal static Input Read(Mesh m)
        {
            using(var view=MeshUtility.AcquireReadOnlyMeshData(m))
            {
                var d=view[0];
                var s=new Input{Streams=new byte[m.vertexBufferCount][],Strides=new int[m.vertexBufferCount],
                    Indices=new int[m.subMeshCount][],Wide=d.indexFormat==IndexFormat.UInt32};
                for(int i=0;i<s.Streams.Length;i++)
                {
                    s.Streams[i]=d.GetVertexData<byte>(i).ToArray();
                    s.Strides[i]=m.GetVertexBufferStride(i);
                }
                for(int i=0;i<s.Indices.Length;i++)
                using(var b=new NativeArray<int>((int)m.GetIndexCount(i),Allocator.Temp))
                {
                    d.GetIndices(b,i,true);
                    s.Indices[i]=b.ToArray();
                }
                s.Check();
                if(s.Count!=m.vertexCount) throw new InvalidOperationException("頂点数が一致しません。");
                return s;
            }
        }
        static V[] Values(Mesh m,Input src,VertexAttribute attr,int dim,double scale=1)
        {
            int stream=m.GetVertexAttributeStream(attr),stride=src.Strides[stream],offset=m.GetVertexAttributeOffset(attr);
            var values=new V[src.Count]; byte[] data=src.Streams[stream];
            for(int i=0,j=offset;i<values.Length;i++,j+=stride)
                values[i]=new V(BitConverter.ToSingle(data,j)*scale,BitConverter.ToSingle(data,j+4)*scale,
                    dim>2?BitConverter.ToSingle(data,j+8)*scale:0);
            return values;
        }
        static float Size(Mesh m) {var s=m.bounds.size;return Mathf.Max(s.x,Mathf.Max(s.y,s.z));}
        internal static float LodSize(MeshRenderer r)
        {
            var scale=r.transform.lossyScale;
            return Size(r.GetComponent<MeshFilter>().sharedMesh)*Mathf.Max(scale.x,Mathf.Max(scale.y,scale.z));
        }
        static SDMeshCore.Geometry Geometry(Mesh m,Input src)
        {
            var g=new SDMeshCore.Geometry();
            foreach(var a in m.GetVertexAttributes())
            {
                if(a.format!=VertexAttributeFormat.Float32) return null;
                switch(a.attribute)
                {
                    case VertexAttribute.Position:
                        g.P=Values(m,src,a.attribute,3,1.0/Size(m));break;
                    case VertexAttribute.Normal when a.dimension==3:
                        g.N=Values(m,src,a.attribute,3);break;
                    case VertexAttribute.TexCoord0 when a.dimension==2:
                        g.UV=Values(m,src,a.attribute,2);break;
                    case VertexAttribute.Tangent when a.dimension==4:
                        g.T=Values(m,src,a.attribute,3);
                        int j=m.GetVertexAttributeOffset(a.attribute)+12;
                        g.Hand=new int[src.Count];
                        for(int i=0;i<src.Count;i++,j+=src.Strides[a.stream])
                            g.Hand[i]=BitConverter.ToInt32(src.Streams[a.stream],j);
                        break;
                    default: return null;
                }
            }
            return g;
        }

        static Mesh Make(Mesh source,Input src,Output o,bool subset)
        {
            var m=new Mesh{name=source.name+"_SD"};
            const MeshUpdateFlags flags=MeshUpdateFlags.DontRecalculateBounds;
            try
            {
                m.indexFormat=o.Wide?IndexFormat.UInt32:IndexFormat.UInt16;
                var layout=source.GetVertexAttributes();
                m.SetVertexBufferParams(o.Source.Length,layout);
                if(!layout.SequenceEqual(m.GetVertexAttributes()) || m.vertexBufferCount!=src.Streams.Length)
                    throw new InvalidOperationException("頂点レイアウトが変化しました。");
                foreach(var a in layout)
                    if(m.GetVertexAttributeOffset(a.attribute)!=source.GetVertexAttributeOffset(a.attribute))
                        throw new InvalidOperationException("頂点属性の位置が変化しました。");
                for(int k=0;k<src.Streams.Length;k++)
                {
                    int stride=src.Strides[k];
                    if(m.GetVertexBufferStride(k)!=stride) throw new InvalidOperationException("ストライドが変化しました。");
                    var original=src.Streams[k];
                    byte[] data=null;
                    for(int i=0;i<o.Source.Length;)
                    {
                        int first=i++;
                        while(i<o.Source.Length && o.Source[i]==o.Source[i-1]+1)i++;
                        if(i==o.Source.Length && first==0 && o.Source[0]==0 && i==src.Count)data=original;
                        else
                        {
                            data??=new byte[stride*o.Source.Length];
                            Buffer.BlockCopy(original,o.Source[first]*stride,data,first*stride,(i-first)*stride);
                        }
                    }
                    m.SetVertexBufferData(data,0,0,data.Length,k,flags);
                }
                m.subMeshCount=o.Indices.Length;
                for(int sub=0;sub<o.Indices.Length;sub++) m.SetIndices(o.Indices[sub],MeshTopology.Triangles,sub,false);
                if(subset) m.RecalculateBounds(); else m.bounds=source.bounds;
                for(int sub=0;sub<o.Indices.Length;sub++)
                {
                    var d=m.GetSubMesh(sub);
                    d.bounds=subset?m.bounds:source.GetSubMesh(sub).bounds;
                    int lo=int.MaxValue,hi=-1;
                    foreach(int v in o.Indices[sub]){lo=Math.Min(lo,v);hi=Math.Max(hi,v);}
                    d.firstVertex=lo;
                    d.vertexCount=hi-lo+1;
                    m.SetSubMesh(sub,d,flags);
                }
                var actual=Read(m);
                for(int s=0;s<src.Streams.Length;s++)
                {
                    var data=actual.Streams[s]; int stride=src.Strides[s];
                    for(int j=0;j<o.Source.Length;j++)
                        if(!data.AsSpan(j*stride,stride).SequenceEqual(src.Streams[s].AsSpan(o.Source[j]*stride,stride)))
                            throw new InvalidOperationException("頂点ストリームの検査に失敗しました。");
                }
                for(int s=0;s<o.Indices.Length;s++)
                    if(!actual.Indices[s].SequenceEqual(o.Indices[s])) throw new InvalidOperationException("三角形の検査に失敗しました。");
                return m;
            }
            catch {UnityEngine.Object.DestroyImmediate(m);throw;}
        }

        internal static Mesh Subset(Mesh source,Input data,int[] indices)
        {
            if(data.Indices.Length!=1 || indices==null || indices.Length==0 || indices.Length%3!=0)
                throw new ArgumentException("単一の三角形メッシュと頂点番号が必要です。");
            return Make(source,data,SDMeshCore.Pack(data,new[]{indices},null,true),true);
        }
        internal static string Guard(MeshRenderer r,out MeshFilter filter)
        {
            filter=r?r.GetComponent<MeshFilter>():null;
            if(!filter || !r.enabled || !r.gameObject.activeInHierarchy || r.forceRenderingOff ||
               r.additionalVertexStreams || r.enlightenVertexStream || r.HasPropertyBlock() || r.isPartOfStaticBatch ||
               r.shadowCastingMode==ShadowCastingMode.ShadowsOnly || !Supported(filter.sharedMesh)) return "非表示・特殊頂点・未対応形状";
            for(Transform t=r.transform;t;t=t.parent)
                if(t.CompareTag("EditorOnly") || t.GetComponent<Rigidbody>() || t.GetComponent<Animator>() ||
                    t.GetComponent<Animation>() || t.GetComponent<LODGroup>() || t.GetComponent<Canvas>() ||
                    t.GetComponent<SortingGroup>() || t.GetComponents<MonoBehaviour>().Length>0)
                    return "動的制御・既存 LOD・特殊階層";
            var mats=r.sharedMaterials;
            if(mats.Length!=filter.sharedMesh.subMeshCount || mats.Any(m=>!m || !m.shader || !m.shader.isSupported ||
                m.renderQueue<2000 || m.renderQueue>2500 || m.GetTag("RenderType",false,"")=="Transparent"))
                return "透明・追加パス・未対応の材質";
            if(!(r.localToWorldMatrix.determinant>1e-10f) || !float.IsFinite(r.localToWorldMatrix.determinant))
                return "反転・縮退";
            return null;
        }
        static bool LodSafe(MeshRenderer r,Mesh m)
        {
            if(m.subMeshCount!=1 || m.vertexCount>160000 || m.GetIndexCount(0)>960000 ||
               r.sharedMaterial.GetTag("RenderType",false,"")!="Opaque" ||
               !SDAutoPlan.NoBake(r) ||
               r.lightProbeUsage==LightProbeUsage.CustomProvided || r.lightProbeUsage==LightProbeUsage.UseProxyVolume ||
               r.transform.childCount!=0 || r.GetComponents<Renderer>().Length!=1 ||
               r.GetComponentInParent<LODGroup>()) return false;
            var v=r.transform.lossyScale;
            float min=Mathf.Min(v.x,Mathf.Min(v.y,v.z)),max=Mathf.Max(v.x,Mathf.Max(v.y,v.z));
            return min>0 && max<=min*1.1f;
        }

        bool Plan(MeshRenderer r,bool allowLod,bool shaderSafe,out MeshFilter f,out Result plan,out string reason,out Input input)
        {
            input=null;
            plan=null;
            reason=Guard(r,out f); if(reason!=null) return false;
            var m=f.sharedMesh;
            if(!shaderSafe && (m.vertexCount>65535 || m.indexFormat!=IndexFormat.UInt32))
            {reason="頂点番号に依存する可能性があり、番号保持のまま縮小不可";return false;}
            bool lod=shaderSafe && allowLod && LodSafe(r,m);
            var key=(m,shaderSafe,lod);
            if(!cache.TryGetValue(key,out plan))
            {
                var s=input=Read(m);
                var near=SDMeshCore.Exact(s,shaderSafe,Refinement);
                var far=lod?SDMeshCore.Simplify(s,Geometry(m,s)):null;
                plan=new Result{near=near,far=far,saved=near!=null?s.Bytes-near.Bytes(s):0,triangles=s.IndexCount/3};
                if(!string.IsNullOrEmpty(folder))
                {
                    if(cache.Count>=4) cache.Clear();
                    cache[key]=plan;
                }
            }
            if(plan.near==null && plan.far==null)
            {
                reason=lod?"頂点・簡略化の採用条件を満たさず維持":"同一頂点・番号幅・フェッチの改善なし";
                return false;
            }
            reason=plan.near==null?"近景は原形":$"同一属性のまま {m.vertexCount}→{plan.near.Source.Length} 頂点、バッファ {plan.saved:N0} B 減";
            if(plan.near!=null && plan.near.FetchAfter<plan.near.FetchBefore)
                reason+=$"、推定ライン読込 {plan.near.FetchBefore:N0}→{plan.near.FetchAfter:N0}";
            if(plan.near!=null && plan.near.WinningRound>0)
                reason+=$"、頂点配置の局所探索 {plan.near.WinningRound} 回目";
            if(plan.far!=null)
                reason+=$"、遠景 {plan.triangles:N0}→{plan.far.IndexCount/3:N0} 面（画面高 {Height(plan):P2} 未満、法線重み {plan.far.NormalWeight:g}）";
            return true;
        }
        float Height(Result p)
        {
            float budget=float.IsFinite(LodPixelBudget)?Mathf.Clamp(LodPixelBudget,.1f,2f):.6f;
            return Mathf.Min(.25f,(float)(budget/(2160*1.25*p.far.MaxMove)));
        }
        internal bool CanApply(MeshRenderer r,bool allowLod,bool shaderSafe,out string reason,out bool hasLod)
        {
            bool ok=Plan(r,allowLod,shaderSafe,out _,out var plan,out reason,out _);
            hasLod=ok && plan.far!=null;
            return ok;
        }

        internal float PlannedHeight(MeshRenderer r)
        {
            return Plan(r,true,true,out _,out var result,out _,out _) && result.far!=null ? Height(result) : 0;
        }
        internal static Mesh Store(Mesh source,Mesh m,string folder,string label)
        {
            string path=AssetDatabase.GenerateUniqueAssetPath(folder+"/"+label+".asset");
            m.name=System.IO.Path.GetFileNameWithoutExtension(path);
            AssetDatabase.CreateAsset(m,path);
            if(!AssetDatabase.Contains(m)) throw new InvalidOperationException("メッシュを保存できません。");
            MatchReadability(source,m);
            return m;
        }
        static void MatchReadability(Mesh source,Mesh m)
        {
            if(!source.isReadable)
            {
                using var so=new SerializedObject(m);
                var field=so.FindProperty("m_IsReadable");
                var save=typeof(AssetDatabase).GetMethod("SaveAssetIfDirty",new[]{typeof(UnityEngine.Object)});
                const string problem="メッシュの読み出し設定を保存できません。";
                if(field==null || field.propertyType!=SerializedPropertyType.Boolean || save==null)
                    throw new InvalidOperationException(problem);
                field.boolValue=false;
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(m);
                save.Invoke(null,new object[]{m});
                so.Update();
                if(so.FindProperty("m_IsReadable")?.boolValue!=false)
                    throw new InvalidOperationException(problem);
            }
        }
        internal bool TryApply(MeshRenderer r,bool allowLod,bool shaderSafe,out string reason)
        {
            if(!allowLod && r && r.TryGetComponent<MeshFilter>(out var filter) && filter.sharedMesh &&
               shared.TryGetValue((filter.sharedMesh,shaderSafe),out var copy) && copy)
            {
                reason=Guard(r,out _);
                if(reason!=null)return false;
                filter.sharedMesh=copy;Builder.Record(filter);
                reason="検査済みの厳密メッシュを再共有";
                return true;
            }
            if(!Plan(r,allowLod,shaderSafe,out var f,out var plan,out reason,out var input)) return false;
            if(string.IsNullOrEmpty(folder)|| !AssetDatabase.IsValidFolder(folder)) throw new InvalidOperationException("生成先がありません。");
            var source=f.sharedMesh;
            if((plan.near!=null && !plan.nearAsset) || (plan.far!=null && !plan.farAsset))
            {
                var s=input??Read(source);
                if(plan.near!=null && !plan.nearAsset) plan.nearAsset=Store(source,Make(source,s,plan.near,false),folder,"SD_Exact");
                if(plan.far!=null && !plan.farAsset) plan.farAsset=Store(source,Make(source,s,plan.far,false),folder,"SD_Far");
            }
            if(plan.nearAsset)
            {
                if(!allowLod)shared[(source,shaderSafe)]=plan.nearAsset;
                f.sharedMesh=plan.nearAsset;Builder.Record(f);
            }
            if(plan.farAsset)
            {
                var child=new GameObject("Teleology | Far"){layer=r.gameObject.layer};
                child.transform.SetParent(r.transform,false);
                var other=child.AddComponent<MeshFilter>();other.sharedMesh=plan.farAsset;
                var far=child.AddComponent<MeshRenderer>();
                EditorUtility.CopySerialized(r,far);
                far.sharedMaterials=r.sharedMaterials;
                var group=r.gameObject.AddComponent<LODGroup>();
                group.fadeMode=LODFadeMode.None;
                group.SetLODs(new[]{new LOD(Height(plan),new Renderer[]{r}),new LOD(0,new Renderer[]{far})});
                group.localReferencePoint=source.bounds.center;
                group.size=Size(source);
                Builder.Record(other);Builder.Record(far);Builder.Record(group);
            }
            return true;
        }
        internal bool TryLod(MeshRenderer r,out MeshRenderer far)
        {
            far=null;
            var group=r?r.GetComponent<LODGroup>():null;
            if(!group) return false;
            var levels=group.GetLODs();
            if(levels.Length!=2 || levels[0].renderers.Length!=1 || levels[0].renderers[0]!=r || levels[1].renderers.Length!=1)
                return false;
            far=levels[1].renderers[0] as MeshRenderer;
            return far && far.transform.parent==r.transform && far.name=="Teleology | Far";
        }
        internal float LodScreenHeight(MeshRenderer r) => TryLod(r,out _)?r.GetComponent<LODGroup>().GetLODs()[0].screenRelativeTransitionHeight:0;
    }
}
#endif
