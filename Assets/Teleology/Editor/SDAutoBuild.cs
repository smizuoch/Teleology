#if UNITY_EDITOR && UNITY_6000_0_OR_NEWER
using System;
using System.IO;
using System.Text;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEditor;
using UnityEditor.SceneManagement;
using Target=Teleology.SDAutoPlan.Target;
using Policy=Teleology.SDTrialPolicy;
using Route=Teleology.WorldShaders.Route;

namespace Teleology
{
    internal sealed class SDAutoBuild
    {
        readonly SDSettings o;
        readonly SDFrameProfile measured;
        string rootDir,caseName,passName;
        int rankCount;
        bool hasSlices;
        readonly Vector3? eye;
        readonly Quaternion rotation;
        readonly SDView? sceneEye;
        readonly HiZProbe.Ref scope,focus,replay;
        readonly string historyScope;
        readonly SDGeometryTrial routes=new SDGeometryTrial();
        int stageIndex;
        readonly DrawWindow.PreviewStamp stamp;
        readonly string source;
        readonly StringBuilder log=new StringBuilder();
        readonly List<HiZProbe.Ref> newlyCreatedLods=new List<HiZProbe.Ref>();
        readonly List<string> checkpoints=new List<string>();
        string dir,accepted;
        int adopted,rejected,applied;
        long layoutBytes;
        SDSearchLoop.Gene gene;
        static readonly Vector3 Direction=new Vector3(.43f,.23f,-1);

