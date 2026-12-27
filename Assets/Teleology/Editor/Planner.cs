#if UNITY_EDITOR && UNITY_6000_0_OR_NEWER
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Teleology
{
    internal enum Strategy { Auto, Resident, Packed, Native, Moving, Expansion, ExpansionMoving }
    internal sealed class Options
    {
        public Strategy Mode;
        public Motion Motion;
        public WallData Wall;
        public bool BakedOcclusion;
        public int Cap=64, Minimum=6, BudgetMiB=64;
        public float Span=12;
        public bool IncludeUnmarked, Expand;
        public StereoMode Stereo=StereoMode.SharedExact;
        public bool LightVolumes, Specular, Additive;
        public float Strength=1, Metallic, Smoothness=.35f, Bias, PointShading=3;
    }

    internal sealed class Entry
    {
        public MeshRenderer R;
        public Mesh Mesh;
        public Material Mat;
        public Bounds Bounds;
        public int V => Mesh.vertexCount;
        public int I => (int)Mesh.GetIndexCount(0);
        public bool Solid => Mat.shader.name=="Unlit/Color";
    }

    internal sealed class Batch
    {
        public Strategy Kind;
        public Entry[] Items;
        public bool Live => Kind==Strategy.Native || Kind==Strategy.Moving || Kind==Strategy.ExpansionMoving;
        public bool Expanded => Kind==Strategy.Expansion || Kind==Strategy.ExpansionMoving;
        public long Bytes;
    }

    internal sealed class Plan
    {
        public Transform Follow;
        public VolumeLighting Lighting;
        public StereoMode Stereo;
        public WallData Wall;
        public bool BakedOcclusion;
        public readonly List<Batch> Batches=new List<Batch>();
        public readonly Dictionary<string,int> Reasons=new Dictionary<string,int>();
        public int Total, Skipped, Taken, Proxies, Native, ProbeIndividual;
        public long Bytes;
        public void Skip(string reason,int n=1)
        {
            if(n<=0) return;
            Reasons.TryGetValue(reason,out int old); Reasons[reason]=old+n; Skipped+=n;
        }
        public void Add(Batch b)
        {
            Batches.Add(b); Bytes+=b.Bytes;
            if(b.Live) Native+=b.Items.Length;
            else {Taken+=b.Items.Length;Proxies++;}
        }
        internal string Targets()
        {
            var s=new StringBuilder();
            var keys=new WorldShaders.AssetKeys();
            foreach(var b in Batches)
            {
                s.AppendLine(b.Kind.ToString());
                foreach(var e in b.Items)
                    s.Append(WorldShaders.Location(e.R.transform)).Append('|').Append(keys.Get(e.Mesh)).Append('|')
                        .Append(keys.Get(e.Mat)).Append('|').Append(e.R.gameObject.layer).AppendLine();
            }
            return s.ToString();
        }
        public string Summary()
        {
            var s=new StringBuilder();
            if(Lighting!=null)
            {
                s.AppendLine(Lighting.Description);
                if(ProbeIndividual>0)s.AppendLine($"個別の Light Probe 補間を維持   {ProbeIndividual:N0} 個");
                int count=Batches.Where(b=>b.Kind!=Strategy.Native).Sum(b=>b.Items.Length);
                s.AppendLine($"新規 VRCLV 受光 {count:N0} 個   追加 Udon 0");
            }
            if(BakedOcclusion) s.AppendLine("Unity のベイク済み遮蔽を許可（データは別途必要）");
            if(Wall!=null) s.AppendLine($"GPU 壁判定   {(Wall.Pool==null ? 1 : Wall.Pool.Length)} 枚検出、各グループ最大 4 枚");
            s.AppendLine($"調査した MeshRenderer   {Total:N0}");
            s.AppendLine($"有効描画枠の削減候補   {Taken-Proxies:N0}   （{Taken:N0} → {Proxies:N0}）");
            foreach(var g in Batches.GroupBy(b=>b.Kind))
                s.AppendLine($"{g.Key}    {g.Sum(b=>b.Items.Length):N0} 個 / {g.Count():N0} グループ");
            long inputs=0,faces=0;
            foreach(var b in Batches)
            {
                if(!b.Expanded) continue;
                foreach(var e in b.Items) { inputs+=Planner.Packets(e); faces+=e.I/3; }
            }
            if(inputs>0)
            {
                s.AppendLine("SPI 両眼描画   "+StereoSettings.Names[(int)Stereo]);
                s.AppendLine($"全表示・片眼の入力 {inputs:N0} 点 / 最大出力 {faces:N0} 三角形");
                if(Stereo!=StereoMode.Separate)
                    s.AppendLine($"両眼に全て表示する場合の形状計算   {faces*2:N0} → {faces:N0} 三角形分（投影は両眼分）");
            }
            s.AppendLine($"追加メッシュ・テクスチャの概算    {Bytes/1048576.0:F2} MiB");
            s.AppendLine($"変更なし    {Skipped:N0}");
            foreach(var r in Reasons.OrderByDescending(p=>p.Value)) s.AppendLine($"  {r.Value,6:N0}   {r.Key}");
            return s.ToString();
        }
    }

    internal static class Planner
    {
        internal const string ExpansionShader="Teleology/GPU Expansion";
        // Must agree with Expansion.shader. Each point expands to at most 36 vertices per eye.
        internal const int FacesPerPoint=12, FacesPerRow=64;
        internal static int Packets(Entry e) => (e.I/3+FacesPerPoint-1)/FacesPerPoint;
        // Fixed expansion points encode only the row and packet number.
        // Individual motion also uses the source mesh's local bounds.
        internal static (Mesh mesh,int copies,int packets) PointKey(Entry first,int n,bool live) =>
            (live?first.Mesh:null,n,Packets(first));
        internal sealed class Storage
        {
            readonly Dictionary<(Mesh,int,int),(bool textured,long bytes)> templates=new Dictionary<(Mesh,int,int),(bool,long)>();
            readonly HashSet<Mesh> faces=new HashSet<Mesh>();
            readonly bool lit;
            internal readonly Builder.ProxyMetrics Metrics;
            internal Storage(bool lit)
            {
                this.lit=lit;Metrics=new Builder.ProxyMetrics(lit);
            }
            internal long Charge(Strategy kind,Entry[] entries,bool commit)
            {
                if(kind==Strategy.Native || kind==Strategy.Moving)return 0;
                if(kind==Strategy.Packed)return entries.Sum(Metrics.Packed);
                var first=entries[0];
                bool live=kind==Strategy.ExpansionMoving;
                int copies=live?1:entries.Length;
                bool resident=kind==Strategy.Resident;
                var key=resident?(first.Mesh,copies,0):PointKey(first,copies,live);
                templates.TryGetValue(key,out var old);
                bool textured=old.textured || !first.Solid;
                long bytes=copies*(resident?Metrics.Resident(first,!textured):26L*key.Item3);
                long delta=bytes-old.bytes+(live?0:64L*copies);
                if(!resident && !faces.Contains(first.Mesh))
                {
                    int count=first.I/3;
                    delta+=(lit?96L:64L)*Math.Min(FacesPerRow,count)*((count+FacesPerRow-1)/FacesPerRow);
                    if(commit)faces.Add(first.Mesh);
                }
                if(commit)templates[key]=(textured,bytes);
                return delta;
            }
        }
        internal enum ProbePath { Group, Individual, Preserve }
        internal static ProbePath Probes(LightProbeUsage usage,bool samples,bool field,bool anchor)
        {
            if(!samples || usage==LightProbeUsage.Off)return ProbePath.Group;
            if(usage!=LightProbeUsage.BlendProbes)return ProbePath.Preserve;
            return field && !anchor?ProbePath.Individual:ProbePath.Group;
        }
        internal const string MovingShader="Teleology/Moving Unlit";
        internal const string ShaderName="Teleology/Resident Unlit";
        static bool Finite(Vector3 v) => float.IsFinite(v.x)&&float.IsFinite(v.y)&&float.IsFinite(v.z);
        static string Guard(Transform t,Dictionary<Transform,string> cache,Options o,Transform follow)
        {
            if(!t) return null;
            if(cache.TryGetValue(t,out string reason)) return reason;
            reason=Guard(t.parent,cache,o,follow);
            if(reason==null)
            {
                if(t.CompareTag("EditorOnly")) reason="EditorOnly";
                else if(t.GetComponent<LODGroup>() || t.GetComponent<SortingGroup>()) reason="LOD / Sorting Group";
                else if(o.Motion==Motion.Individual || (follow && (follow==t || follow.IsChildOf(t)))) return cache[t]=null;
                else if(t.GetComponent<Rigidbody>() || t.GetComponent<Joint>()) reason="物理オブジェクト";
                else foreach(var c in t.GetComponents<Component>())
                    if(!c || c is Behaviour) {reason="自身または親に制御コンポーネント";break;}
            }
            return cache[t]=reason;
        }

        sealed class ScanState
        {
            internal readonly Dictionary<Transform,string> Guards=new Dictionary<Transform,string>();
            internal readonly Dictionary<Material,bool> Valid=new Dictionary<Material,bool>();
            internal readonly Dictionary<Material,bool> Baking=new Dictionary<Material,bool>();
            internal readonly List<Material> Materials=new List<Material>();
        }

        static string Inspect(MeshRenderer r,Options o,ScanState state,Transform follow,out Entry e,out StaticEditorFlags flags)
        {
            e=null;flags=0;
            Material m=r.sharedMaterial;
            if(ParticleVolumesWindow.IsParticle(m)) return "GPU Particle Volumes 専用ウィンドウで管理";
            if(!r.enabled || !r.gameObject.activeInHierarchy || r.forceRenderingOff) return "非表示";
            flags=GameObjectUtility.GetStaticEditorFlags(r.gameObject);
            if(o.Motion==Motion.Fixed && !o.IncludeUnmarked && (flags & StaticEditorFlags.BatchingStatic)==0) return "Batching Static なし";
            if(o.Motion!=Motion.Fixed && (flags & (StaticEditorFlags.ContributeGI|StaticEditorFlags.OccludeeStatic|StaticEditorFlags.OccluderStatic))!=0)
                return "動く対象に GI / 静的遮蔽の指定あり";
            if(o.Wall!=null && r.gameObject.layer!=o.Wall.Layer) return "壁と別の Layer";
            string reason=Guard(r.transform,state.Guards,o,follow); if(reason!=null) return reason;
            if(r.HasPropertyBlock() || r.additionalVertexStreams || r.enlightenVertexStream || r.isPartOfStaticBatch) return "追加頂点 / PropertyBlock / 結合済み";
            if(r.sortingLayerID!=0 || r.sortingOrder!=0 || r.shadowCastingMode==ShadowCastingMode.ShadowsOnly) return "特殊な描画順または影";
            MeshFilter f=r.GetComponent<MeshFilter>(); Mesh mesh=f ? f.sharedMesh : null;
            const string invalid="単一の三角形メッシュ・材質以外";
            if(!mesh || mesh.subMeshCount!=1 || mesh.GetTopology(0)!=MeshTopology.Triangles ||
                mesh.vertexCount<=0 || mesh.blendShapeCount>0)return invalid;
            var indices=mesh.GetIndexCount(0);
            if(indices==0 || indices%3!=0 || indices>int.MaxValue)return invalid;
            r.GetSharedMaterials(state.Materials);
            if(state.Materials.Count!=1)return invalid;
            const string unsupported="透明または未対応の材質";
            if(!m)return unsupported;
            if(!state.Valid.TryGetValue(m,out bool valid))
            {
                var shader=m.shader;
                state.Valid[m]=valid=shader && shader.isSupported && !ShaderUtil.ShaderHasError(shader) &&
                    shader.name!="Hidden/InternalErrorShader" && m.renderQueue<=2500 && m.GetTag("RenderType",false,"")!="Transparent";
            }
            if(!valid)return unsupported;
            if(o.Motion!=Motion.Fixed && ParticleVolumes.HasSwap(r,follow,true)) return "描画設定・統合対象を変更するアニメーション";
            Bounds bounds=r.bounds;
            float det=r.localToWorldMatrix.determinant;
            if(!Finite(bounds.center) || !Finite(bounds.size) || !float.IsFinite(det) || det<=1e-10f)
                return "反転・縮退・不正な座標";
            e=new Entry{R=r,Mesh=mesh,Mat=m,Bounds=bounds};
            return null;
        }

        static bool CanBake(Entry e,StaticEditorFlags flags,ScanState state)
        {
            var r=e.R; var m=e.Mat;
            if(!state.Baking.TryGetValue(m,out bool bake))
                state.Baking[m]=bake=(e.Solid || m.shader.name=="Unlit/Texture") && m.renderQueue==2000 &&
                    m.GetTag("RenderType",false,"")=="Opaque" && m.GetShaderPassEnabled("Always") &&
                    ShaderCatalog.IsBuiltIn(AssetDatabase.GetAssetPath(m.shader));
            return bake && e.Mesh.HasVertexAttribute(VertexAttribute.Position) && e.Mesh.GetVertexAttributeDimension(VertexAttribute.Position)==3 &&
                (flags&(StaticEditorFlags.ContributeGI|StaticEditorFlags.OccluderStatic))==0 &&
                (r.lightmapIndex<0 || r.lightmapIndex==65535) && (r.realtimeLightmapIndex<0 || r.realtimeLightmapIndex==65535) &&
                r.shadowCastingMode==ShadowCastingMode.Off &&
                e.V<=30000 && e.I<=180000 && !r.GetComponentInParent<Canvas>();
        }

        public static Plan Scan(GameObject root,Options o)
        {
            if(o.Expand && o.Mode!=(o.Motion==Motion.Individual ? Strategy.Auto : Strategy.Resident))
                throw new InvalidOperationException("GPU Expansion の方式と追従の組み合わせが不正です。");
            if(o.Wall!=null && (o.Mode==Strategy.Packed || o.Mode==Strategy.Native))
                throw new InvalidOperationException("壁判定は Auto または Resident で使えます。");
            if(o.Motion==Motion.Individual && o.Mode!=Strategy.Auto)
                throw new InvalidOperationException("個別追従は Auto で使えます。");
            if(o.Motion==Motion.Group && (!(root.transform.localToWorldMatrix.determinant>1e-10f) ||
                !float.IsFinite(root.transform.localToWorldMatrix.determinant)))
                throw new InvalidOperationException("反転・縮退した親は統合できません。");
            var plan=new Plan{Follow=o.Motion==Motion.Group ? root.transform : null,Wall=o.Wall,BakedOcclusion=o.BakedOcclusion};
            if(o.LightVolumes && o.Mode!=Strategy.Native) plan.Lighting=new VolumeLighting(o);
            plan.Stereo=StereoSettings.Resolve(o.Stereo,plan.Lighting!=null && !o.Specular);
            var live=new List<Entry>();
            var state=new ScanState();
            var unlit=new List<Entry>(); var native=new List<Entry>();
            var table=Shader.Find(o.Expand ? ExpansionShader : ShaderName);
            bool canTable=table && table.isSupported && !ShaderUtil.ShaderHasError(table) &&
                SystemInfo.SupportsTextureFormat(TextureFormat.RGBAFloat) &&
                EditorUserBuildSettings.activeBuildTarget==BuildTarget.StandaloneWindows64;
            if(o.Expand && (!canTable || !SystemInfo.supportsGeometryShaders || SystemInfo.graphicsShaderLevel<50 ||
               SystemInfo.graphicsDeviceType!=GraphicsDeviceType.Direct3D11))
                throw new InvalidOperationException("GPU Expansion は Windows x64、Direct3D 11、SM 5.0、Geometry Shader と RGBAFloat が必要です。");
            var movingShader=o.Expand ? table : Shader.Find(MovingShader);
            bool canMove=movingShader && movingShader.isSupported && !ShaderUtil.ShaderHasError(movingShader) &&
                SystemInfo.supportsInstancing && EditorUserBuildSettings.activeBuildTarget==BuildTarget.StandaloneWindows64;
            if(plan.Lighting!=null && (!canTable || !canMove || SystemInfo.graphicsShaderLevel<45))
                throw new InvalidOperationException("VRCLV 受光には Windows x64 と Shader Model 4.5 以上、対応した描画シェーダーが必要です。");
            if(o.Wall!=null && (o.Motion==Motion.Individual ? !canMove : !canTable))
                throw new InvalidOperationException("壁判定には Windows x64 と対応シェーダーが必要です。");
            var protectedObjects=WorldShaders.Protection(root.scene);
            bool samplesProbes=plan.Lighting!=null && !plan.Lighting.Additive && plan.Lighting.Strength>0;
            bool probeField=samplesProbes && ((LightmapSettings.lightProbes && LightmapSettings.lightProbes.count>0) ||
                root.scene.GetRootGameObjects().Any(go=>go.GetComponentInChildren<LightProbeGroup>(true)));
            (LightProbeUsage,Transform) Probe(Entry e)=>plan.Lighting==null ? default : (e.R.lightProbeUsage,e.R.probeAnchor);
            foreach(var r in root.GetComponentsInChildren<MeshRenderer>(true))
            {
                plan.Total++;
                string reason=Inspect(r,o,state,plan.Follow,out Entry e,out var flags);
                if(reason!=null) {plan.Skip(reason); continue;}
                if(protectedObjects.Controlled(e,o.Motion,plan.Follow))
                {plan.Skip("スクリプトまたは LODGroup から参照");continue;}
                if(o.Expand && (e.Mesh.bounds.extents.sqrMagnitude<=0 || !Finite(e.Mesh.bounds.center) || !Finite(e.Mesh.bounds.extents)))
                {plan.Skip("メッシュの境界が不正");continue;}
                if(o.Mode!=Strategy.Native && CanBake(e,flags,state))
                {
                    if(plan.Lighting!=null && !e.Mesh.HasVertexAttribute(VertexAttribute.Normal))
                    {plan.Skip("VRCLV 受光に必要な法線なし");continue;}
                    var receiver=Probes(r.lightProbeUsage,samplesProbes,probeField,r.probeAnchor);
                    if(receiver==ProbePath.Preserve)
                    {plan.Skip("個別の Light Probe データまたは Proxy Volume");continue;}
                    if(receiver==ProbePath.Group && samplesProbes && r.probeAnchor)
                    {
                        var anchor=r.probeAnchor;
                        while(anchor && !anchor.CompareTag("EditorOnly"))anchor=anchor.parent;
                        if(anchor){plan.Skip("Light Probe のアンカーが EditorOnly");continue;}
                    }
                    if(receiver==ProbePath.Individual)plan.ProbeIndividual++;
                    if(o.Motion==Motion.Individual || receiver==ProbePath.Individual)
                    {
                        if(canMove) live.Add(e); else plan.Skip("Moving のビルド先 / インスタンシング未対応");
                    }
                    else if(o.Mode==Strategy.Resident && !canTable) plan.Skip("Resident には Windows x64 と対応シェーダーが必要");
                    else unlit.Add(e);
                }
                else if(o.Mode!=Strategy.Native && (e.Solid || e.Mat.shader.name=="Unlit/Texture"))
                {
                    if(r.shadowCastingMode!=ShadowCastingMode.Off) plan.Skip("Unlit の Cast Shadows が Off 以外");
                    else if((flags&(StaticEditorFlags.ContributeGI|StaticEditorFlags.OccluderStatic))!=0)
                        plan.Skip("Unlit の Contribute GI / Occluder Static");
                    else plan.Skip("Unlit のキュー・ベイク・頂点数など");
                }
                else if(o.LightVolumes && e.Mat.shader.name=="Light Volume Samples/Light Volume PBR")
                {
                    native.Add(e);
                }
                else if(o.Expand) plan.Skip("GPU Expansion 対象外の材質");
                else if(o.Wall!=null) plan.Skip("壁判定の対象外の材質");
                else if(o.Mode==Strategy.Native || o.Mode==Strategy.Auto) native.Add(e);
                else plan.Skip("対象外の材質・影・GI・遮蔽設定");
            }
            var storage=new Storage(plan.Lighting!=null);
            foreach(var set in live.GroupBy(e=>(e.Mat,e.Mesh,e.R.gameObject.layer)))
            {
                if(set.Count()<o.Minimum && o.Wall==null && o.Motion==Motion.Individual) plan.Skip("個別追従の同一メッシュ・材質が少数",set.Count());
                else if(o.Expand)
                {
                    var entries=set.ToArray();
                    long bytes=storage.Charge(Strategy.ExpansionMoving,entries,false);
                    if(!Fits(plan,o,bytes,entries.Length)) continue;
                    storage.Charge(Strategy.ExpansionMoving,entries,true);
                    plan.Add(new Batch{Kind=Strategy.ExpansionMoving,Items=entries,Bytes=bytes});
                }
                else plan.Add(new Batch{Kind=Strategy.Moving,Items=set.ToArray()});
            }
            var packed=new List<Entry>();
            var textured=new HashSet<Mesh>(unlit.Where(e=>!e.Solid).Select(e=>e.Mesh));
            if(o.Mode==Strategy.Packed || !canTable) packed.AddRange(unlit);
            else foreach(var set in unlit.GroupBy(e=>(e.Mesh,mat:e.Solid ? null:e.Mat,e.R.gameObject.layer,e.R.renderingLayerMask,e.R.allowOcclusionWhenDynamic,Probe(e))))
            {
                var all=set.ToArray();
                if(all.Length<o.Minimum) {packed.AddRange(all);continue;}
                var chunks=Divide(all,o,storage.Metrics,textured).Where(b=>b.Length>=o.Minimum).ToList();
                var used=new HashSet<Entry>(chunks.SelectMany(b=>b));
                var first=all[0];
                if(o.Mode==Strategy.Auto && o.Wall==null && !(first.Solid && all.Any(e=>e.Mat!=first.Mat)))
                {
                    long direct=storage.Metrics.Packed(first);
                    long cost=chunks.GroupBy(b=>b.Length).Sum(g=>storage.Charge(Strategy.Resident,g.First(),false)-64L*g.Key);
                    if(!Spatial.PreferTable(cost,direct*used.Count,used.Count,chunks.Count))
                    {packed.AddRange(all);continue;}
                }
                foreach(var b in chunks)
                {
                    var kind=o.Expand ? Strategy.Expansion : Strategy.Resident;
                    long size=storage.Charge(kind,b,false);
                    if(!Fits(plan,o,size,b.Length))continue;
                    storage.Charge(kind,b,true);
                    plan.Add(new Batch{Kind=kind,Items=b,Bytes=size});
                }
                packed.AddRange(all.Where(e=>!used.Contains(e)));
            }
            if(o.Mode==Strategy.Resident || o.Wall!=null) plan.Skip("空間分割後の個数不足",packed.Count);
            else foreach(var set in packed.GroupBy(e=>(e.Mat,e.R.gameObject.layer,e.R.renderingLayerMask,e.R.allowOcclusionWhenDynamic,Probe(e))))
            {
                foreach(var b in Divide(set.ToArray(),o,storage.Metrics))
                {
                    if(b.Length<o.Minimum) {plan.Skip("空間分割後の個数不足",b.Length);continue;}
                    long size=storage.Charge(Strategy.Packed,b,true);
                    if(!Fits(plan,o,size,b.Length)) continue;
                    plan.Add(new Batch{Kind=Strategy.Packed,Items=b,Bytes=size});
                }
            }
            foreach(var set in native.GroupBy(e=>(e.Mesh,e.Mat,e.R.gameObject.layer,e.R.lightmapIndex,e.R.shadowCastingMode,e.R.receiveShadows)))
            {
                var a=set.ToArray();
                if(a.Length<o.Minimum) {plan.Skip("Native の同一条件の個数不足",a.Length);continue;}
                if(!SystemInfo.supportsInstancing || WorldShaders.NativeGuard(a[0].Mat)!=null || a.Any(e=>WorldShaders.ProbeRisk(e.R,e.Mat)) || !NativeMaterials.Supports(a[0].Mat))
                {plan.Skip("インスタンシング未対応 / 影・GI 設定を保持",a.Length);continue;}
                if(a[0].Mat.enableInstancing && (!o.BakedOcclusion || a.All(e=>e.R.allowOcclusionWhenDynamic)) && a.All(e=>(GameObjectUtility.GetStaticEditorFlags(e.R.gameObject)&StaticEditorFlags.BatchingStatic)==0))
                {plan.Skip("既に有効",a.Length); continue;}
                plan.Add(new Batch{Kind=Strategy.Native,Items=a});
            }
            if(plan.Skipped+plan.Taken+plan.Native!=plan.Total) throw new InvalidOperationException("分類数の不一致");
            return plan;
        }
        static bool Fits(Plan p,Options o,long bytes,int count)
        {
            if(p.Bytes+bytes<=1048576L*o.BudgetMiB) return true;
            p.Skip("追加データ予算超過",count);
            return false;
        }
        static IEnumerable<Entry[]> Divide(Entry[] entries,Options o,Builder.ProxyMetrics metrics,HashSet<Mesh> textured=null)
        {
            var items=entries.Select((e,i)=>{
                var c=e.Bounds.center; var r=e.Bounds.extents;
                if(!o.Expand)
                {
                    int v=metrics.Vertices(e.Mesh,e.Solid);
                    if(e.Solid && textured!=null && textured.Contains(e.Mesh))v=Math.Max(v,metrics.Vertices(e.Mesh,false));
                    return new Spatial.Item(i,v,e.I,c.x,c.y,c.z,r.x,r.y,r.z,e.V,metrics.Stride(e.Solid));
                }
                int packets=Packets(e);
                return new Spatial.Item(i,packets,packets,c.x,c.y,c.z,r.x,r.y,r.z);
            }).ToArray();
            foreach(var ids in Spatial.Partition(items,o.Cap,o.Span))
                yield return ids.Select(id=>entries[id]).ToArray();
        }
    }
}
#endif
