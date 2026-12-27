#if UNITY_EDITOR && UNITY_6000_0_OR_NEWER
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Teleology
{
    internal sealed partial class SDSettings
    {
        public bool GPV, GPVStableIds, KeepCandidates;
        public bool CheckCameras=true, CheckMirrors=true;
        public GameObject ReplayRoot;
        public AnimationClip ReplayClip;
        public Texture2D AudioStart, AudioEnd;
        public int EstimatedHz=90;
    }

    internal static class SDSceneAudit
    {
        internal static string Sdk
        {
            get
            {
                try{return UnityEditor.PackageManager.PackageInfo.FindForAssetPath("Packages/com.vrchat.worlds/package.json")?.version??"unknown";}
                catch(Exception){return "unknown";}
            }
        }
        internal static string Scope(Scene scene,SDSettings o)
        {
            string id(UnityEngine.Object obj)
            {
                if(!obj || !EditorUtility.IsPersistent(obj))return "-";
                string asset=AssetDatabase.GetAssetPath(obj);
                string key=AssetDatabase.TryGetGUIDAndLocalFileIdentifier(obj,out string guid,out long file)?guid+"-"+file:asset;
                return key+"-"+AssetDatabase.GetAssetDependencyHash(asset);
            }
            var roots=scene.GetRootGameObjects();
            int mirrors=roots.Sum(g=>g.GetComponentsInChildren<MonoBehaviour>(true).Count(IsMirror));
            string path(GameObject g)=>g ? WorldShaders.Location(g.transform):"-";
            var fields=new object[]{"0.13.0-submit5",Sdk,EditorUserBuildSettings.activeBuildTarget,PlayerSettings.stereoRenderingPath,
                AssetDatabase.AssetPathToGUID(scene.path),AssetDatabase.GetAssetDependencyHash(scene.path),mirrors,
                roots.Sum(g=>g.GetComponentsInChildren<Camera>(true).Length),o.Resolution,o.ViewLimit,o.BudgetMiB,o.Profile,
                o.Minimum,o.Radius,o.Span,o.Measured,o.Timing,id(o.Exclude),o.CompareRoutes,o.SharedCopies,o.SampleCoverage,o.CheckMirrors,o.CheckCameras,o.GPV,o.GPVStableIds,
                o.Cluster,o.Split,o.Occlusion,o.AnalyzeNew,o.Mesh,o.Static,o.Particles,o.Alpha,o.RequireGain,
                id(o.ReplayClip),id(o.AudioStart),id(o.AudioEnd),path(o.Scope),path(o.ReplayRoot),path(o.Focus?o.Focus.gameObject:null)};
            return Hash128.Compute(string.Join("|",fields)).ToString();
        }
        internal static bool IsMirror(MonoBehaviour b)=>b && b.GetType().Name.EndsWith("MirrorReflection",StringComparison.OrdinalIgnoreCase);
        internal static (int count,long vertices,double reuse) Geometry(SDAutoPlan p)
        {
            var unique=new HashSet<Mesh>();
            int n=0;long total=0;
            foreach(var renderer in p.Targets.Keys)
                if(renderer && renderer.enabled && !renderer.forceRenderingOff && renderer.gameObject.activeInHierarchy &&
                    renderer.TryGetComponent<MeshFilter>(out var f) && f.sharedMesh)
                {
                    n++;unique.Add(f.sharedMesh);
                    total=checked(total+f.sharedMesh.vertexCount);
                }
            return (n,total,n==0?0:1-unique.Count/(double)n);
        }
        internal static void Append(SDAutoPlan p)
        {
            var notes=p.Notes;
            var geo=Geometry(p);
            notes.AppendLine($"探索入力   描画元 {geo.count}   頂点 {geo.vertices}   再利用 {geo.reuse:P1}   SDK {Sdk}");
            var roots=p.Scene.GetRootGameObjects();
            int hz=Mathf.Clamp(p.O.EstimatedHz,1,240),unknown=0,active=0;
            double samples=0;
            var seen=new HashSet<RenderTexture>();
            foreach(var root in roots)
            {
                foreach(var c in root.GetComponentsInChildren<Camera>(true))
                {
                    var rt=c.targetTexture;
                    if(!c.isActiveAndEnabled)continue;
                    active++;
                    if(!rt){unknown++;continue;}
                    int aa=c.allowMSAA?Math.Max(rt.antiAliasing,1):1;
                    double area=(double)rt.width*rt.height*Math.Max(1,rt.volumeDepth);
                    samples+=area*aa;
                    int layers=c.cullingMask;
                    int overlap=p.Targets.Keys.Count(r=>r && r.enabled && r.gameObject.activeInHierarchy &&
                        !r.forceRenderingOff && (layers&(1<<r.gameObject.layer))!=0);
                    notes.AppendLine($"追加 Camera   {WorldShaders.Location(c.transform)}   RT {rt.name}   {rt.width}×{rt.height}×{rt.volumeDepth}   MSAA {aa}   {(seen.Add(rt)?"初出":"共有")}   レイヤー対象 {overlap}");
                }
                foreach(var canvas in root.GetComponentsInChildren<Canvas>(true))CanvasReport(canvas,notes);
            }
            notes.AppendLine($"有効 Camera {active}   RT 実体 {seen.Count}   サイズ不明 {unknown}   RT のみ毎秒 {hz} 回なら {samples*hz/1e6:F2} Mサンプル。実更新回数・動的 RT は未測定。");
        }
        static void CanvasReport(Canvas canvas,StringBuilder notes)
        {
            int text=0,graphic=0,ray=0,decor=0,casters=0,dynamic=0;
            foreach(var b in canvas.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if(!b || !b.isActiveAndEnabled || b.GetComponentInParent<Canvas>()!=canvas)continue;
                var name=b.GetType().Name;
                if(name=="GraphicRaycaster"){casters++;continue;}
                bool label=name=="TextMeshProUGUI" || name=="Text" || name=="TMP_Text";
                if(!label && name!="Image" && name!="RawImage")continue;
                graphic++;
                if(label)text++;
                if(b.GetComponentInParent<Animator>() || b.GetComponentInParent<Animation>())dynamic++;
                using var so=new SerializedObject(b);
                if(so.FindProperty("m_RaycastTarget")?.boolValue!=true)continue;
                ray++;
                if(!b.GetComponentsInParent<MonoBehaviour>(true).Any(x=>x &&
                     x.GetType().GetInterfaces().Any(t=>t.Name=="IEventSystemHandler")))decor++;
            }
            notes.AppendLine($"Canvas   {WorldShaders.Location(canvas.transform)}   描画 {graphic}   文字 {text}   アニメ階層 {dynamic}   Raycaster {casters}   Raycast対象 {ray}（入力先要確認 {decor}）"+
                ((text>0 && text<graphic)||(dynamic>0 && dynamic<graphic)?"   更新頻度の違う部品が混在する可能性":"")+
                "   推定値。入力と階層は変更しません。");
        }
    }
}
#endif
