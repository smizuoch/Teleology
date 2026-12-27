#if UNITY_EDITOR && UNITY_6000_0_OR_NEWER
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object=UnityEngine.Object;

namespace Teleology
{
    public sealed class SDBatchBakeWindow : EditorWindow
    {
        GameObject walls;
        bool includeWalls,enableMain,confirm;
        string message;
        Vector2 scroll;
        Report preview;
        DrawWindow.PreviewStamp stamp;
        const string Menu="Tools/Teleology/Bake Occlusion";
        const string Prefix=DrawWindow.Base+"/";

        [MenuItem(Menu)]
        static void Open()
        {
            var w=GetWindow<SDBatchBakeWindow>("Bake Occlusion");
            w.minSize=new Vector2(425,395);
            w.ResetScan();
        }
        void ResetScan() {preview=null;confirm=false;}
        void OnHierarchyChange() {ResetScan();Repaint();}

        sealed class Report
        {
            internal string Signature;
            internal int Existing,MainOff,OtherOff,CameraOn;
            internal readonly List<MeshRenderer> Generated=new List<MeshRenderer>();
            internal readonly List<MeshRenderer> Proposed=new List<MeshRenderer>();
            internal readonly List<Camera> Main=new List<Camera>();
            internal string Summary() =>
                $"対象 Renderer   {Generated.Count:N0}\n既存の静的遮蔽物   {Existing:N0}    新しい候補   {Proposed.Count:N0}\n"+
                $"シーン内カメラの遮蔽設定   ON {CameraOn}   OFF {MainOff+OtherOff} （MainCamera は {MainOff}）";
        }

        static readonly string[] Materials={"Instance_","Moving_","Expansion_","ExpansionMoving_","Resident_","HiZ_","Wall_","WallSource_","SD_"};
        static readonly string[] Meshes={"Packed_","SD_Exact","SD_Far","SD_Building"};
        static bool GeneratedAsset(Object asset,string[] prefixes)
        {
            string path=AssetDatabase.GetAssetPath(asset);
            if(!path.StartsWith(Prefix,StringComparison.Ordinal))return false;
            string file=Path.GetFileName(path);
            foreach(string prefix in prefixes)if(file.StartsWith(prefix,StringComparison.Ordinal))return true;
            return false;
        }
        static bool GeneratedRenderer(MeshRenderer r)
        {
            var mat=r.sharedMaterial;
            if(!mat || !mat.shader) return false;
            foreach(var slot in r.sharedMaterials)
                if(slot && slot.shader && GeneratedAsset(slot,Materials))return true;
            var f=r.GetComponent<MeshFilter>();
            return f && f.sharedMesh && GeneratedAsset(f.sharedMesh,Meshes);
        }

        static bool StableSurface(MeshRenderer r,HashSet<Renderer> lodMembers)
        {
            if(lodMembers.Contains(r) || r.shadowCastingMode==ShadowCastingMode.ShadowsOnly ||
               r.HasPropertyBlock() || r.additionalVertexStreams || r.sharedMaterials.Length!=1) return false;
            var f=r.GetComponent<MeshFilter>();
            if(!f || !f.sharedMesh || f.sharedMesh.subMeshCount!=1 ||
                f.sharedMesh.GetTopology(0)!=MeshTopology.Triangles || f.sharedMesh.blendShapeCount!=0) return false;
            if(!SDOccPanels.SafeMaterial(r.sharedMaterial) || r.enlightenVertexStream || r.isPartOfStaticBatch ||
                !(r.localToWorldMatrix.determinant>1e-8f) || !float.IsFinite(r.localToWorldMatrix.determinant) ||
                !SDOccPanels.Encloses(r,f.sharedMesh.bounds))return false;
            for(Transform t=r.transform;t;t=t.parent)
            {
                if(t.CompareTag("EditorOnly") || t.GetComponent<Rigidbody>() || t.GetComponent<Joint>() ||
                   t.GetComponent<LODGroup>()) return false;
                foreach(var c in t.GetComponents<Component>()) if(!c || c is Behaviour) return false;
            }
            return true;
        }

