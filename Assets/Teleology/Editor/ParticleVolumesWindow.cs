#if UNITY_EDITOR && UNITY_6000_0_OR_NEWER
using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace Teleology
{
    public sealed class ParticleVolumesWindow : EditorWindow
    {
        const string Listing="https://redsim.github.io/vpmlisting/";
        GameObject scope;
        MeshRenderer wall;
        bool limit, useWall, safe, stable;
        string preview,status;
        DrawWindow.PreviewStamp stamp;
        bool found;
        Vector2 scroll;

        [MenuItem("Tools/Teleology/GPU Particle Volumes")]
        internal static void Open()
        {
            var w=GetWindow<ParticleVolumesWindow>("GPU Particle Volumes");
            w.minSize=new Vector2(475,465);
            w.scope=Selection.activeGameObject;
            w.limit=w.useWall=false;
            w.ResetPlan();
        }
        internal static bool IsConverted(Material m)=>m && m.shader &&
            (m.shader.name==ParticleVolumes.Output+"Simple" || m.shader.name==ParticleVolumes.Output+"Simple Additive");
        internal static bool IsParticle(Material m)=>m && m.shader &&
            (IsConverted(m) || m.shader.name.StartsWith(ParticleVolumes.Original,StringComparison.Ordinal));

        void ResetPlan() {preview=status=null; found=safe=false;}
        static void Locate(string label,string guid)
        {
            var path=AssetDatabase.GUIDToAssetPath(guid);
            using(new EditorGUI.DisabledScope(string.IsNullOrEmpty(path)))
                if(GUILayout.Button(label)) EditorGUIUtility.PingObject(AssetDatabase.LoadAssetAtPath<GameObject>(path));
        }
        void OnGUI()
        {
            scroll=EditorGUILayout.BeginScrollView(scroll);
            GUILayout.Label("GPU Particle Volumes 1.1.0    /    Windows DX11",EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("公式 Simple と Simple Additive の 4 頂点を 1 粒子 1 点に変換します。左右で中心が一致する場合はマスクと VRCLV 受光を共有します。Manager と既存の Udon は維持します。追加 Udon は 0 です。",MessageType.Info);
            EditorGUILayout.BeginHorizontal();
            if(GUILayout.Button("公式 VPM 一覧を開く")) Application.OpenURL(Listing);
            Locate("Dust を表示",ParticlePreview.Dust);
            Locate("Glowing Particles を表示",ParticlePreview.Glow);
            EditorGUILayout.EndHorizontal();
            if(GUILayout.Button("公式 2 種の画像テストを実行（別フォルダーに保存）"))
            {
                ResetPlan();
                try {CheckPlatform(); status=ParticlePreview.Run();}
                catch(Exception ex){status=ex.Message;Debug.LogException(ex);}
            }
            EditorGUI.BeginChangeCheck();
            stable=EditorGUILayout.ToggleLeft("頂点順の変更が確認された場合のみ粒子 ID を保存（1 点 +4 B）",stable);
            limit=EditorGUILayout.ToggleLeft("選択した親とその子に限定（OFF でシーン全体）",limit);
            if(limit) scope=(GameObject)EditorGUILayout.ObjectField("対象の親",scope,typeof(GameObject),true);
            useWall=EditorGUILayout.ToggleLeft("固定された不透明な Cube で粒子を遮蔽する",useWall);
            if(useWall)
            {
                wall=(MeshRenderer)EditorGUILayout.ObjectField("固定壁",wall,typeof(MeshRenderer),true);
                EditorGUILayout.HelpBox("同じ Layer で常に表示される壁を指定します。動く壁や表示切り替えを行う壁には使えません。複数の壁には変換後に Hi-Z Probe が使えます。",MessageType.Warning);
            }
            if(EditorGUI.EndChangeCheck()) ResetPlan();
            if(GUILayout.Button("粒子を解析する",GUILayout.Height(27)))
            {
                ResetPlan();
                try
                {
                    var p=Analyze();
                    stamp=new DrawWindow.PreviewStamp(SceneManager.GetActiveScene());
                    preview=p.Summary;
                    found=p.Count!=0;
                }
                catch(Exception ex){status=ex.Message;}
            }
            if(preview!=null) EditorGUILayout.HelpBox(preview,MessageType.None);
            EditorGUILayout.HelpBox("複製にも同じ Blueprint ID が残ります。外部からのメッシュ・材質の差し替え、元材質を直接操作する Udon は要確認です。Hierarchy 内の非表示の対象も含みます。実機では GPU によって遅くなることもあります。",MessageType.Warning);
            safe=EditorGUILayout.ToggleLeft("参照関係を確認し、別シーンで試す",safe);
            using(new EditorGUI.DisabledScope(!found || !safe))
                if(GUILayout.Button("別シーンに変換",GUILayout.Height(32)))
                {
                    try {status=ConvertCopy();}
                    catch(Exception ex){status=ex.Message;Debug.LogException(ex);}
                    found=safe=false;
                }
            if(status!=null) EditorGUILayout.HelpBox(status,MessageType.Info);
            EditorGUILayout.EndScrollView();
        }
        static void CheckPlatform()
        {
            DrawWindow.Check(true);
            if(SystemInfo.graphicsDeviceType!=GraphicsDeviceType.Direct3D11 ||
               SystemInfo.graphicsShaderLevel<50 || !SystemInfo.supportsGeometryShaders ||
               EditorUserBuildSettings.activeBuildTarget!=BuildTarget.StandaloneWindows64)
                throw new InvalidOperationException("Windows x64、DX11、Shader Model 5.0、Geometry Shader が必要です。");
        }
        ParticleVolumes Analyze()
        {
            CheckPlatform();
            if(limit && !scope) throw new InvalidOperationException("対象の親を指定してください。");
            if(useWall && !wall) throw new InvalidOperationException("固定壁を指定してください。");
            return ParticleVolumes.Scan(SceneManager.GetActiveScene(),limit ? scope : null,useWall ? wall : null,stable);
        }
        string ConvertCopy()
        {
            stamp.Verify();
            var verify=Analyze();
            if(verify.Count==0 || verify.Summary!=preview)
                throw new InvalidOperationException("解析時から対象が変わりました。もう一度解析してください。");
            Scene src=SceneManager.GetActiveScene();
            var rootRef=limit ? new HiZProbe.Ref(scope,src) : null;
            var wallRef=useWall ? new HiZProbe.Ref(wall.gameObject,src) : null;
            string origin=src.path,dir=DrawWindow.NewFolder("Particles");
            string path=dir+"/Particles.unity";
            return DrawWindow.WithCopy(origin,path,dir,copy=>
            {
                GameObject root=rootRef?.Resolve(copy);
                var blocker=wallRef?.Resolve(copy).GetComponent<MeshRenderer>();
                if(useWall && !blocker) throw new InvalidOperationException("複製した固定壁を参照できません。");
                var plan=ParticleVolumes.Scan(copy,root,blocker,stable);
                if(plan.Summary!=preview) throw new InvalidOperationException("複製の解析結果が元シーンと異なります。");
                plan.Apply(dir);
                var saved=DrawWindow.SaveCopy(copy,path,origin);
                root=rootRef?.Resolve(saved);
                blocker=wallRef?.Resolve(saved).GetComponent<MeshRenderer>();
                string log=dir+"/ParticleReport.txt";
                File.WriteAllText(log,"Teleology  /  GPU Particle Volumes 1.1.0\nSource  "+origin+"\nCopy  "+path+
                    "\nUnity  "+Application.unityVersion+"\n固定壁  "+(blocker ? blocker.name : "なし")+
                    "\n"+plan.Summary+"\n元の Blueprint ID を引き継ぎます。公開前に Build & Test で両眼とマスクを確認してください。");
                AssetDatabase.ImportAsset(log);
                if(limit) scope=root;
                if(useWall) wall=blocker;
                return $"変換完了   {plan.Count} 件\n{path}\n比較には元のシーンを開き直してください。";
            });
        }
    }
}
#endif
