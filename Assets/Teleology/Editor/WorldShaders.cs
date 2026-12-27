#if UNITY_EDITOR && UNITY_6000_0_OR_NEWER
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object=UnityEngine.Object;

namespace Teleology
{
    internal sealed class WorldShaders
    {
        internal sealed class Options
        {
            internal bool Native=true, Custom=true, Alpha=false, Particles=true, Static=false;
            internal int Minimum=3;
            internal bool Explore;
            internal WallData Wall;
            internal Material Exclude;
        }
        internal enum Route { Keep, Instance, Alpha, Particle, Warning }
        internal sealed class Slot
        {
            public string Path,Kind,Reason,Family,ShaderName,Asset,SourceKey,SourceFile;
            public Material Material;
            public Renderer R;
            public Mesh Mesh;
            public int Index;
            public Route Mode;
            public Object Owner;
            public bool Change => Mode!=Route.Keep && Mode!=Route.Warning;
            public string Line => Path+"   "+Kind+"   "+(Material ? Material.name : "—")+"   "+ShaderName+"   "+Reason;
        }
        internal readonly List<Slot> Rows=new List<Slot>();
        readonly HashSet<Object> referenced=new HashSet<Object>();
        readonly Dictionary<Transform,bool> parents=new Dictionary<Transform,bool>();
        readonly Dictionary<Shader,(string name,string family,bool usable)> shaders=new Dictionary<Shader,(string,string,bool)>();
        readonly AssetKeys keys=new AssetKeys();
        readonly Dictionary<Material,string> geometry=new Dictionary<Material,string>();
        readonly Dictionary<Material,string> guards=new Dictionary<Material,string>();
        internal int MissingScripts;
        internal int Changes => Rows.Count(x=>x.Change);
        internal string Summary()
        {
            var s=new StringBuilder();
            s.AppendLine($"参照 {Rows.Count:N0} 件    シェーダー {Rows.Where(x=>x.Material && x.Material.shader).Select(x=>x.Material.shader).Distinct().Count():N0} 種類");
            s.AppendLine($"元のシェーダーで Instancing {Rows.Count(x=>x.Mode==Route.Instance)}    透明・Cutout 変換 {Rows.Count(x=>x.Mode==Route.Alpha)}    粒子 {Rows.Count(x=>x.Mode==Route.Particle)}");
            s.AppendLine($"そのまま {Rows.Count(x=>x.Mode==Route.Keep)}    要確認 {Rows.Count(x=>x.Mode==Route.Warning)}    Missing Script {MissingScripts}");
            return s.ToString();
        }
        internal string Report()
        {
            var s=new StringBuilder(Summary());
            s.AppendLine("件数は描画スロット単位。実際のバッチ数・速度は Frame Debugger と実機で確認してください。");
            foreach(var g in Rows.GroupBy(r=>r.Family).OrderBy(g=>g.Key,StringComparer.Ordinal))
                s.AppendLine(g.Key+"    "+g.Count()+" 件   変更 "+g.Count(x=>x.Change));
            s.AppendLine("\n標準 22 種の使用数    （導入状況やビルド後の収録状況とは異なります）");
            var counts=Rows.GroupBy(r=>r.ShaderName).ToDictionary(g=>g.Key,g=>g.Count());
            foreach(var name in ShaderCatalog.Stock)
            {
                counts.TryGetValue(name,out int count);
                s.AppendLine($"{count,6}    {name}");
                counts.Remove(name);
            }
            s.AppendLine("\nカスタムの使用数");
            counts.Remove("—");
            foreach(var g in counts.OrderBy(g=>g.Key,StringComparer.Ordinal))
                s.AppendLine($"{g.Value,6}    {g.Key.Replace("\n"," ").Replace("\r"," ")}");
            s.AppendLine("\n処理    階層    スロット    材質    シェーダー    理由");
            foreach(var r in Rows) s.AppendLine(r.Mode+"    "+r.Line.Replace("\n"," ").Replace("\r"," "));
            return s.ToString();
        }
        internal static string Location(Transform t)
        {
            var parts=new Stack<string>();
            for(;t;t=t.parent) parts.Push(t.name+"["+t.GetSiblingIndex()+"]");
            return string.Join("/",parts);
        }
        internal static string Key(Object m)
        {
            if(!m) return "-";
            if(AssetDatabase.TryGetGUIDAndLocalFileIdentifier(m,out string guid,out long id) && !string.IsNullOrEmpty(guid))
            {
                string file=AssetDatabase.GetAssetPath(m);
                if(file.EndsWith(".unity",StringComparison.OrdinalIgnoreCase)) return "scene/"+id;
                return guid+"/"+id;
            }
            return "local/"+m.name;
        }
        internal sealed class AssetKeys
        {
            readonly Dictionary<Object,string> values=new Dictionary<Object,string>();
            internal string Get(Object asset)
            {
                if(!asset)return "-";
                if(!values.TryGetValue(asset,out var key))values.Add(asset,key=Key(asset));
                return key;
            }
        }
        Slot Add(Object owner,string path,string kind,Material m,string reason,int index=0)
        {
            var shader=m?m.shader:null;
            var slot=new Slot{Owner=owner,R=owner as Renderer,Path=path,Kind=kind,Material=m,Index=index,
                Reason=reason,Asset=keys.Get(m)};
            Rows.Add(slot);
            if(!shader)
            {
                slot.ShaderName="—";slot.Family=ShaderCatalog.Family(slot.ShaderName);
                slot.Mode=Route.Warning; slot.Reason=m ? "Shader 参照なし" : "空または欠落した材質";
            }
            else
            {
                if(!shaders.TryGetValue(shader,out var info))
                {
                    var name=shader.name;
                    shaders[shader]=info=(name,ShaderCatalog.Family(name),shader.isSupported && name!="Hidden/InternalErrorShader" && !ShaderUtil.ShaderHasError(shader));
                }
                slot.ShaderName=info.name;slot.Family=info.family;
                if(!info.usable) {slot.Mode=Route.Warning;slot.Reason="シェーダーのエラーまたは現在の GPU で非対応";}
            }
            return slot;
        }
        static bool HasBase(Component c,string name)
        {
            for(Type t=c.GetType();t!=null;t=t.BaseType) if(t.FullName==name) return true;
            return false;
        }
        // Use serialized fields. Reading Renderer.material or TMP_Text.fontMaterial could instantiate new materials.
        static Material Field(Object o,string property)
        {
            if(!o) return null;
            using var so=new SerializedObject(o);
            var p=so.FindProperty(property);
            return p!=null && p.propertyType==SerializedPropertyType.ObjectReference ? p.objectReferenceValue as Material : null;
        }
        void UI(MonoBehaviour c)
        {
            bool text=HasBase(c,"TMPro.TMP_Text") || HasBase(c,"TMPro.TMP_SubMeshUI");
            if(!text && !HasBase(c,"UnityEngine.UI.Graphic")) return;
            Material m=text ? Field(c,"m_sharedMaterial") : Field(c,"m_Material");
            if(!m && text)
            {
                using var so=new SerializedObject(c);
                var font=so.FindProperty("m_fontAsset");
                if(font!=null) m=Field(font.objectReferenceValue,"m_Material");
            }
            if(!m && !text)
            {
                var canvas=c.GetComponent<CanvasRenderer>();
                if(canvas && canvas.materialCount>0) m=canvas.GetMaterial(0);
                if(!m) m=Canvas.GetDefaultCanvasMaterial();
            }
            if(!c.GetComponent<MeshRenderer>())
                Add(c,Location(c.transform),c.GetType().Name,m,"Canvas / フォント・マスク・ステンシルを維持");
        }
        static readonly System.Reflection.PropertyInfo ManagedId=typeof(SerializedProperty).GetProperty("managedReferenceId");
        void References(Scene scene,HashSet<Object> skip=null)
        {
            foreach(var go in scene.GetRootGameObjects())
            foreach(var c in go.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if(!c) {MissingScripts++;continue;}
                if(skip!=null && skip.Contains(c))continue;
                using var so=new SerializedObject(c);
                var p=so.GetIterator();
                HashSet<long> visited=null;
                bool enter=true;
                while(p.Next(enter))
                {
                    var type=p.propertyType;
                    if(type==SerializedPropertyType.ManagedReference)
                    {
                        if(ManagedId==null) throw new InvalidOperationException("SerializeReference の参照先を検査できません。");
                        long id=(long)ManagedId.GetValue(p);
                        enter=id>=0 && (visited??=new HashSet<long>()).Add(id);
                        continue;
                    }
                    enter=type==SerializedPropertyType.Generic;
                    if(enter && p.isArray && (p.arrayElementType=="UInt8" || p.arrayElementType=="float" || p.arrayElementType=="int"))
                        enter=false;
                    if(type!=SerializedPropertyType.ObjectReference) continue;
                    var o=p.objectReferenceValue;
                    if(o is Material || o is Renderer || o is Mesh || o is MeshFilter) referenced.Add(o);
                    else if(o is GameObject obj && p.propertyPath!="m_GameObject") referenced.Add(obj);
                    else if(o is Transform tr) referenced.Add(tr.gameObject);
                }
            }
            referenced.UnionWith(SDOccPanels.LodMembers(scene));
        }
        internal static WorldShaders Protection(Scene scene)
        {
            var scan=new WorldShaders();
            scan.References(scene);
            return scan;
        }
        internal static WorldShaders ParticleProtection(Scene scene,IEnumerable<MonoBehaviour> managers)
        {
            var skip=new HashSet<Object>();
            foreach(var manager in managers)
            {
                skip.Add(manager);
                using var so=new SerializedObject(manager);
                var backing=so.FindProperty("_udonSharpBackingUdonBehaviour");
                if(backing!=null && backing.propertyType==SerializedPropertyType.ObjectReference &&
                   backing.objectReferenceValue is MonoBehaviour b && b.GetType().FullName=="VRC.Udon.UdonBehaviour")skip.Add(b);
            }
            var protection=new WorldShaders();
            protection.References(scene,skip);
            return protection;
        }
        internal bool Controlled(MeshRenderer r)
        {
            var f=r.GetComponent<MeshFilter>();
            if(!f || referenced.Contains(r) || referenced.Contains(r.sharedMaterial) ||
               referenced.Contains(f) || referenced.Contains(f.sharedMesh))return true;
            for(var t=r.transform;t;t=t.parent)if(referenced.Contains(t.gameObject))return true;
            return false;
        }
        internal bool Controlled(Entry e,Motion motion,Transform follow)
        {
            if(referenced.Contains(e.R) || referenced.Contains(e.Mat) || referenced.Contains(e.Mesh) ||
               referenced.Contains(e.R.GetComponent<MeshFilter>())) return true;
            if(motion!=Motion.Individual)
                for(var t=e.R.transform;t && t!=follow;t=t.parent)
                    if(referenced.Contains(t.gameObject)) return true;
            return false;
        }
        bool Guarded(Transform t)
        {
            if(!t) return false;
            if(parents.TryGetValue(t,out bool b)) return b;
            return parents[t]=Guarded(t.parent) || t.name.StartsWith("Teleology |",StringComparison.Ordinal) || referenced.Contains(t.gameObject) || t.CompareTag("EditorOnly") || t.GetComponent<Animator>() ||
                t.GetComponent<Animation>() || t.GetComponent<Canvas>() || t.GetComponent<LODGroup>() ||
                t.GetComponent<SortingGroup>() || t.GetComponents<MonoBehaviour>().Any();
        }
        internal static bool ProbeRisk(Renderer r,Material m) => m.shader.name=="VRChat/Mobile/MatCap Lit" &&
            (r.lightProbeUsage==LightProbeUsage.CustomProvided || r.lightProbeUsage==LightProbeUsage.UseProxyVolume);
        internal static string NativeGuard(Material m,bool explore=false)
        {
            string n=m.shader.name;
            if(Field(m,"m_Parent")) return "Material Variant の親参照を維持";
            if(!ShaderCatalog.NativeBase(n) && !explore) return "元の描画を維持（専用・ロック済み・未登録）";
            if(n=="Standard" || n=="Standard (Specular setup)")
            {
                if(!ShaderCatalog.IsBuiltIn(AssetDatabase.GetAssetPath(m.shader)))return "同名の別シェーダー";
            }
            else
            {
                var test=SDShaderAnalysis.Inspect(m);
                if(!test.CanInstance) return test.Reason ?? "Instancing を検証できません";
            }
            if(m.renderQueue>2500 || m.renderQueue<2000 || m.GetTag("RenderType",false,"")=="Transparent")
                return "透明・特殊キューの描画順を維持";
            // The SDK MatCap forward fragment does not set up the per-instance index.
            // Its mixed-light occlusion can therefore read the wrong SHC.w.
            if(n=="VRChat/Mobile/MatCap Lit" && LightmapSettings.lightProbes && LightmapSettings.lightProbes.count>0)
                return "ベイク済みプローブの遮蔽差を避けるため維持";
            if(SDShaderAnalysis.SpecialBlend(m))
                return "特殊な合成・深度設定を維持";
            if(n=="Mochie/Standard" && m.GetShaderPassEnabled("GrabPass")) return "背景取り込みの順序を維持";
            if(SDShaderAnalysis.Locked(m)) return "ロック済みの材質を維持";
            if(SDShaderAnalysis.SpecialEffects(m))
                return "特殊効果・連動設定を維持";
            return null;
        }
        string GeometryMaterial(Material m)
        {
            var shader=m.shader;
            if(!shader || !shader.isSupported || shader.name=="Hidden/InternalErrorShader" ||
                ShaderUtil.ShaderHasError(shader) || !EditorUtility.IsPersistent(m) || Field(m,"m_Parent"))return "除外・欠落・一時材質・Variant";
            var name=shader.name;
            if((name=="Unlit/Color" || name=="Unlit/Texture") && !m.GetShaderPassEnabled("Always"))
                return "無効な描画パスを維持";
            if(referenced.Contains(m) || ParticleVolumesWindow.IsParticle(m) || name.StartsWith("Teleology/",StringComparison.Ordinal) ||
                ShaderCatalog.Family(name)=="対象外" || m.shaderKeywords.Any(ShaderCatalog.Special))return "専用シェーダー・制御対象";
            return null;
        }
        internal string GeometryGuard(MeshRenderer r,Material exclude,out Material[] materials,bool multiple=false)
        {
            materials=null;
            if(!r || !r.enabled || !r.gameObject.activeInHierarchy || r.forceRenderingOff) return "非表示・複数材質・除外";
            materials=r.sharedMaterials;
            if(materials.Length==0 || (!multiple && materials.Length!=1) || !materials[0] || materials[0]==exclude)
                return "非表示・複数材質・除外";
            foreach(var m in materials)
            {
                if(!m || m==exclude)return "除外・欠落・一時材質・Variant";
                if(!geometry.TryGetValue(m,out var reason))geometry[m]=reason=GeometryMaterial(m);
                if(reason!=null)return reason;
            }
            var f=r.GetComponent<MeshFilter>();
            var mesh=f?f.sharedMesh:null;
            const string invalid="サブメッシュ数不一致・三角形以外";
            if(!mesh || mesh.subMeshCount!=materials.Length || mesh.blendShapeCount!=0)return invalid;
            for(int i=0;i<materials.Length;i++)if(mesh.GetTopology(i)!=MeshTopology.Triangles)return invalid;
            if(Guarded(r.transform) || r.GetComponentInParent<Rigidbody>() || r.GetComponentInParent<Joint>() ||
               referenced.Contains(r) || referenced.Contains(r.gameObject) ||
               referenced.Contains(f) || referenced.Contains(mesh)) return "外部参照・制御・物理・LOD";
            if(r.HasPropertyBlock() || r.additionalVertexStreams || r.enlightenVertexStream || r.isPartOfStaticBatch ||
               r.sortingLayerID!=0 || r.sortingOrder!=0 || r.shadowCastingMode==ShadowCastingMode.ShadowsOnly ||
               !(r.localToWorldMatrix.determinant>1e-10f) || !float.IsFinite(r.localToWorldMatrix.determinant) ||
               !float.IsFinite(r.bounds.center.sqrMagnitude) || !float.IsFinite(r.bounds.size.sqrMagnitude))
                return "頂点ストリーム・特殊設定・変換行列";
            return null;
        }
        string Candidate(Slot a,Options o,int materialCount)
        {
            var r=a.R; var m=a.Material; string n=a.ShaderName;
            if(m==o.Exclude) return "手動で変更対象外に指定";
            if(!r.enabled || !r.gameObject.activeInHierarchy || r.forceRenderingOff) return "非表示";
            if(referenced.Contains(r) || referenced.Contains(r.gameObject) || referenced.Contains(m)) return "スクリプトまたは LOD 参照あり";
            if(r.HasPropertyBlock() || Guarded(r.transform)) return "制御・階層・PropertyBlock を維持";
            if(r is ParticleSystemRenderer pr)
            {
                if(!o.Particles || a.Index!=0 || m!=pr.sharedMaterial) return "パーティクルの元の描画を維持";
                if(!NativeMaterials.CanEnable(pr,out string reason)) return reason;
                a.Mode=Route.Particle; return "標準メッシュ粒子の Procedural Instancing";
            }
            if(!(r is MeshRenderer mr)) return "専用 Renderer の描画を維持";
            if(ParticleVolumesWindow.IsParticle(m)) return "GPU Particle Volumes 専用ツールで管理";
            if(n=="Unlit/Color" || n=="Unlit/Texture") return "Optimizer で Resident / Moving を選択可";
            if(!EditorUtility.IsPersistent(m) || (n.StartsWith("Unlit/",StringComparison.Ordinal) && Field(m,"m_Parent"))) return "一時材質・Material Variant を維持";
            if(r.isPartOfStaticBatch || mr.additionalVertexStreams || mr.enlightenVertexStream || r.shadowCastingMode==ShadowCastingMode.ShadowsOnly)
                return "結合済み・追加頂点・影専用";
            if(!o.Static && (GameObjectUtility.GetStaticEditorFlags(r.gameObject)&StaticEditorFlags.BatchingStatic)!=0)
                return "Batching Static を維持";
            var f=mr.GetComponent<MeshFilter>(); var mesh=f ? f.sharedMesh : null;
            if(referenced.Contains(f) || referenced.Contains(mesh)) return "メッシュの外部参照を維持";
            if(!mesh || mesh.subMeshCount!=materialCount || mesh.blendShapeCount!=0 ||
               mesh.GetTopology(a.Index)!=MeshTopology.Triangles || mesh.GetIndexCount(a.Index)==0)
                return "メッシュ形状・追加パスを維持";
            float d=r.localToWorldMatrix.determinant;
            if(!float.IsFinite(d) || d<=1e-10f) return "反転・縮退";
            a.Mesh=mesh;
            if(n=="Unlit/Transparent" || n=="Unlit/Transparent Cutout")
            {
                if(!o.Alpha || !SystemInfo.supportsInstancing || SystemInfo.graphicsShaderLevel<35) return "元の透明描画を維持";
                bool cut=n.EndsWith(" Cutout",StringComparison.Ordinal);
                if(!ShaderCatalog.IsBuiltIn(AssetDatabase.GetAssetPath(m.shader)) ||
                    !m.GetShaderPassEnabled("Always") || !m.HasProperty("_MainTex") || (cut && !m.HasProperty("_Cutoff")) ||
                    m.renderQueue!=(cut ? 2450 : 3000) || m.GetTag("RenderType",false,"")!=(cut ? "TransparentCutout" : "Transparent") ||
                    !float.IsFinite(mesh.bounds.center.sqrMagnitude) || !float.IsFinite(mesh.bounds.extents.sqrMagnitude) ||
                    mesh.bounds.extents.sqrMagnitude<=0 || (GameObjectUtility.GetStaticEditorFlags(r.gameObject)&
                    (StaticEditorFlags.ContributeGI|StaticEditorFlags.OccluderStatic))!=0)
                    return "標準以外の透明設定・ベイク・境界";
                if(o.Wall!=null && r.gameObject.layer!=o.Wall.Layer) return "固定壁と異なる Layer";
                Shader dst=Shader.Find(cut ? ShaderCatalog.Clip : ShaderCatalog.Alpha);
                if(!dst || !dst.isSupported || ShaderUtil.ShaderHasError(dst)) return "変換先が使えないため元の透明描画を維持";
                a.Mode=Route.Alpha;return "透明の順序・UV・しきい値を引き継ぐ";
            }
            if(ProbeRisk(r,m)) return "独自のプローブ設定を維持";
            if(!o.Native || (!o.Custom && Array.IndexOf(ShaderCatalog.Stock,n)<0)) return "元の材質を維持";
            if(m.enableInstancing) return "Instancing 設定済み";
            if(!guards.TryGetValue(m,out string block))
                guards[m]=block=NativeGuard(m,o.Explore) ?? (NativeMaterials.Supports(m) ? null : "Instancing 対応を確認できないため維持");
            if(block!=null) return block;
            a.Mode=Route.Instance;return "元のシェーダーで GPU Instancing";
        }
        internal void FilterGroups(int minimum,bool withWall=false)
        {
            var clusters=minimum<=1 ? Array.Empty<Slot[]>() : Rows.Where(a=>a.Mode==Route.Instance || (a.Mode==Route.Alpha && !withWall))
                .GroupBy(a=>(a.Mesh,a.Material,a.Index,a.R.gameObject.layer,a.R.lightmapIndex,a.R.shadowCastingMode,
                             a.R.receiveShadows,a.R.renderingLayerMask,a.R.sortingLayerID,a.R.sortingOrder))
                .Select(g=>g.ToArray()).ToArray();
            var indivisible=Rows.Where(a=>a.R is MeshRenderer).GroupBy(a=>a.R)
                .Where(g=>(GameObjectUtility.GetStaticEditorFlags(g.Key.gameObject)&StaticEditorFlags.BatchingStatic)!=0 ||
                          (g.Count()>1 && g.Any(SDAutoPlan.New)))
                .Select(g=>g.ToArray()).ToArray();
            bool changed;
            do
            {
                changed=false;
                foreach(var group in clusters)
                {
                    int count=group.Count(a=>a.Change);
                    if(count==0 || count>=minimum) continue;
                    foreach(var a in group.Where(a=>a.Change)) {a.Mode=Route.Keep;a.Reason="同一の描画条件が少数";}
                    changed=true;
                }
                foreach(var group in indivisible)
                {
                    if(group.All(a=>a.Change)) continue;
                    foreach(var a in group.Where(a=>a.Change))
                    {
                        a.Mode=Route.Keep;a.Reason="他スロットを含む描画順・結合設定を維持";
                        changed=true;
                    }
                }
            }while(changed);
        }
        internal static WorldShaders Scan(Scene scene,GameObject root,Options o)
        {
            var scan=Protection(scene);
            if(!root && RenderSettings.skybox) scan.Add(null,"RenderSettings","skybox",RenderSettings.skybox,"シーンの空を維持");
            foreach(var go in root ? new[]{root} : scene.GetRootGameObjects())
            {
                foreach(var r in go.GetComponentsInChildren<Renderer>(true))
                {
                    var list=r.sharedMaterials; string path=Location(r.transform);
                    for(int i=0;i<list.Length;i++)
                    {
                        var a=scan.Add(r,path,r.GetType().Name+" #"+i,list[i],"元の描画を維持",i);
                        if(a.Mode==Route.Keep) a.Reason=scan.Candidate(a,o,list.Length);
                    }
                    if(r is ParticleSystemRenderer ps && ps.trailMaterial && !list.Contains(ps.trailMaterial))
                        scan.Add(r,path,"Particle trail",ps.trailMaterial,"軌跡材質を維持",-1);
                }
                foreach(var sky in go.GetComponentsInChildren<Skybox>(true))
                    if(sky.material) scan.Add(sky,Location(sky.transform),"Skybox",sky.material,"カメラの空を維持");
                foreach(var t in go.GetComponentsInChildren<Terrain>(true))
                    if(t.materialTemplate) scan.Add(t,Location(t.transform),"Terrain",t.materialTemplate,"地形材質を維持");
                foreach(var c in go.GetComponentsInChildren<MonoBehaviour>(true)) if(c) scan.UI(c);
            }
            scan.FilterGroups(o.Minimum,o.Wall!=null);
            return scan;
        }
    }
}
#endif
