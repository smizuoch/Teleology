#if UNITY_EDITOR && UNITY_6000_0_OR_NEWER
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Target=Teleology.SDAutoPlan.Target;
using Score=Teleology.SDTrialPolicy.Score;

namespace Teleology
{
    internal sealed class SDGeometryTrial
    {
        internal delegate bool Stage(string folder,string path,out string message);
        static readonly Strategy[] Routes={Strategy.Packed,Strategy.Native,Strategy.Moving,Strategy.Resident,Strategy.Expansion};
        readonly HashSet<Strategy> available=new HashSet<Strategy>();
        Strategy current=Strategy.Packed;
        string[] cohort;
        Score score;
        long bytes;
        bool competing;
        internal long ChosenBytes{get;private set;}
        internal void Record(long value,Score result){bytes=value;score=result;}

        internal static Target[] Slice(Target[] targets,int half)
        {
            var groups=targets.GroupBy(t=>t.Mesh).ToArray();
            if(groups.Length<2 || half<0 || half>1)return Array.Empty<Target>();
            return groups.Where((_,i)=>i%2==half).SelectMany(g=>g).ToArray();
        }

        internal bool Compete(string folder,string accepted,Stage stage,StringBuilder log,out string path,out string message)
        {
            string winner=null;
            Score best=default;
            var folders=new List<string>();
            path=accepted;message=null;ChosenBytes=0;
            available.Clear();cohort=null;competing=true;
            bool finished=false;
            try
            {
                log.AppendLine("描画方式の比較   Original = 1.000   改善が不確かな場合は変更なし");
                foreach(var route in Routes)
                {
                    if(route!=Strategy.Packed && !available.Contains(route))
                    {
                        log.AppendLine($"方式 {route}   条件を満たす群なし");
                        continue;
                    }
                    current=route;score=default;bytes=0;
                    var name=route.ToString();
                    var sub=AssetDatabase.GUIDToAssetPath(AssetDatabase.CreateFolder(folder,name));
                    if(sub!=folder+"/"+name)throw new IOException("比較用の保存先を作成できません。");
                    folders.Add(sub);
                    var candidate=sub+"/Trial.unity";
                    log.AppendLine("方式   "+name);
                    try
                    {
                        bool ok=stage(sub,candidate,out var detail);
                        log.AppendLine($"方式 {name}   {detail??"該当なし"}   "+(score.Valid?$"比率 {score.Ratio:F4}   誤差 {score.Noise:F4}":"有効な速度スコアなし"));
                        if(!ok || !score.Improved || !score.Beats(best))continue;
                        winner=sub;best=score;ChosenBytes=bytes;path=candidate;
                        message=$"{name}   {detail}   Original 比 {score.Ratio:F4}";
                    }
                    catch(OperationCanceledException){throw;}
                    catch(Exception ex){log.AppendLine($"方式 {name} を保留   {ex.GetType().Name}   {ex.Message}");}
                }
                if(winner==null)message="Original   画質・速度の条件を満たす改善なし";
                SDAutoBuild.Open(path);
                finished=true;
                return winner!=null;
            }
            finally
            {
                current=Strategy.Packed;cohort=null;competing=false;
                if(!finished)
                {
                    ChosenBytes=0;
                    SDAutoBuild.Open(accepted);
                }
                foreach(var sub in folders)
                    if((!finished || sub!=winner) && !AssetDatabase.DeleteAsset(sub))
                        log.AppendLine("比較用データを消去できませんでした   "+sub);
            }
        }

        static bool Supported(string name)
        {
            var shader=Shader.Find(name);
            return shader && shader.isSupported && !ShaderUtil.ShaderHasError(shader);
        }
        static bool Eligible(Strategy route,Entry[] items,Builder.ProxyMetrics metrics)
        {
            if(route==Strategy.Packed)return true;
            var e=items[0];
            if(items.Any(item=>item.Mesh!=e.Mesh || item.Mat!=e.Mat || item.R.GetComponentInParent<Canvas>()))return false;
            if(route==Strategy.Native)
                return SystemInfo.supportsInstancing && !e.Mat.enableInstancing && WorldShaders.NativeGuard(e.Mat,true)==null &&
                    !items.Any(item=>WorldShaders.ProbeRisk(item.R,item.Mat)) && NativeMaterials.Supports(e.Mat);
            if(EditorUserBuildSettings.activeBuildTarget!=BuildTarget.StandaloneWindows64 ||
                !e.Mesh.HasVertexAttribute(VertexAttribute.Position) || e.Mesh.GetVertexAttributeDimension(VertexAttribute.Position)!=3 ||
                e.V>30000 || e.I>180000 || !float.IsFinite(e.Mesh.bounds.extents.sqrMagnitude) || e.Mesh.bounds.extents.sqrMagnitude<=0)
                return false;
            if(route==Strategy.Moving)return SystemInfo.supportsInstancing && Supported(Planner.MovingShader);
            if(items.Length>Math.Min(256,SystemInfo.maxTextureSize) || !SystemInfo.SupportsTextureFormat(TextureFormat.RGBAFloat))return false;
            if(route==Strategy.Resident)
                return Supported(Planner.ShaderName) && (long)metrics.Vertices(e.Mesh,e.Solid)*items.Length<=60000;
            return route==Strategy.Expansion && SystemInfo.graphicsDeviceType==GraphicsDeviceType.Direct3D11 &&
                SystemInfo.supportsGeometryShaders && SystemInfo.graphicsShaderLevel>=50 && Supported(Planner.ExpansionShader) &&
                Planner.Packets(e)*items.Length<=60000 && (e.I/3+Planner.FacesPerRow-1)/Planner.FacesPerRow<=SystemInfo.maxTextureSize;
        }

