#if UNITY_EDITOR && UNITY_6000_0_OR_NEWER
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Rendering;
using Slot=Teleology.WorldShaders.Slot;

namespace Teleology
{
    internal enum SDStep { Original, Native, NewShader, Cluster, Split, Mesh, Far, ShaderLOD, Occlusion, GPV }
    [Serializable]
    internal sealed partial class SDSettings
    {
        public int Profile=0, Resolution=384, Minimum=3, ViewLimit=6;
        public int BudgetMiB=64, Alternatives=3, Combinations=3;
        public bool Evolve=true,Remember=true;
        public int Generations=5,Evaluations=6,Seed=120;
        [NonSerialized] internal int Recipe;
        internal bool Evolving=>Evolve && Profile==0;
        internal int Rounds=>Evolving?Mathf.Clamp(Generations,1,24):0;
        internal int Trials=>Evolving?Mathf.Clamp(Evaluations,1,24):Mathf.Clamp(Combinations,1,8);
        internal long LayoutBudget=>Evolving?(long)(Budget*new SDSearchLoop.Gene{Recipe=Recipe}.BudgetFactor):Budget;
        public bool CompareRoutes=true, SharedCopies=true, SampleCoverage=false;
        public bool Measured=true, RequireGain=false;
        internal long Budget=>Mathf.Clamp(BudgetMiB,1,512)*1048576L;
        public bool AnalyzeNew=true, Mesh=true, Cluster=true, Split=false, Alpha=false, Particles=true;
        public bool Lod=false, ShaderLod=false, Small=false, Occlusion=false, Static=false, Timing=true;
        public float Radius=.5f,Span=12;
        public Material Exclude;
        public GameObject Scope;
        public Transform Focus;
        internal SDSettings ForStage(SDStep step)
        {
            var s=(SDSettings)MemberwiseClone();
            if(step!=SDStep.Original)
            {
                s.Split &= step==SDStep.Cluster;
                s.Cluster &= step==SDStep.Cluster;
                s.Mesh &= step==SDStep.Mesh || step==SDStep.Far;
                s.Lod &= step==SDStep.Far;
                s.Occlusion &= step==SDStep.Occlusion;
            }
            return s;
        }
        internal float PixelBudget => Profile==0?.25f:Profile==1?.6f:1f;
        internal WorldShaders.Options ShaderOptions() => new WorldShaders.Options{Native=true,Custom=true,Explore=AnalyzeNew,
            Minimum=Minimum,Static=Static,Alpha=Alpha,Particles=Particles,Exclude=Exclude};
    }