        static Report Scan(Scene scene,GameObject parent)
        {
            var roots=scene.GetRootGameObjects();
            var rep=new Report();
            var lod=SDOccPanels.Lods(scene);
            foreach(var go in roots)
            {
                foreach(var cam in go.GetComponentsInChildren<Camera>(true))
                {
                    if(cam.useOcclusionCulling) rep.CameraOn++;
                    else if(cam.CompareTag("MainCamera")) {rep.MainOff++;rep.Main.Add(cam);}
                    else rep.OtherOff++;
                }
            }
            foreach(var go in roots)
            {
                foreach(var t in go.GetComponentsInChildren<Terrain>())
                    if(t.enabled && GameObjectUtility.AreStaticEditorFlagsSet(t.gameObject,StaticEditorFlags.OccluderStatic)) rep.Existing++;
                foreach(var r in go.GetComponentsInChildren<MeshRenderer>())
                {
                    if(!r.enabled || r.forceRenderingOff || r.CompareTag("EditorOnly")) continue;
                    bool generated=GeneratedRenderer(r);
                    if(generated) rep.Generated.Add(r);
                    var flags=GameObjectUtility.GetStaticEditorFlags(r.gameObject);
                    if((flags&StaticEditorFlags.OccluderStatic)!=0) {rep.Existing++; continue;}
                    if(generated || !parent || !r.transform.IsChildOf(parent.transform)) continue;
                    const StaticEditorFlags hint=StaticEditorFlags.BatchingStatic|StaticEditorFlags.ContributeGI|StaticEditorFlags.OccludeeStatic;
                    if((flags&hint)==0 || !StableSurface(r,lod)) continue;
                    rep.Proposed.Add(r);
                }
            }
            rep.Signature=string.Join("\n",rep.Proposed.Select(x=>"wall|"+WorldShaders.Location(x.transform))
                .Concat(rep.Generated.Select(x=>"target|"+WorldShaders.Location(x.transform)))
                .Concat(rep.Main.Select(x=>"camera|"+WorldShaders.Location(x.transform))));
            return rep;
        }

        static Scene Ready()
        {
            DrawWindow.Check(true);
            var s=SceneManager.GetActiveScene();
            if(!s.path.StartsWith(Prefix,StringComparison.Ordinal))
                throw new InvalidOperationException("Assets/TeleologyBuilds 内の変換済みシーンを開いてください。");
            return s;
        }
        static bool HasPvs(string path) => AssetDatabase.GetDependencies(path,false).Any(p=>
            Path.GetFileName(p).Equals("OcclusionCullingData.asset",StringComparison.OrdinalIgnoreCase) ||
            AssetDatabase.GetMainAssetTypeAtPath(p)?.Name=="OcclusionCullingData");

        // CopyAsset can retain a reference to the source scene's existing PVS.
        // Unlink only the copy; never invoke Clear() on a shared asset.
        static Scene Isolate(Scene copy,string output,string original)
        {
            if(!HasPvs(output) && StaticOcclusionCulling.umbraDataSize<=0) return copy;
            var prop=typeof(StaticOcclusionCulling).GetProperty("occlusionCullingSettings",BindingFlags.Static|BindingFlags.NonPublic);
            var settings=prop?.GetValue(null,null) as Object;
            const string fail="既存の遮蔽データを安全に分離できないためベイクを中止しました。";
            if(!settings) throw new InvalidOperationException(fail);
            using(var so=new SerializedObject(settings))
            {
                var data=so.FindProperty("m_OcclusionCullingData");
                if(data==null || data.propertyType!=SerializedPropertyType.ObjectReference ||
                   !data.objectReferenceValue) throw new InvalidOperationException(fail);
                data.objectReferenceValue=null;
                so.ApplyModifiedPropertiesWithoutUndo();
            }
            copy=DrawWindow.SaveCopy(copy,output,original);
            if(copy.path!=output || HasPvs(output) || StaticOcclusionCulling.umbraDataSize>0)
                throw new InvalidOperationException(fail);
            return copy;
        }