        static long SavedBytes(string folder)
        {
            long total=0;
            foreach(var guid in AssetDatabase.FindAssets("t:Mesh",new[]{folder}))
            {
                var mesh=AssetDatabase.LoadAssetAtPath<Mesh>(AssetDatabase.GUIDToAssetPath(guid));
                if(!mesh)throw new IOException("配置結果の Mesh を再読込できません。");
                total=checked(total+SDMeshOptimizer.BufferBytes(mesh));
            }
            foreach(var guid in AssetDatabase.FindAssets("t:Texture2D",new[]{folder}))
            {
                var tex=AssetDatabase.LoadAssetAtPath<Texture2D>(AssetDatabase.GUIDToAssetPath(guid));
                if(!tex || tex.format!=TextureFormat.RGBAFloat || tex.mipmapCount!=1)
                    throw new IOException("配置結果のテーブルを再読込できません。");
                total=checked(total+16L*tex.width*tex.height);
            }
            return total;
        }
        internal int Apply(SDAutoPlan p,Target[] targets,string folder,StringBuilder log)
        {
            if(competing)
            {
                var signature=targets.Select(t=>$"{t.Step}|{t.Group}|{t.Section}|{WorldShaders.Location(t.R.transform)}").ToArray();
                if(cohort==null)cohort=signature;
                else if(!cohort.SequenceEqual(signature))throw new InvalidOperationException("比較する対象または順序が変化しました。");
            }
            var plan=new Plan{Stereo=StereoMode.Shared};
            var storage=new Planner.Storage(false);
            long splitBytes=p.EstimatedBytes;
            int changed=0;
            foreach(var g in targets.Where(t=>t.Step==SDStep.Cluster).GroupBy(t=>t.Group))
            {
                var entries=g.Select(t=>t.Entry()).ToArray();
                if(competing && current==Strategy.Packed)
                    foreach(var route in Routes)
                        if(route!=Strategy.Packed && !available.Contains(route) && Eligible(route,entries,storage.Metrics))available.Add(route);
                var kind=Eligible(current,entries,storage.Metrics)?current:Strategy.Packed;
                if(kind==current)changed++;
                splitBytes-=storage.Charge(Strategy.Packed,entries,false);
                plan.Add(new Batch{Kind=kind,Items=entries,Bytes=storage.Charge(kind,entries,true)});
            }
            if(current!=Strategy.Packed && changed==0)return 0;
            long predicted=checked(plan.Bytes+splitBytes);
            if(splitBytes<0 || predicted>p.O.LayoutBudget || predicted>p.O.Budget)
                throw new InvalidOperationException($"配置の予算外   {predicted:N0} B");
            int split=0;
            foreach(var t in targets.Where(t=>t.Step==SDStep.Split))
            {
                var parts=SDArchitecture.TrySplit(t.R,folder,b=>p.Samples.Visible(b,t.R.gameObject.layer),
                    t.Section,p.Rates.Submit,p.Rates.Vertex,out var reason);
                log.AppendLine(t.Path+"   "+reason);
                if(parts==null)throw new InvalidOperationException("分割の再計算に差があります。");
                split++;
            }
            if(plan.Batches.Count!=0)new Builder(folder).Run(plan,false);
            long actual=SavedBytes(folder);
            log.AppendLine($"方式 {current}   適用 {changed} 群   統合・分割・テーブル   予測 {predicted:N0} B   保存後 {actual:N0} B   上限 {p.O.LayoutBudget:N0} B");
            if(actual!=predicted || actual>p.O.LayoutBudget || plan.Taken+plan.Native+split!=targets.Length)
                throw new InvalidOperationException("配置の容量または変更件数が見積もりと一致しません。");
            p.EstimatedBytes=actual;
            log.AppendLine(plan.Summary());
            return targets.Length;
        }
    }
}
#endif