        internal SDAutoBuild(SDSettings settings)
        {
            DrawWindow.Check(true);
            if(EditorUserBuildSettings.activeBuildTarget!=BuildTarget.StandaloneWindows64 ||
               SystemInfo.graphicsDeviceType!=GraphicsDeviceType.Direct3D11)
                throw new InvalidOperationException("Windows x64・DX11 の Unity Editor で開いてください。");
            var scene=SceneManager.GetActiveScene();
            source=scene.path;
            stamp=new DrawWindow.PreviewStamp(scene);
            o=settings;measured=settings.Measured?SDFrameProfile.Read(scene):null;
            historyScope=SDSceneAudit.Scope(scene,o);
            if(o.ReplayRoot)replay=new HiZProbe.Ref(o.ReplayRoot,scene);
            if((bool)o.ReplayClip!=(bool)o.ReplayRoot)
                throw new InvalidOperationException("再現用のルートとクリップは両方指定してください。");
            if(o.Scope)scope=new HiZProbe.Ref(o.Scope,scene);
            if(o.Focus)
            {
                if(o.Focus.gameObject.scene!=scene)throw new InvalidOperationException("基準視点は同じシーンから選択してください。");
                focus=new HiZProbe.Ref(o.Focus.gameObject,scene);
                eye=o.Focus.position;rotation=o.Focus.rotation;
            }
            if(o.Exclude && !EditorUtility.IsPersistent(o.Exclude))throw new InvalidOperationException("除外材質には保存済みのアセットを指定してください。");
            var window=SceneView.lastActiveSceneView;
            var c=window?window.camera:null;
            if(c && !c.orthographic) sceneEye=new SDView(c.transform.position,c.transform.rotation,"Scene");
        }
        void RestoreSelection(Scene scene)
        {
            o.Scope=scope?.Resolve(scene);
            o.ReplayRoot=replay?.Resolve(scene);
            o.Focus=focus?.Resolve(scene).transform;
        }
        internal SDAutoPlan Analyze()
        {
            SDShaderAnalysis.ClearCache();
            try{return Inspect(SceneManager.GetActiveScene());}
            finally{EditorUtility.ClearProgressBar();}
        }
        SDAutoPlan Inspect(Scene scene,SDStep stage=SDStep.Original,int rank=0)
        {
            var settings=o.ForStage(stage);
            if(settings.Evolving && stage==SDStep.Cluster)
            {
                settings.Recipe=gene.Recipe;
                settings.Span=Math.Max(1,settings.Span*gene.SpanFactor);
            }
            var result=SDAutoPlan.Read(scene,scope?.Resolve(scene),settings,eye,rotation,sceneEye,measured,rank,stage);
            if(stage==SDStep.Original)SDSceneAudit.Append(result);
            return result;
        }
        internal static Scene Open(string path)
        {
            var scene=EditorSceneManager.OpenScene(path,OpenSceneMode.Single);
            if(!scene.IsValid() || !scene.isLoaded || scene.path!=path || scene!=SceneManager.GetActiveScene())
                throw new IOException("シーンを開けません。"+path);
            return scene;
        }
        internal static Scene Copy(string from,string path)
        {
            if(!AssetDatabase.CopyAsset(from,path))throw new IOException("シーンを複製できません。"+path);
            return Open(path);
        }
        internal static void Write(string path,string contents)
        {
            File.WriteAllText(path,contents,Encoding.UTF8);
            AssetDatabase.ImportAsset(path);
        }
        static string MakeFolder(string parent,string leaf)
        {
            string id=AssetDatabase.CreateFolder(parent,leaf);
            if(string.IsNullOrEmpty(id) || AssetDatabase.GUIDToAssetPath(id)!=parent+"/"+leaf)
                throw new IOException("出力先を作成できません。");
            return parent+"/"+leaf;
        }
        string ProofFolder(string name)=>MakeFolder(rootDir,caseName+"_"+name);
        internal static string Snapshot(Scene scene)
        {
            var keys=new WorldShaders.AssetKeys();
            var materials=new List<Material>();
            var s=new StringBuilder();
            foreach(var root in scene.GetRootGameObjects())
            {
                foreach(var r in root.GetComponentsInChildren<Renderer>(true))
                {
                    s.Append(WorldShaders.Location(r.transform)).Append('|').Append(r.GetType().FullName)
                        .Append('|').Append(r.enabled).Append('|').Append(r.forceRenderingOff)
                        .Append('|').Append(r.gameObject.activeInHierarchy).Append('|').Append(r.gameObject.layer)
                        .Append('|').Append((int)GameObjectUtility.GetStaticEditorFlags(r.gameObject))
                        .Append('|').Append(r.allowOcclusionWhenDynamic).Append('|').Append(r.renderingLayerMask)
                        .Append('|').Append(r.lightProbeUsage).Append('|').Append(r.probeAnchor?WorldShaders.Location(r.probeAnchor):"-")
                        .Append('|').Append(r.shadowCastingMode).Append('|').Append(r.receiveShadows)
                        .Append('|').Append(r.sortingLayerID).Append('|').Append(r.sortingOrder);
                    r.GetSharedMaterials(materials);
                    foreach(var m in materials)s.Append('|').Append(keys.Get(m));
                    if(r is MeshRenderer && r.TryGetComponent<MeshFilter>(out var f) && f.sharedMesh)
                    {
                        var mesh=f.sharedMesh;
                        s.Append('|').Append(keys.Get(mesh)).Append('/').Append(mesh.vertexCount)
                            .Append('/').Append(mesh.subMeshCount).Append('/').Append(mesh.indexFormat);
                    }
                    if(r is ParticleSystemRenderer ps)s.Append('|').Append(ps.enableGPUInstancing);
                    s.AppendLine();
                }
                foreach(var lod in root.GetComponentsInChildren<LODGroup>(true))
                {
                    var center=lod.localReferencePoint;
                    s.Append("LOD|").Append(WorldShaders.Location(lod.transform)).Append('|').Append(lod.enabled)
                        .Append('|').Append(lod.fadeMode).Append('|').Append(lod.animateCrossFading)
                        .Append('|').Append(lod.size.ToString("R")).Append('|').Append(center.x.ToString("R"))
                        .Append('|').Append(center.y.ToString("R")).Append('|').Append(center.z.ToString("R"));
                    foreach(var l in lod.GetLODs())
                    {
                        s.Append('|').Append(l.screenRelativeTransitionHeight.ToString("R")).Append('/').Append(l.fadeTransitionWidth.ToString("R"));
                        foreach(var target in l.renderers)s.Append('|').Append(target?WorldShaders.Location(target.transform):"-");
                    }
                    s.AppendLine();
                }
            }
            return s.ToString();
        }
        static bool MaterialStep(SDStep step)=>step==SDStep.Native || step==SDStep.NewShader;
        static Material Simplify(Material src,string folder)
        {
            var name=src.shader.name;
            if((name!="Standard" && name!="Standard (Specular setup)") ||
                !ShaderCatalog.IsBuiltIn(AssetDatabase.GetAssetPath(src.shader)) ||
                (!src.IsKeywordEnabled("_DETAIL_MULX2") && !src.IsKeywordEnabled("_PARALLAXMAP"))) return null;
            var dst=new Material(src);
            dst.DisableKeyword("_DETAIL_MULX2");dst.DisableKeyword("_PARALLAXMAP");
            foreach(string k in new[]{"_DetailAlbedoMap","_DetailNormalMap","_ParallaxMap"})
                if(dst.HasProperty(k))dst.SetTexture(k,null);
            AssetDatabase.CreateAsset(dst,AssetDatabase.GenerateUniqueAssetPath(folder+"/SD_Distant.mat"));
            if(!AssetDatabase.Contains(dst))throw new IOException("遠景材質の保存に失敗しました。");
            return dst;
        }
        int Distant(IEnumerable<Target> targets,SDMeshOptimizer engine,string folder)
        {
            var cache=new Dictionary<Material,Material>();
            int changed=0;
            foreach(var t in targets)
            {
                var r=t.R;
                if(!engine.TryLod(r,out var far)) continue;
                var src=r.sharedMaterial;
                if(o.ShaderLod)
                {
                    if(!cache.TryGetValue(src,out var m))cache[src]=m=Simplify(src,folder);
                    if(m) {far.sharedMaterial=m;Builder.Record(far);changed++;log.AppendLine("遠景のディテール・視差を省略   "+t.Path);}
                }
                if(!o.Small || !SDAutoPlan.Unlit(r) || r.bounds.size.magnitude>2)continue;
                var group=r.GetComponent<LODGroup>();var levels=group.GetLODs();
                levels[1].screenRelativeTransitionHeight=Mathf.Min(.0002f,levels[0].screenRelativeTransitionHeight*.25f);
                group.SetLODs(levels);Builder.Record(group);changed++;log.AppendLine("微小物省略   "+t.Path);
            }
            return changed;
        }
        int Mutate(SDAutoPlan p,SDStep step,Target[] targets,SDMeshOptimizer engine,string folder,List<HiZProbe.Ref> lods)
        {
            if(MaterialStep(step))
            {
                WorldShaderBuild.Apply(p.World,p.O.ShaderOptions(),folder);
                return p.World.Changes;
            }
            if(step==SDStep.Cluster)return routes.Apply(p,targets,folder,log);
            if(step==SDStep.Occlusion)
            {
                var v=eye??p.Views[0].Eye;
                int converted=SDOcclusion.Convert(p.Scene,p.Root,targets.Select(t=>t.R),v,o.Radius,folder);
                var occ=SDOcclusion.Scan(p.Scene,p.Root,v,o.Radius,o.Exclude,p.Views);
                log.AppendLine("標準 Unlit 変換 "+converted+"   "+occ.Summary);
                if(occ.Targets>0) log.AppendLine(occ.Apply(folder));
                return occ.Targets;
            }
            if(step==SDStep.ShaderLOD)return Distant(targets,engine,folder);
            int changed=0;
            foreach(var t in targets)
            {
                string why;
                bool ok=engine.TryApply(t.R,step==SDStep.Far,t.Remap,out why);
                log.AppendLine((ok?"試行 ":"維持 ")+t.Path+"   "+why);
                if(!ok && step==SDStep.Mesh && targets.Any(other=>other!=t && other.Mesh==t.Mesh))
                    throw new InvalidOperationException("共有メッシュの一部を変換できないため全体を維持します。");
                if(!ok && step==SDStep.Far)throw new InvalidOperationException("遠景の再計算に差があります。");
                if(!ok)continue;
                if(step==SDStep.Far)
                {
                    if(!engine.TryLod(t.R,out _))throw new InvalidOperationException("遠景の生成に失敗しました。");
                    lods.Add(new HiZProbe.Ref(t.R.gameObject,p.Scene));
                }
                changed++;
            }
            return changed;
        }
        static SDQuality.Set Hidden(SDQuality qa,IList<Renderer> renderers,string label)
        {
            var flags=renderers.Select(r=>r.forceRenderingOff).ToArray();
            try
            {
                foreach(var r in renderers)r.forceRenderingOff=true;
                return qa.Take(label);
            }
            finally
            {
                for(int i=0;i<renderers.Count;i++)if(renderers[i])renderers[i].forceRenderingOff=flags[i];
            }
        }
        bool FilterMaterials(SDAutoPlan p,SDStep step,List<SDView> views,int attempt)
        {
            if(step==SDStep.NewShader)
                return SDMaterialTrial.Select(p,views,o.ViewLimit,o.Resolution,o.Minimum,attempt,log,out hasSlices);
            var rows=p.World.Rows;
            foreach(var g in rows.Where(x=>x.Change).GroupBy(x=>x.R))
                if(g.Any(SDAutoPlan.New))foreach(var a in g)a.Mode=Route.Keep;
            var sets=rows.Where(x=>x.Change).GroupBy(x=>x.Material)
                .OrderByDescending(g=>g.Sum(a=>p.Priority(a))).ThenBy(g=>g.First().Asset,StringComparer.Ordinal).ToArray();
            hasSlices=sets.Length>1;
            if(attempt>0)
            {
                var excluded=new HashSet<Renderer>(sets.Where((_,j)=>j%2!=attempt-1).SelectMany(g=>g).Select(a=>a.R));
                foreach(var a in rows.Where(a=>a.Change && excluded.Contains(a.R)))a.Mode=Route.Keep;
            }
            p.World.FilterGroups(o.Minimum);
            foreach(var row in rows.Where(x=>x.Change && x.R is MeshRenderer)
                .GroupBy(x=>x.Material).OrderByDescending(g=>g.Sum(a=>p.Priority(a))).Select(g=>g.First()).Take(o.ViewLimit-views.Count))
                    views.Add(SDView.Look(row.R.bounds,Direction,row.Path));
            return p.World.Changes>0;
        }
        Target[] Select(SDAutoPlan p,SDStep step,SDMeshOptimizer engine,List<SDView> views,int attempt)
        {
            var all=p.Targets.Values;
            if(step==SDStep.Occlusion)return attempt>0?Array.Empty<Target>():all.Where(t=>t.Mesh && t.Unlit).ToArray();
            if(step==SDStep.ShaderLOD || step==SDStep.Far)
            {
                var result=new List<Target>();
                var candidates=step==SDStep.Far ? all.Where(t=>t.Lod && t.Step==SDStep.Mesh).OrderByDescending(t=>t.Mesh.vertexCount).AsEnumerable() :
                    newlyCreatedLods.Select(x=>x.Resolve(p.Scene).GetComponent<MeshRenderer>()).Where(r=>r && p.Targets.ContainsKey(r)).Select(r=>p.Targets[r]);
                foreach(var t in candidates)
                {
                    if(views.Count>=o.ViewLimit){log.AppendLine("残りの遠景は検査視点の上限により維持");break;}
                    float h=step==SDStep.Far?engine.PlannedHeight(t.R):engine.LodScreenHeight(t.R);
                    if(h<=0)continue;
                    var s=t.R.bounds.size;
                    float size=Mathf.Max(Mathf.Max(s.x,Mathf.Max(s.y,s.z)),SDMeshOptimizer.LodSize(t.R));
                    float d=size*Mathf.Max(1,QualitySettings.lodBias)/(2*Mathf.Tan(36*Mathf.Deg2Rad)*h*.82f);
                    if(!float.IsFinite(d) || d>4500)continue;
                    views.Add(SDView.Look(t.R.bounds,Direction,t.Path+" 遠景",d));result.Add(t);
                }
                return result.ToArray();
            }
            var chosen=all.Where(t=>t.Step==step || (step==SDStep.Cluster && t.Step==SDStep.Split))
                .OrderByDescending(t=>t.Mesh.vertexCount*p.Rates.Vertex+p.Priority(t.Row)).ToArray();
            if(step==SDStep.Mesh)
            {
                hasSlices=chosen.Select(t=>t.Mesh).Distinct().Skip(1).Any();
                if(attempt>0)chosen=SDGeometryTrial.Slice(chosen,attempt-1);
            }
            foreach(var t in chosen.Take(o.ViewLimit-views.Count))views.Add(SDView.Look(t.R.bounds,Direction,t.Path));
            return chosen;
        }
        bool TryStage(SDStep step,string folder,string path,int attempt,out string result)
        {
            result=null;
            var scene=Copy(accepted,path);
            stageIndex++;
            if(step==SDStep.GPV)
                return SDParticleTrial.Run(scene,scope?.Resolve(scene),o.Exclude,o.GPVStableIds,o.Resolution,folder,path,accepted,log,out result);
            var p=Inspect(scene,step,step==SDStep.Cluster?attempt:0);
            if(step==SDStep.Cluster)
            {
                rankCount=p.Choices;
                log.AppendLine(p.Notes.ToString());
                if(attempt>=rankCount)return false;
            }
            var engine=new SDMeshOptimizer(folder){LodPixelBudget=o.PixelBudget,Refinement=o.Rounds};
            var views=p.Views.Take(1).ToList();
            var lods=new List<HiZProbe.Ref>();
            Target[] targets=Array.Empty<Target>();
            if(MaterialStep(step))
            {
                if(!FilterMaterials(p,step,views,attempt))return false;
            }
            else
            {
                targets=Select(p,step,engine,views,attempt);
                if(targets.Length==0 && step!=SDStep.Occlusion)return false;
            }
            views.AddRange(p.Views.Skip(1).Take(o.ViewLimit-views.Count));
            foreach(var v in views)log.AppendLine($"視点   {v.Label}   {v.Eye}   FOV {v.Fov:F1}");
            var qa=new SDQuality(views,o.Resolution);
            var original=qa.Take("元の描画");
            var control=qa.Take("安定性を再確認");
            var stable=qa.Compare(original,control,0,false);
            if(!stable.Passed)
            {
                result="元の描画が安定しないため保留   "+stable;
                qa.Proof(ProofFolder("Check_"+passName+"_"+stageIndex),original,control,stable);
                return false;
            }
            bool Visible(int i,Renderer shown,SDQuality.Set baseline)
            {
                var pair=new SDQuality(new[]{views[i+1]},o.Resolution);
                var hidden=Hidden(pair,new[]{shown},"遠景の表示確認");
                return !pair.Compare(baseline.Pair(i+1),hidden,0,false).Passed;
            }
            bool approx=step==SDStep.Far || step==SDStep.ShaderLOD;
            if(step==SDStep.Cluster)
            {
                var shown=targets.Select(t=>(Renderer)t.R).ToList();
                var hidden=Hidden(qa,shown,"対象が視点に写るか確認");
                if(qa.Compare(original,hidden,0,false).Passed)
                {result="描画対象を確認できる視点がないため維持";return false;}
            }
            if(approx)
            {
                for(int i=0;i<targets.Length;i++)
                {
                    var target=targets[i];
                    Renderer shown=target.R;
                    if(step==SDStep.ShaderLOD)
                    {
                        if(!engine.TryLod(target.R,out var far)){result="遠景の参照を確認できません";return false;}
                        shown=far;
                    }
                    if(!Visible(i,shown,original))
                    {result="遠景を確認できないため維持   "+target.Path;return false;}
                }
            }
            var linear=o.Profile==0?qa.Take("変更直前の HDR",true):null;
            if(linear!=null && !SDQuality.SameHdr(linear,qa.Take("変更直前の HDR 安定性",true)))
            {result="変更前の HDR が安定しません";return false;}
            var a=qa.Benchmark("提出時間 A");
            var a2=qa.Benchmark("提出時間 A2");
            int count=Mutate(p,step,targets,engine,folder,lods);
            if(count==0)return false;
            var loaded=DrawWindow.SaveCopy(scene,path,accepted);
            if(MaterialStep(step))
                WorldShaderBuild.Verify(p.World,WorldShaders.Scan(loaded,scope?.Resolve(loaded),p.O.ShaderOptions()),true);
            var candidate=qa.Take("保存後の描画");
            for(int i=0;i<lods.Count;i++)
            {
                if(!engine.TryLod(lods[i].Resolve(loaded).GetComponent<MeshRenderer>(),out var far))
                    throw new InvalidOperationException("LOD の参照を復元できません。");
                if(!Visible(i,far,candidate))
                {result="切替後の遠景を確認できないため維持   "+targets[i].Path;return false;}
            }
            var comparison=qa.Compare(original,candidate,o.Profile,approx);
            qa.Proof(ProofFolder("Check_"+passName+"_"+stageIndex),original,candidate,comparison);
            log.AppendLine(comparison.ToString());
            log.AppendLine($"画質検査の読み戻し込み時間   {original.Median:F3} → {candidate.Median:F3} ms   採点外");
            if(!comparison.Passed){result="画質検査を通過せず";return false;}
            if(linear!=null && !SDQuality.SameHdr(linear,qa.Take("保存後の HDR",true)))
            {result="HDR または深度に差があります";return false;}
            var score=Policy.Compare(a,a2,qa.Benchmark("提出時間 B"),qa.Benchmark("提出時間 B2"));
            log.AppendLine(Describe(score,qa));
            if(!score.Valid || ((o.Evolving || o.Timing) && score.Worse))
            {result="速度条件を満たさないため保留";return false;}
            if(step==SDStep.Cluster){layoutBytes=p.EstimatedBytes;routes.Record(p.EstimatedBytes,score);}
            newlyCreatedLods.AddRange(lods);
            result=count+" 件";return true;
        }
        void Trial(SDStep step,int firstRank=0)
        {
            rankCount=Mathf.Clamp(o.Alternatives,1,8);hasSlices=false;
            bool slices=MaterialStep(step) || step==SDStep.Mesh;
            int last=step==SDStep.Cluster?rankCount:slices?Math.Min(3,rankCount):step==SDStep.Occlusion?Math.Min(2,rankCount):1;
            bool failed=false;
            // A deliberately sampled half must not silently retry the other
            // half. Its sibling is a distinct evaluation in the archive.
            if(o.Evolving && slices && firstRank>0)last=firstRank+1;
            for(int attempt=firstRank;attempt<last;attempt++)
            {
                passName=((int)step).ToString("D2")+"_"+step+"_"+(attempt+1);
                string folder=MakeFolder(dir,passName),path=folder+"/Trial.unity";
                log.AppendLine().AppendLine("== "+passName+" ==");
                bool ok=false;string message;
                try
                {
                    if(step==SDStep.Cluster && o.CompareRoutes && o.Profile==0 && (o.Timing || o.Evolving || o.RequireGain))
                    {
                        ok=routes.Compete(folder,accepted,(string f,string path0,out string msg)=>TryStage(step,f,path0,attempt,out msg),log,out path,out message);
                        layoutBytes=routes.ChosenBytes;
                    }
                    else ok=TryStage(step,folder,path,attempt,out message);
                }
                catch(OperationCanceledException){throw;}
                catch(Exception ex){message=ex.GetType().Name+"   "+ex.Message;Debug.LogWarning("Teleology "+passName+" 保留   "+ex);}
                if(ok)
                {
                    checkpoints.Add(path);accepted=path;adopted++;log.AppendLine("採用   "+message);
                    Write(rootDir+"/Build.txt",log.ToString());return;
                }
                failed|=message!=null;
                log.AppendLine(message==null?"該当なし":"不採用   "+message);
                Open(accepted);
                if(!AssetDatabase.DeleteAsset(folder))log.AppendLine("不採用データを消去できませんでした   "+folder);
                if(step==SDStep.Cluster)last=Math.Min(last,rankCount);
                if(slices && !hasSlices)break;
                if(attempt+1<last)log.AppendLine("直前の採用状態から次の候補を検査します。");
            }
            if(failed)rejected++;
            Write(rootDir+"/Build.txt",log.ToString());
        }
        int Enabled(SDAutoPlan plan)
        {
            int mask=o.GPV && SDParticleTrial.Present(plan.Scene,plan.Root,o.Exclude)?Policy.Native:0;
            if(plan.World.Rows.Any(x=>x.Change && !SDAutoPlan.New(x)))mask|=Policy.Native;
            if(plan.World.Rows.Any(SDAutoPlan.New))mask|=Policy.Custom;
            if(o.Occlusion && plan.Panels>0)mask|=Policy.Walls;
            if(plan.Choices>0)mask|=Policy.Layout;
            if(o.Mesh && plan.Targets.Values.Any(x=>x.Step==SDStep.Mesh || x.Step==SDStep.Cluster || x.Step==SDStep.Split))
            {
                mask|=Policy.Mesh;
                if(o.Profile>0 && o.Lod)
                {
                    mask|=Policy.Far;
                    if(o.ShaderLod || o.Small)mask|=Policy.Shader;
                }
            }
            return mask;
        }
        SDSearchLoop StartSearch(SDAutoPlan plan,int mask)
        {
            var rows=plan.World.Rows;
            int slices=0;
            if(rows.Where(x=>x.Change && !SDAutoPlan.New(x)).Select(x=>x.Material).Distinct().Skip(1).Any())slices|=Policy.Native;
            if(rows.Where(SDAutoPlan.New).Select(x=>(x.Material,x.Mesh,x.R.gameObject.layer)).Distinct().Skip(1).Any())slices|=Policy.Custom;
            if(plan.Targets.Values.Where(t=>t.Step==SDStep.Mesh).Select(t=>t.Mesh).Distinct().Skip(1).Any())slices|=Policy.Mesh;
            var scene=SDSceneAudit.Geometry(plan);
            var context=new SDSearchLoop.Context(mask,plan.Choices,slices,scene.count,
                scene.vertices,scene.reuse,plan.Rates.Pixel*128,plan.Rates.Submit/384);
            var loop=new SDSearchLoop(context,o.Seed,o.Trials);
            log.AppendLine($"自己進化   シード {o.Seed}   配置式の世代上限 {o.Rounds}   試行上限 {o.Trials}");
            log.AppendLine(o.Remember?SDLocalHistory.Load(loop,historyScope):"今回のみ学習   履歴の読み書きなし");
            return loop;
        }
        void ApplyCase(Policy.Variant v)
        {
            void Stage(int flag,SDStep step)
            {
                if(!v.Has(flag))return;
                int previous=adopted;
                Trial(step,step==SDStep.GPV?0:flag==Policy.Layout?v.Rank:gene.First(flag));
                if(adopted>previous)applied|=flag;
            }
            if(gene.Swap)Stage(Policy.Custom,SDStep.NewShader);
            Stage(Policy.Native,SDStep.Native);
            if(o.GPV)Stage(Policy.Native,SDStep.GPV);
            if(!gene.Swap)Stage(Policy.Custom,SDStep.NewShader);
            if(!v.Late)Stage(Policy.Walls,SDStep.Occlusion);
            Stage(Policy.Layout,SDStep.Cluster);
            if(v.Late)Stage(Policy.Walls,SDStep.Occlusion);
            Stage(Policy.Mesh,SDStep.Mesh);
            if(v.Has(Policy.Far))Trial(SDStep.Far);
            if(v.Has(Policy.Shader) && newlyCreatedLods.Count>0)Trial(SDStep.ShaderLOD);
        }
        static string Describe(Policy.Score score,SDQuality qa)
        {
            if(!score.Valid)return "提出時間を測定できません";
            string name=score.WorstView>=0?qa.Views[score.WorstView].Label:"—";
            return $"Editor 提出時間比 {score.Ratio:F4}   判定幅 ±{score.Noise:P1}   再現した最大比 {score.WorstRatio:F3}   {name}   GPU 単独の時間ではありません";
        }
        static SDQuality Survey(SDAutoPlan initial,out SDQuality hdr)
        {
            var views=initial.Views.Take(Math.Max(1,initial.O.ViewLimit/2)).ToList();
            foreach(var item in initial.Targets.Values.Where(t=>t.Step!=SDStep.Original || (t.Unlit && t.Mesh))
                .GroupBy(t=>t.Step).Select(g=>g.OrderByDescending(t=>initial.Priority(t.Row)).First())
                .Take(initial.O.ViewLimit-views.Count))
                views.Add(SDView.Look(item.R.bounds,Direction,"結合確認 "+item.Path));
            views.AddRange(initial.Views.Skip(Math.Max(1,initial.O.ViewLimit/2)).Take(initial.O.ViewLimit-views.Count));
            var survey=new SDQuality(views,initial.O.Resolution);
            hdr=initial.O.Profile==0 && SDQuality.SupportsHdr?
                (initial.O.Evolving?survey:new SDQuality(views.Take(2),Math.Min(initial.O.Resolution,384))):null;
            return survey;
        }
        internal string Run(SDAutoPlan preview,bool wallsConfirmed)
        {
            DrawWindow.Check(true);
            if(AnimationMode.InAnimationMode())throw new InvalidOperationException("アニメーションのプレビューを終了してから実行してください。");
            stamp.Verify();
            if(preview.Scene!=SceneManager.GetActiveScene() || (o.Occlusion && !wallsConfirmed))throw new InvalidOperationException("設定とシーンを確認し、もう一度解析してください。");
            if(o.Measured && SDFrameProfile.Read(preview.Scene).Summary!=measured.Summary)
                throw new InvalidOperationException("測定条件が変化しました。再解析してください。");
            SDShaderAnalysis.ClearCache();
            if(historyScope!=SDSceneAudit.Scope(preview.Scene,o))
                throw new InvalidOperationException("描画条件または検査対象が変化しました。再解析してください。");
            var plan=Inspect(preview.Scene);
            WorldShaderBuild.Verify(preview.World,plan.World,false);
            if(preview.Summary()!=plan.Summary())throw new InvalidOperationException("解析結果が変わりました。もう一度解析してください。");
            var mask=Enabled(plan);
            var variants=Policy.Schedule(mask,Mathf.Clamp(o.Combinations,1,8),plan.Choices);
            if(!plan.HasWork || variants.Count==0)return "適用候補なし。元のシーンを維持しました。";
            rootDir=DrawWindow.NewFolder("Auto");
            log.AppendLine("Teleology 0.13.0   "+source).AppendLine($"品質 {o.Profile}   {o.Resolution} px   左右の平行カメラ、間隔 64 mm   追加 Udon 0");
            log.AppendLine(plan.ProfileSummary);
            var loop=o.Evolving?StartSearch(plan,mask):null;
            int maxTrials=loop==null?variants.Count:o.Trials;
            log.AppendLine($"組合せ 最大 {maxTrials} 案   配置探索上限 {o.Alternatives}   統合と分割のバッファ上限 {o.BudgetMiB} MiB");
            log.AppendLine("比較範囲は Editor の指定視点。実機、SPI、鏡、全視点の画質と速度を保証しません。");
            Write(rootDir+"/Plan.txt",plan.Report());
            try
            {
                string first=rootDir+"/Base.unity";
                string sourceState=Snapshot(plan.Scene);
                var copy=Copy(source,first);
                if(Snapshot(copy)!=sourceState)throw new InvalidOperationException("複製後の描画参照に差があります。");
                var initial=Inspect(copy);
                WorldShaderBuild.Verify(plan.World,initial.World,false);
                if(initial.Summary()!=plan.Summary())throw new InvalidOperationException("複製後の候補が一致しません。");
                checkpoints.Add(first);
                var qa=Survey(initial,out var hdr);
                var holdout=loop==null?null:SDFinalChecks.Capture(qa,o.Resolution,initial.Views.Last());
                if(holdout!=null)log.AppendLine($"最終検査専用   予備視点 {holdout.Pairs} 組   左右の色・線形 HDR・深度   各 {o.Resolution} px");
                var bright=hdr?.Take("HDR 基準",true);
                if(hdr!=null && !SDQuality.SameHdr(bright,hdr.Take("HDR 安定性",true)))
                    throw new InvalidOperationException("変更前の HDR 描画が安定しないため維持します。");
                log.AppendLine(hdr==null?"HDR の追加検査なし（近似モードまたは形式非対応）":$"HDR の追加検査   線形 RGBAHalf と深度   {hdr.Views.Count/2} 組");
                var extra=SDScenarioSuite.Capture(initial,replay,log);
                var book=new SDCandidateBook(rootDir,source,historyScope,o);
                var original=qa.Take("組合せ比較の基準");var control=qa.Take("基準の安定性");
                var times=qa.Benchmark("組合せ A");var controlTimes=qa.Benchmark("組合せ A2");
                var stable=qa.Compare(original,control,0,false);
                if(!stable.Passed)
                {
                    caseName="Source";qa.Proof(ProofFolder("Check"),original,control,stable);
                    log.AppendLine(stable.ToString());
                    throw new InvalidOperationException("変更前の描画が安定しません。元のシーンを維持しました。");
                }
                string winnerFolder=null,winnerId="元の配置";
                int chosen=0,held=0;
                var folders=new List<string>();
                var qualified=new List<(string scene,string folder,string id,int adopted,int rejected,Policy.Score score,int number,bool approximate)>();
                int tested=0;
                int selected=0;
                var vetoed=new HashSet<int>();
                for(int index=0;index<maxTrials;index++)
                {
                    var trial=loop?.Next();
                    if(loop!=null && trial==null)break;
                    gene=trial?.Plan??default;
                    var v=trial==null?variants[index]:gene.Variant;
                    caseName="Case"+(index+1).ToString("D2");tested++;
                    layoutBytes=0;applied=0;
                    bool eligible=false;
                    Policy.Score score=default;
                    dir=MakeFolder(rootDir,caseName);folders.Add(dir);
                    accepted=first;newlyCreatedLods.Clear();adopted=0;rejected=0;
                    log.AppendLine().AppendLine("==== "+caseName+"   "+(trial?.Description??v.ToString())+" ====");
                    try
                    {
                        ApplyCase(v);
                        if(adopted==0){log.AppendLine("変更なし");continue;}
                        Open(accepted);
                        var changed=qa.Take("組合せ "+caseName);
                        bool approximate=newlyCreatedLods.Count>0;
                        var check=qa.Compare(original,changed,o.Profile,approximate);
                        qa.Proof(ProofFolder("Combined"),original,changed,check);
                        log.AppendLine("共通視点   "+check);
                        if(!check.Passed)continue;
                        if(hdr!=null && !SDQuality.SameHdr(bright,hdr.Take("HDR 比較 "+caseName,true)))
                        {log.AppendLine("不採用   HDR の色または深度に差があります。");continue;}
                        var repeat=qa.Take("組合せを再確認 "+caseName);
                        if(!qa.Compare(changed,repeat,0,false).Passed)
                        {log.AppendLine("不採用   再描画時に差が出ました。");continue;}
                        score=Policy.Compare(times,controlTimes,qa.Benchmark("組合せ B"),qa.Benchmark("組合せ B2"));
                        log.AppendLine(Describe(score,qa));
                        if(score.Uncertain)log.AppendLine("時間のばらつき大   高速化の根拠には使用しません。");
                        if(!score.Valid || ((o.Evolving || o.Timing) && score.Worse) || (o.RequireGain && !score.Improved))
                        {log.AppendLine("不採用   組合せの時間条件を満たしません。");continue;}
                        if(!extra.Verify(log,out var profiles))continue;
                        book.Add(tested,caseName,accepted,dir,score,layoutBytes,profiles);
                        qualified.Add((accepted,dir,caseName,adopted,rejected,score,tested,approximate));
                        eligible=true;
                    }
                    catch(OperationCanceledException){throw;}
                    catch(Exception ex){log.AppendLine("組合せを保留   "+ex.Message);Debug.LogWarning("Teleology "+caseName+"   "+ex);}
                    finally
                    {
                        if(loop!=null)
                        {
                            loop.Feedback(trial,eligible,score,applied,layoutBytes,o.Budget);
                            log.AppendLine($"検査済み {loop.Count} 案   適格な特性区分 {loop.Cells}   最大世代 {loop.Depth}");
                            Write(rootDir+"/Evolution.tsv",loop.Table);
                        }
                        Write(rootDir+"/Build.txt",log.ToString());
                    }
                }
                string staged=rootDir+"/Verification.unity",world=rootDir+"/World.unity";
                while(qualified.Count!=0)
                {
                    int best=0;
                    for(int i=1;i<qualified.Count;i++)
                        if(book.Prefer(qualified[i].number,qualified[best].number))best=i;
                    var item=qualified[best];qualified.RemoveAt(best);
                    string expected=Snapshot(Open(item.scene));
                    var final=Copy(item.scene,staged);
                    if(Snapshot(final)!=expected)throw new InvalidOperationException("最終シーンの参照に差があります。");
                    var saved=qa.Take("最終シーンを再確認");
                    var last=qa.Compare(original,saved,o.Profile,item.approximate);
                    log.AppendLine("最終比較   "+item.id+"   "+last);
                    bool highRange=hdr==null || SDQuality.SameHdr(bright,hdr.Take("HDR 最終比較",true));
                    if(!highRange)log.AppendLine("最終 HDR 描画に差があるため次の候補を確認します。");
                    bool timeConfirmed=true;
                    if((o.Timing || o.RequireGain || o.Evolving) && last.Passed && highRange)
                    {
                        Open(first);var a=qa.Benchmark("再測定 A");
                        Open(staged);var b=qa.Benchmark("再測定 B");var b2=qa.Benchmark("再測定 B2");
                        Open(first);var a2=qa.Benchmark("再測定 A2");
                        Open(staged);
                        var retest=Policy.Compare(a,a2,b,b2);
                        timeConfirmed=retest.Valid && !retest.Worse && (!o.RequireGain || retest.Improved);
                        log.AppendLine("ABBA 再測定   "+Describe(retest,qa));
                        if(timeConfirmed)
                        {
                            var confirm=qa.Take("再測定後の表示");
                            timeConfirmed=qa.Compare(original,confirm,o.Profile,item.approximate).Passed &&
                                (hdr==null || SDQuality.SameHdr(bright,hdr.Take("再測定後の HDR",true)));
                        }
                    }
                    if(last.Passed && highRange && timeConfirmed && extra.Verify(log,out _) && (holdout==null || holdout.Verify(log)))
                    {
                        selected=item.number;winnerFolder=item.folder;winnerId=item.id;
                        chosen=item.adopted;held=item.rejected;
                        break;
                    }
                    vetoed.Add(item.number);
                    caseName=item.id;
                    if(!last.Passed)qa.Proof(ProofFolder("Rejected"),original,saved,last);
                    Open(first);
                    if(!AssetDatabase.DeleteAsset(staged))throw new IOException("最終シーンの差し戻しに失敗しました。");
                }
                if(selected==0)Copy(first,staged);
                string validated=Snapshot(SceneManager.GetActiveScene());
                if(selected==0 && validated!=sourceState)throw new IOException("変更なしの複製と元シーンに差があります。");
                Open(first);
                string error=AssetDatabase.MoveAsset(staged,world);
                if(!string.IsNullOrEmpty(error))throw new IOException("検査済みシーンを保存できません。"+error);
                var savedWorld=Open(world);
                if(Snapshot(savedWorld)!=validated)throw new IOException("移動後の参照に差があります。");
                RestoreSelection(savedWorld);
                var links=new HashSet<string>(AssetDatabase.GetDependencies(world,true),StringComparer.Ordinal);
                var retained=book.Export(world,selected,vetoed,log);
                foreach(string tmp in checkpoints)
                    if(!links.Contains(tmp) && !retained.Contains(tmp) && !AssetDatabase.DeleteAsset(tmp))log.AppendLine("中間シーンが残っています   "+tmp);
                foreach(string path in folders)
                    if(path!=winnerFolder && !retained.Contains(path) && !retained.Any(x=>x.StartsWith(path+"/",StringComparison.Ordinal)) && !links.Any(x=>x.StartsWith(path+"/",StringComparison.Ordinal)) &&
                       !AssetDatabase.DeleteAsset(path))log.AppendLine("中間データが残っています   "+path);
                if(loop!=null)Write(rootDir+"/Evolution.tsv",loop.FinalTable(selected,vetoed));
                if(loop!=null && o.Remember)
                {
                    log.AppendLine(vetoed.Count>0?"最終検査で保留あり。今回の履歴は引き継ぎません。":SDLocalHistory.Save(loop,historyScope));
                }
                string summary=$"{tested} 案を検査   選択 {winnerId}   採用 {chosen} 段階"+
                    (chosen==0?"   変更なし":$"   選択案内で保留 {held} 段階");
                if(loop!=null)summary+=$"\n最大 {loop.Depth} 世代   特性 {loop.Cells} 区分   試行記録 Evolution.tsv";
                log.AppendLine().AppendLine(summary).AppendLine(world);
                Write(rootDir+"/Build.txt",log.ToString());
                return summary+"\n"+world+"\n採否は同じフォルダーの Build.txt を確認してください。";
            }
            catch(Exception ex)
            {
                RestoreSelection(Open(source));
                log.AppendLine("未完了。元のシーンに戻りました。   "+ex.Message);
                Write(rootDir+"/Build.txt",log.ToString());throw;
            }
            finally{EditorUtility.ClearProgressBar();}
        }
    }
}
#endif