        static string Bake(Report preview,GameObject walls,bool main)
        {
            Scene src=Ready();
            if(walls && walls.scene!=src) throw new InvalidOperationException("もう一度解析してください。");
            string original=src.path;
            var wallRef=walls ? new HiZProbe.Ref(walls,src) : null;
            string dir=DrawWindow.NewFolder("NativeBake");
            string output=dir+"/"+src.name+"_PVS.unity";
            try
            {
                var copy=SDAutoBuild.Copy(original,output);
                if(copy.path!=output || SceneManager.GetActiveScene()!=copy || SceneManager.sceneCount!=1)
                    throw new InvalidOperationException("ベイク先のシーンを確認できません。");
                copy=Isolate(copy,output,original);
                var plan=Scan(copy,wallRef?.Resolve(copy));
                if(plan.Generated.Count==0 || plan.Proposed.Count+plan.Existing==0 ||
                    preview.Summary()!=plan.Summary() || preview.Signature!=plan.Signature)
                    throw new InvalidOperationException("複製後の対象数を確認できません。再解析してください。");
                foreach(var r in plan.Proposed)
                {
                    var go=r.gameObject;
                    GameObjectUtility.SetStaticEditorFlags(go,GameObjectUtility.GetStaticEditorFlags(go)|StaticEditorFlags.OccluderStatic);
                    Builder.Record(go);
                }
                foreach(var r in plan.Generated)
                {
                    if(!r.allowOcclusionWhenDynamic) {r.allowOcclusionWhenDynamic=true;Builder.Record(r);}
                }
                if(main) foreach(var cam in plan.Main) {cam.useOcclusionCulling=true;Builder.Record(cam);}
                copy=DrawWindow.SaveCopy(copy,output,original);
                if(HasPvs(output) || StaticOcclusionCulling.umbraDataSize>0)
                    throw new InvalidOperationException("ベイク前に既存の遮蔽データが再接続されたため中止しました。");
                if(!StaticOcclusionCulling.Compute()) throw new InvalidOperationException("遮蔽のベイクが失敗、または中止されました。");
                copy=DrawWindow.SaveCopy(copy,output,original);
                int bytes=StaticOcclusionCulling.umbraDataSize;
                var check=Scan(copy,null);
                if(copy.path!=output || bytes<=0 || !HasPvs(output) || check.Generated.Count!=plan.Generated.Count ||
                   check.Generated.Any(r=>!r.allowOcclusionWhenDynamic) || check.Existing!=plan.Existing+plan.Proposed.Count ||
                   (main && check.MainOff>0))
                    throw new InvalidOperationException("保存後の遮蔽データや Renderer 設定を確認できません。");
                string text=$"ベイク済み   {bytes:N0} bytes\n{check.Summary()}\n入力   {original}\n出力   {output}\n"+
                    $"Smallest Occluder   {StaticOcclusionCulling.smallestOccluder}   Smallest Hole   {StaticOcclusionCulling.smallestHole}\n"+
                    "ベイクの完了と設定を確認しました。削減される描画数はカメラと遮蔽状況によって変わります。";
                SDAutoBuild.Write(dir+"/NativeBake.txt",text);
                return text;
            }
            catch
            {
                if(!StaticOcclusionCulling.isRunning && SceneManager.GetActiveScene().path==output)
                    EditorSceneManager.OpenScene(original,OpenSceneMode.Single);
                throw;
            }
        }

        void OnGUI()
        {
            scroll=EditorGUILayout.BeginScrollView(scroll);
            GUILayout.Label("Unity 標準の遮蔽ベイク",EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("変換済みシーンをさらに複製し、静的遮蔽物から可視性データを生成します。カメラで Occlusion Culling が有効なら、完全に隠れた Renderer の描画命令と頂点処理を省ける場合があります。",MessageType.Info);
            EditorGUI.BeginChangeCheck();
            includeWalls=EditorGUILayout.ToggleLeft("指定階層から静的な壁を追加検出する",includeWalls);
            if(includeWalls)
            {
                walls=(GameObject)EditorGUILayout.ObjectField("壁の親",walls,typeof(GameObject),true);
                EditorGUILayout.HelpBox("標準の不透明材質と Batching Static、Contribute GI、Occludee Static のいずれかを確認します。扉や外部から表示を切り替える物を含めないでください。",MessageType.Warning);
            }
            enableMain=EditorGUILayout.ToggleLeft("複製内の MainCamera タグのカメラでも遮蔽を有効化",enableMain);
            if(EditorGUI.EndChangeCheck()) {ResetScan();message=null;}
            if(GUILayout.Button("対象を解析"))
            {
                ResetScan();message=null;
                try
                {
                    var scene=Ready();
                    if(includeWalls && (!walls || walls.scene!=scene)) throw new InvalidOperationException("同じシーンの壁の親を指定してください。");
                    stamp=new DrawWindow.PreviewStamp(scene);
                    preview=Scan(scene,includeWalls ? walls : null);
                }
                catch(Exception ex){message=ex.Message;}
            }
            if(preview!=null)
            {
                EditorGUILayout.HelpBox(preview.Summary(),MessageType.Info);
                if(preview.Generated.Count==0) GUILayout.Label("対象の Teleology 生成物がありません。");
                else if(preview.Proposed.Count+preview.Existing==0) GUILayout.Label("Occluder Static を設定するか、壁の追加検出を使ってください。");
                else
                {
                    if(preview.Proposed.Count>0 && GUILayout.Button("壁の候補を Hierarchy で選択"))
                        Selection.objects=preview.Proposed.Select(r=>(Object)r.gameObject).ToArray();
                    EditorGUILayout.HelpBox("現在のシーンのベイク設定を使用します。完了まで Editor が応答を待つ場合があります。Blueprint ID は複製元と共通の場合があります。",MessageType.Warning);
                    confirm=EditorGUILayout.ToggleLeft("遮蔽物は常に表示される固定物です",confirm);
                    using(new EditorGUI.DisabledScope(!confirm))
                    if(GUILayout.Button("別シーンに複製してベイク",GUILayout.Height(30)))
                    {
                        try {stamp.Verify();message=Bake(preview,includeWalls ? walls : null,enableMain);Debug.Log(message);}
                        catch(Exception ex){message=ex.Message;Debug.LogException(ex);}
                        ResetScan();
                    }
                }
            }
            if(!string.IsNullOrEmpty(message)) EditorGUILayout.HelpBox(message,MessageType.None);
            EditorGUILayout.EndScrollView();
        }
    }
}
#endif