    internal sealed class SDSamples
    {
        sealed class Sample
        {
            readonly int mask;
            readonly Plane[] planes;
            readonly Quaternion local;
            readonly Vector3 right,up,forward;
            readonly float tangent;
            internal readonly Vector3 Eye;
            internal readonly SDOccMath.V Origin;
            internal int Front;
            internal Sample(SDView view)
            {
                Eye=view.Eye;Origin=SDOccPanels.D(Eye);mask=view.Mask;planes=view.Planes();
                local=Quaternion.Inverse(view.Rotation);
                right=local*Vector3.right;up=local*Vector3.up;forward=local*Vector3.forward;
                tangent=Mathf.Tan(.5f*view.Fov*Mathf.Deg2Rad);
            }
            internal bool Intersects(Bounds b,int layer)=>(mask&(1<<layer))!=0 && GeometryUtility.TestPlanesAABB(planes,b);
            internal double Pixels(Bounds b,double weight)
            {
                var x=right*b.extents.x;var y=up*b.extents.y;var z=forward*b.extents.z;
                float ax=Mathf.Abs(x.x)+Mathf.Abs(y.x)+Mathf.Abs(z.x);
                float ay=Mathf.Abs(x.y)+Mathf.Abs(y.y)+Mathf.Abs(z.y);
                float depth=(local*(b.center-Eye)).z;
                float scale=1/(Mathf.Max(.03f,depth)*tangent);
                return 1080.0*1080*weight*Mathf.Clamp01(ax*scale)*Mathf.Clamp01(ay*scale);
            }
        }
        readonly List<Sample> samples=new List<Sample>(48);
        readonly WallData[] walls;
        internal int Count=>samples.Count;
        internal SDSamples(Bounds volume,List<SDView> cameras,IEnumerable<WallData> surfaces)
        {
            void Add(SDView v)=>samples.Add(new Sample(v));
            foreach(var c in cameras.Take(8))
            {
                Add(c);Add(new SDView(c.Eye+c.Rotation*Vector3.right*.35f,c.Rotation*Quaternion.Euler(0,13,0),c.Label,c.Mask,c.Fov));
            }
            for(int i=0;i<8;i++)
            {
                Vector3 dir=Quaternion.Euler(0,45*i,0)*Vector3.forward;
                Add(SDView.Look(volume,dir+Vector3.up*.28f,"周囲",volume.extents.magnitude*.9f));
                Add(SDView.Look(volume,dir+Vector3.up*.17f,"確認",volume.extents.magnitude*.8f));
                var start=volume.center+Vector3.Scale(dir,volume.extents)*.47f;
                Add(new SDView(start,Quaternion.LookRotation(-dir),"内側"));
                Add(new SDView(start,Quaternion.LookRotation(-dir)*Quaternion.Euler(0,22,0),"内側確認"));
            }
            walls=surfaces.Where(w=>w.Face.HasValue)
                .OrderByDescending(w=>w.Area).Take(8).ToArray();
            foreach(var c in samples)
                for(int j=0;j<walls.Length;j++)
                    if(!(Vector3.Dot(c.Eye-walls[j].Center,(Vector3)walls[j].Normal)<=.06f))c.Front|=1<<j;
        }
        internal ulong Visible(Bounds b,int layer,double[] pixels=null,double weight=1)
        {
            int behind=0;
            for(int j=0;j<walls.Length;j++)
            {
                var w=walls[j];
                if(w.Layer==layer && !(Vector3.Dot(b.center-w.Center,(Vector3)w.Normal)>=-.06f))behind|=1<<j;
            }
            var center=SDOccPanels.D(b.center);
            var half=SDOccPanels.D(b.extents);
            ulong mask=0;
            for(int i=0;i<Count;i++)
            {
                var c=samples[i];
                if(!c.Intersects(b,layer))continue;
                if(pixels!=null)pixels[i]=c.Pixels(b,weight);
                bool hidden=false;
                int candidates=behind&c.Front;
                for(int j=0;candidates!=0;j++,candidates>>=1)
                {
                    if((candidates&1)!=0 && SDOccMath.Certify(walls[j].Face.Value,c.Origin,.06,center,half,out _))
                    {hidden=true;break;}
                }
                if(!hidden) mask|=1UL<<i;
            }
            return mask;
        }
    }
    internal sealed partial class SDAutoPlan
    {
        internal sealed class Target
        {
            internal MeshRenderer R;
            internal Mesh Mesh;
            internal Slot Row;
            internal SDStep Step;
            internal bool Remap,Lod,Unlit;
            internal string Detail;
            internal int Group,Section;
            internal string Path=>Row.Path;
            internal Entry Entry()=>new Entry{R=R,Mesh=Mesh,Mat=R.sharedMaterial,Bounds=R.bounds};
        }
        internal readonly Dictionary<MeshRenderer,Target> Targets=new Dictionary<MeshRenderer,Target>();
        internal readonly List<SDView> Views=new List<SDView>();
        internal readonly StringBuilder Notes=new StringBuilder();
        internal readonly Dictionary<Material,SDShaderAnalysis.Result> Info=new Dictionary<Material,SDShaderAnalysis.Result>();
        internal WorldShaders World;
        internal SDSamples Samples;
        internal SDSettings O;
        internal Scene Scene;
        internal GameObject Root;
        internal int Programs,NewLayouts,MaxRounds;
        internal int Mirrors,Cameras,Groups,Panels,Tries;
        internal long EstimatedBytes;
        internal bool HasWork=>World.Changes>0 || Targets.Values.Any(t=>t.Step!=SDStep.Original) || (O.Occlusion && Panels>0) ||
            (O.GPV && SDParticleTrial.Present(Scene,Root,O.Exclude));
        internal string Summary()
        {
            var a=new StringBuilder(World.Summary());
            a.AppendLine($"新規解析 {Info.Count} 材質   名前に依存しない一括描画候補 {World.Rows.Count(New)} 枠");
            a.AppendLine($"厳密メッシュ {Targets.Values.Count(t=>t.Step==SDStep.Mesh)}   建築分割候補 {Targets.Values.Count(t=>t.Step==SDStep.Split)}   遠景候補 {Targets.Values.Count(t=>t.Lod)}");
            a.AppendLine($"空間分割 {Tries} 案   統合 {Targets.Values.Count(t=>t.Step==SDStep.Cluster)} 個 → {Groups} 群   追加データ概算 {EstimatedBytes/1048576f:F2} MiB");
            a.AppendLine($"配置の候補 {Choices} 案   容量上限 {O.BudgetMiB} MiB   "+SearchMode);
            if(O.Evolving)a.AppendLine($"自己進化   配置式 {Programs} 本   最大 {MaxRounds} 世代   新規配置 {NewLayouts} 案   複製上限 {O.Trials} 案");
            a.AppendLine(ProfileSummary);
            a.AppendLine($"カメラ {Cameras}   鏡 {Mirrors}   静的遮蔽候補 {Panels} 面");
            return a.ToString();
        }
        internal string Report()
        {
            var s=new StringBuilder(Summary());
            s.AppendLine("作成前の候補。採否は Build.txt を参照。推定値は実機の測定値と異なります。");
            s.AppendLine(World.Report());
            s.AppendLine().AppendLine("Auto Optimize   詳細").AppendLine(Notes.ToString());
            foreach(var p in Info)
            {
                var a=p.Value;
                s.AppendLine($"{p.Key.name}   {p.Key.shader.name}   Instance={a.CanInstance}   Remap={a.CanRemap}   LOD={a.CanLod}   {a.Reason}   {a.Details}   {a.Fingerprint}");
            }
            foreach(var t in Targets.Values)
                s.AppendLine($"{t.Step}   {t.Path}   {t.Detail}");
            return s.ToString();
        }
        internal static bool New(Slot slot) => slot.Mode==WorldShaders.Route.Instance && !ShaderCatalog.NativeBase(slot.ShaderName);
        internal static bool NoBake(MeshRenderer r)
        {
            return (GameObjectUtility.GetStaticEditorFlags(r.gameObject)&(StaticEditorFlags.ContributeGI|StaticEditorFlags.OccluderStatic|
                StaticEditorFlags.OccludeeStatic))==0 && (r.lightmapIndex<0 || r.lightmapIndex>=65534) &&
                (r.realtimeLightmapIndex<0 || r.realtimeLightmapIndex>=65534);
        }
        internal static bool Unlit(MeshRenderer r)
        {
            var m=r.sharedMaterial;
            return (m.shader.name=="Unlit/Color" || m.shader.name=="Unlit/Texture") && m.renderQueue==2000 &&
                ShaderCatalog.IsBuiltIn(AssetDatabase.GetAssetPath(m.shader)) && m.GetTag("RenderType",false,"")=="Opaque" &&
                r.shadowCastingMode==ShadowCastingMode.Off && !r.enlightenVertexStream && NoBake(r);
        }
        void InspectCameras(Vector3? origin,Quaternion orientation,SDView? sceneView)
        {
            if(origin.HasValue) Views.Add(new SDView(origin.Value,orientation,"基準"));
            if(sceneView.HasValue) Views.Add(sceneView.Value);
            foreach(var go in Scene.GetRootGameObjects())
            {
                foreach(var c in go.GetComponentsInChildren<Camera>(true))
                {
                    Cameras++;var rt=c.targetTexture;
                    long pixels=rt?(long)rt.width*rt.height:0;
                    string state=c.isActiveAndEnabled?"有効":"停止";
                    Notes.AppendLine($"Camera   {c.name}   {state}   mask 0x{c.cullingMask:X8}   {(rt?rt.width+"×"+rt.height:"画面")}   "+
                        (pixels>2073600?"高解像度を確認 ":"")+(c.cullingMask==-1?"全レイヤーを確認 ":"")+
                        (c.cullingMask==0?"描画対象なし。空や処理用の用途を確認":""));
                    if(!c.orthographic && c.isActiveAndEnabled && c.cullingMask!=0 && Views.Count<6)
                        Views.Add(new SDView(c.transform.position,c.transform.rotation,"Camera "+c.name,c.cullingMask,Mathf.Clamp(c.fieldOfView,20,115)));
                }
                foreach(var m in go.GetComponentsInChildren<MonoBehaviour>(true))
                {
                    if(!m || !m.GetType().Name.EndsWith("MirrorReflection",StringComparison.OrdinalIgnoreCase)) continue;
                    Mirrors++;
                    using var so=new SerializedObject(m);
                    SerializedProperty Get(string name)=>so.FindProperty(name)??so.FindProperty("m_"+name);
                    var layers=Get("m_ReflectLayers")??so.FindProperty("ReflectLayers")??Get("reflectLayers");
                    var res=Get("m_MirrorResolution")??so.FindProperty("MirrorResolution")??Get("mirrorResolution");
                    var cull=Get("TurnOffMirrorOcclusion");
                    var lights=Get("DisablePixelLights");
                    int mask=layers==null?-1:layers.intValue;
                    var objects=World.Rows.Where(x=>x.R && (mask&(1<<x.R.gameObject.layer))!=0).Select(x=>x.R).Distinct().Count();
                    Notes.AppendLine($"Mirror   {m.name}   {(layers==null?"レイヤー取得不可":"mask 0x"+mask.ToString("X8"))}   解像度設定 {(res==null?"不明":res.intValue.ToString())}   "+
                        (cull!=null && cull.boolValue?"鏡の Occlusion は無効   ":"")+
                        (lights!=null && !lights.boolValue?"ピクセルライトあり   ":"")+
                        $"対象範囲と重なる Renderer {objects} 件   {(layers!=null && mask==-1?"反射レイヤーを要確認":"鏡側の描画負荷を確認")}");
                }
            }
        }
        internal static SDAutoPlan Read(Scene scene,GameObject root,SDSettings options,Vector3? eye,Quaternion direction,SDView? sceneView,SDFrameProfile measured,int rank,SDStep stage)
        {
            var p=new SDAutoPlan{O=options,Scene=scene,Root=root};
            p.UseProfile(measured);
            p.World=WorldShaders.Scan(scene,root,options.ShaderOptions());
            p.InspectCameras(eye,direction,sceneView);
            var rows=p.World.Rows.Where(a=>a.R is MeshRenderer && a.Index==0).ToList();
            var bounds=new Bounds();bool first=true;
            foreach(var a in rows)
            {
                var r=(MeshRenderer)a.R;
                if(!r.enabled || !r.gameObject.activeInHierarchy || !float.IsFinite(r.bounds.size.sqrMagnitude)) continue;
                if(first){bounds=r.bounds;first=false;}else bounds.Encapsulate(r.bounds);
            }
            if(first) bounds=new Bounds(eye??Vector3.zero,Vector3.one*4);
            if(p.Views.Count==0) p.Views.Add(SDView.Look(bounds,new Vector3(.4f,.2f,-1),"全景"));
            p.Views.Add(SDView.Look(bounds,new Vector3(-1,.15f,.5f),"逆側"));
            if(stage==SDStep.Native || stage==SDStep.NewShader)
            {
                p.PriceMaterials();
                return p;
            }
            var editing=new HashSet<Renderer>(p.World.Rows.Where(x=>x.Change).Select(x=>x.R));
            bool shapeOnly=stage==SDStep.Occlusion || stage==SDStep.Cluster;
            if(options.Cluster || options.Split || (stage==SDStep.Original && options.Occlusion))
            {
                var walls=SDOccPanels.All(scene,SDOccPanels.Lods(scene)).ToArray();
                p.Panels=walls.Length;
                p.Samples=new SDSamples(bounds,p.Views,walls);
            }
            int count=0;
            foreach(var a in rows)
            {
                if(count++%64==0 && EditorUtility.DisplayCancelableProgressBar("Teleology","材質・メッシュを調査中",count/(float)rows.Count))
                    throw new OperationCanceledException();
                var r=(MeshRenderer)a.R;
                var t=new Target{R=r,Row=a,Detail=a.Reason};
                p.Targets.Add(r,t);
                if(a.Mode==WorldShaders.Route.Warning)continue;
                if(a.Change) t.Step=New(a)?SDStep.NewShader:SDStep.Native;
                var why=p.World.GeometryGuard(r,options.Exclude,out var mats,true);
                bool preserveStatic=!options.Static && (GameObjectUtility.GetStaticEditorFlags(r.gameObject)&StaticEditorFlags.BatchingStatic)!=0;
                if(why!=null){if(!a.Change)t.Detail=why;continue;}
                bool single=mats.Length==1;
                if(!options.AnalyzeNew && mats.Any(m=>!ShaderCatalog.NativeBase(m.shader.name) &&
                    m.shader.name!="Unlit/Texture" && m.shader.name!="Unlit/Color"))continue;
                if(!shapeOnly)
                    foreach(var m in mats)
                        if(!p.Info.ContainsKey(m))p.Info[m]=SDShaderAnalysis.Inspect(m);
                if(editing.Contains(r))
                {
                    if(!options.CompareRoutes || options.Profile!=0 || !options.Cluster || preserveStatic || !single ||
                       !(stage==SDStep.Original || stage==SDStep.Cluster) || !Unlit(r))continue;
                    t.Step=SDStep.Original;
                }
                t.Mesh=r.GetComponent<MeshFilter>().sharedMesh;
                t.Unlit=!preserveStatic && single && Unlit(r);
                if(shapeOnly)continue;
                t.Remap=mats.All(m=>p.Info[m].CanRemap);
                t.Lod=!preserveStatic && single && options.Profile>0 && options.Lod && p.Info[mats[0]].CanLod && t.Remap;
                t.Detail=string.Join(" / ",mats.Select(m=>p.Info[m].Reason).Distinct());
                if(preserveStatic)t.Detail+=" / Batching Static の設定を保持";
            }
            if(stage==SDStep.Occlusion || stage==SDStep.ShaderLOD)return p;
            p.PriceMaterials();
            var seen=new Dictionary<Mesh,int>();
            if(stage!=SDStep.Cluster || options.Split)
            {
                var filters=new List<MeshFilter>();
                void Count(Mesh mesh)
                {
                    if(!mesh)return;
                    seen.TryGetValue(mesh,out int uses);
                    seen[mesh]=uses+1;
                }
                foreach(var go in scene.GetRootGameObjects())
                {
                    go.GetComponentsInChildren(true,filters);
                    foreach(var filter in filters)Count(filter.sharedMesh);
                    foreach(var c in go.GetComponentsInChildren<MeshCollider>(true))Count(c.sharedMesh);
                    foreach(var r in go.GetComponentsInChildren<SkinnedMeshRenderer>(true))Count(r.sharedMesh);
                    foreach(var r in go.GetComponentsInChildren<MeshRenderer>(true))
                    {
                        Count(r.additionalVertexStreams);Count(r.enlightenVertexStream);
                    }
                    foreach(var r in go.GetComponentsInChildren<ParticleSystemRenderer>(true))
                    {
                        if(r.renderMode!=ParticleSystemRenderMode.Mesh || r.meshCount<1)continue;
                        var references=new Mesh[r.meshCount];
                        int n=r.GetMeshes(references);
                        for(int i=0;i<n;i++)Count(references[i]);
                    }
                }
            }
            if(options.Cluster || options.Split)p.Layout(seen,rank);
            if(stage==SDStep.Cluster)return p;
            var solo=new SDMeshOptimizer(null){LodPixelBudget=options.PixelBudget,Refinement=options.Rounds};
            foreach(var group in p.Targets.Values.Where(x=>x.Step==SDStep.Original && x.Mesh).GroupBy(x=>x.Mesh))
            {
                var targets=group.ToArray();
                var representative=targets[0];
                bool shared=seen[group.Key]>1;
                if(!options.Mesh){foreach(var t in targets)t.Lod=false;continue;}
                try
                {
                    if(shared)
                    {
                        foreach(var t in targets)t.Lod=false;
                        var materials=representative.R.sharedMaterials;
                        if(!options.SharedCopies || seen[group.Key]!=targets.Length ||
                           targets.Any(t=>!t.Remap || !NoBake(t.R) || !t.R.sharedMaterials.SequenceEqual(materials) ||
                              SDMeshOptimizer.Guard(t.R,out _)!=null))
                        {
                            foreach(var t in targets)t.Detail+=" / 共有元の全利用先を同一条件で検証できないため維持";
                            continue;
                        }
                    }
                    bool use=solo.CanApply(representative.R,representative.Lod,representative.Remap,out var message,out var hasLod);
                    if(shared && use)message+=$"   1 個のコピーを {targets.Length} 箇所で共有";
                    foreach(var t in targets)
                    {
                        t.Lod=hasLod;
                        t.Detail=message+"   "+t.Detail;
                        if(use)t.Step=SDStep.Mesh;
                    }
                }
                catch(OperationCanceledException){throw;}
                catch(Exception ex)
                {
                    foreach(var t in targets){t.Detail="形状の読み出し保留  "+ex.Message;t.Lod=false;}
                }
            }
            return p;
        }
    }
}
#endif
