#if UNITY_EDITOR && UNITY_6000_0_OR_NEWER
using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace Teleology
{
    public sealed class DrawWindow : EditorWindow
    {
        internal const string Base="Assets/TeleologyBuilds";
        readonly Options options=new Options();
        Vector2 scroll;
        GameObject target;
        MeshRenderer wall;
        bool useWall,discover=true;
        WallData ReadWall() => discover ? WallData.Discover(target) : WallData.From(wall,target);
        static readonly string[] FollowModes={"固定","親を一緒に追従","個別に追従"};
        string summary, result, visibility, lvStatus;
        bool confirm;
        Plan plan;
        PreviewStamp stamp;
        static readonly string[] Labels={"Auto    容量と互換性で選択","Resident    行列テーブル","Packed    頂点を結合","Native    GPU Instancing"};
        void OnEnable(){titleContent=new GUIContent("Teleology");}
        [MenuItem("Tools/Teleology/Optimizer")]
        static void ShowPanel()
        {
            var w=GetWindow<DrawWindow>("Teleology");
            w.minSize=new Vector2(410,490);
            w.target=Selection.activeGameObject; w.ResetPlan();
        }
        void ResetPlan() {plan=null;summary=null;visibility=null;lvStatus=null;confirm=false;}
        void OnHierarchyChange() {ResetPlan();Repaint();}
        void OnSelectionChange() => Repaint();
        internal static void Check(bool requireSaved)
        {
            var s=SceneManager.GetActiveScene();
            if(EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling ||
                EditorApplication.isUpdating || Lightmapping.isRunning || StaticOcclusionCulling.isRunning || BuildPipeline.isBuildingPlayer)
                throw new InvalidOperationException("再生・ベイク・ビルド・コンパイルの終了後に実行してください。");
            if(GraphicsSettings.currentRenderPipeline)
                throw new InvalidOperationException("Built-in Render Pipeline 専用です。");
            if(SceneManager.sceneCount!=1 || !s.IsValid() || !s.isLoaded || EditorSceneManager.IsPreviewScene(s) ||
                (requireSaved && !s.path.StartsWith("Assets/",StringComparison.Ordinal)))
                throw new InvalidOperationException("Assets 内の保存済みシーンを 1 つだけ開いてください。");
            if(s.isDirty) throw new InvalidOperationException("開いているシーンを先に保存してください。");
        }
        internal static string NewFolder(string label)
        {
            if(!AssetDatabase.IsValidFolder(Base)) AssetDatabase.CreateFolder("Assets","TeleologyBuilds");
            string id=AssetDatabase.CreateFolder(Base,label+"_"+DateTime.Now.ToString("yyyyMMdd_HHmmss"));
            string path=AssetDatabase.GUIDToAssetPath(id);
            if(string.IsNullOrEmpty(id) || !path.StartsWith(Base+"/",StringComparison.Ordinal))
                throw new IOException("出力フォルダーを作成できません。");
            return path;
        }
        static void VerifyTarget(GameObject go)
        {
            if(!go || go.scene!=SceneManager.GetActiveScene() || EditorUtility.IsPersistent(go) ||
                EditorSceneManager.IsPreviewSceneObject(go))
                throw new InvalidOperationException("Hierarchy から対象の親を指定してください。");
        }
        internal readonly struct PreviewStamp
        {
            readonly Scene scene;
            readonly string path;
            readonly Hash128 dependencies;
            internal PreviewStamp(Scene source)
            {
                scene=source; path=scene.path;
                dependencies=string.IsNullOrEmpty(path) ? default : AssetDatabase.GetAssetDependencyHash(path);
            }
            internal void Verify()
            {
                if(scene!=SceneManager.GetActiveScene() || !scene.IsValid() || !scene.isLoaded || string.IsNullOrEmpty(path) ||
                   path!=scene.path || dependencies!=AssetDatabase.GetAssetDependencyHash(path))
                    throw new InvalidOperationException("解析時のシーンまたは参照アセットが変わりました。保存後に再解析してください。");
            }
        }

        internal static string WithCopy(string origin,string output,string folder,Func<Scene,string> build)
        {
            Check(true);
            string id=AssetDatabase.AssetPathToGUID(folder);
            if(SceneManager.GetActiveScene().path!=origin || string.IsNullOrEmpty(id) || !AssetDatabase.IsValidFolder(folder) ||
               !folder.StartsWith(Base+"/",StringComparison.Ordinal) || Path.GetDirectoryName(folder)?.Replace('\\','/')!=Base ||
               origin.StartsWith(folder+"/",StringComparison.OrdinalIgnoreCase) ||
               Path.GetDirectoryName(output)?.Replace('\\','/')!=folder || !output.EndsWith(".unity",StringComparison.OrdinalIgnoreCase) ||
               Directory.GetFileSystemEntries(folder).Length!=0)
                throw new IOException("複製先が新規フォルダーでないか、元のシーンが変更されています。");
            try { return build(SDAutoBuild.Copy(origin,output)); }
            catch
            {
                if(SceneManager.sceneCount==1 && SceneManager.GetActiveScene().path==output)
                    SDAutoBuild.Open(origin);
                if(SceneManager.sceneCount==1 && SceneManager.GetActiveScene().path==origin && AssetDatabase.GUIDToAssetPath(id)==folder)
                    AssetDatabase.DeleteAsset(folder);
                throw;
            }
        }

        internal static Scene SaveCopy(Scene scene,string output,string origin)
        {
            bool Active() => SceneManager.sceneCount==1 && scene.IsValid() && scene.isLoaded &&
                scene==SceneManager.GetActiveScene() && scene.path==output && output.StartsWith(Base+"/",StringComparison.Ordinal);
            if(!Active() || string.Equals(origin,output,StringComparison.OrdinalIgnoreCase)) throw new IOException("保存対象の複製シーンが変更されました。");
            string expected=SDAutoBuild.Snapshot(scene);
            EditorSceneManager.MarkSceneDirty(scene);
            if(!Active() || !EditorSceneManager.SaveScene(scene) || !Active() || scene.isDirty)
                throw new IOException("複製を保存できません。");
            SDAutoBuild.Open(origin);
            var loaded=SDAutoBuild.Open(output);
            if(SDAutoBuild.Snapshot(loaded)!=expected)
                throw new IOException("複製を開き直すと描画参照または設定が変わりました。");
            return loaded;
        }

        internal static string BuildCopy(GameObject root,Options o,Plan expected)
        {
            Check(true); VerifyTarget(root);
            var src=SceneManager.GetActiveScene();
            string srcPath=src.path,originalName=root.name;
            var targetRef=new HiZProbe.Ref(root,src);
            string sourceSummary=expected.Summary(),sourceTargets=expected.Targets();
            string path=NewFolder(o.Expand ? "Expansion" : o.Mode.ToString());
            string output=path+"/"+src.name+"_SD.unity";
            return WithCopy(srcPath,output,path,clone=>
            {
                var obj=targetRef.Resolve(clone);
                Plan copy=Planner.Scan(obj,o);
                string summary=copy.Summary();
                if(copy.Batches.Count==0 || summary!=sourceSummary || copy.Targets()!=sourceTargets)
                    throw new InvalidOperationException("複製と解析結果が一致しません。対象と設定を再確認してください。");
                new Builder(path).Run(copy);
                string file=path+"/Report.txt";
                File.WriteAllText(file,$"Source  {srcPath}\nCopy  {output}\nRoot  {originalName}\nUnity  {Application.unityVersion}\n"+
                    $"Motion {o.Motion}   Wall {o.Wall!=null}   Mode  {o.Mode}   GPU Expansion {o.Expand}   Span {o.Span} m   Cap {o.Cap}   Min {o.Minimum}   Budget {o.BudgetMiB} MiB   IncludeUnmarked {o.IncludeUnmarked}\n"+
                    summary+"\n集計は描画コストの実測ではありません。元の Scene と同じ Blueprint ID に注意。\n");
                AssetDatabase.ImportAsset(file);
                var saved=SaveCopy(clone,output,srcPath);
                Selection.activeGameObject=targetRef.Resolve(saved);
                return output;
            });
        }

        void OnGUI()
        {
            scroll=EditorGUILayout.BeginScrollView(scroll);
            GUILayout.Space(8);
            GUILayout.Label("Teleology    /    Unity 6 • Built-in",EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("対象は MeshRenderer。影なしの標準 Unlit は独自描画、それ以外の対応材質は Native の候補です。外部 Udon からの参照は検出できません。",MessageType.Info);
            if(GUILayout.Button("固定物の画像テスト")) DemoMenu();
            if(GUILayout.Button("追従と GPU 壁判定の画像テスト")) MotionMenu();
            if(GUILayout.Button("GPU Expansion の画像テスト")) ExpansionMenu();
            if(GUILayout.Button("Auto Optimize    自動解析・画質検査・複製",GUILayout.Height(30))) SDAutoWindow.Open();
            if(GUILayout.Button("World Shaders    標準・カスタムの確認と最適化")) WorldShadersWindow.Open();
            if(GUILayout.Button("GPU Particle Volumes    粒子の変換・確認")) ParticleVolumesWindow.Open();
            GUILayout.Space(10);
            EditorGUI.BeginChangeCheck();
            target=(GameObject)EditorGUILayout.ObjectField("対象の親",target,typeof(GameObject),true);
            if(GUILayout.Button("Hierarchy の選択を使う")) { target=Selection.activeGameObject; ResetPlan(); }
            options.Motion=(Motion)EditorGUILayout.Popup("動き", (int)options.Motion,FollowModes);
            options.Expand=EditorGUILayout.ToggleLeft("GPU Expansion  可視物だけ三角形を生成（実験）",options.Expand);
            if(options.Expand)
            {
                options.Mode=options.Motion==Motion.Individual ? Strategy.Auto : Strategy.Resident;
                EditorGUILayout.HelpBox("Windows DX11。影なし Unlit 専用。最大 12 三角形を 1 点から生成します。入力点と描画命令は残ります。Geometry Shader の負荷で遅くなる場合があります。",MessageType.Warning);
            }
            if(options.Motion==Motion.Individual)
            {
                options.Mode=Strategy.Auto;
                EditorGUILayout.HelpBox(options.Expand ?
                    "個別の移動と表示切替に追従。複製内の MeshFilter と材質を置換します。外部からメッシュや材質を制御・参照する物は対象外です。" :
                    "各 Renderer を保ち、Transform と表示切替を追従。Unlit は Moving、他は Native の候補です。マテリアルの外部制御は対象外です。",MessageType.Info);
            }
            else if(options.Motion==Motion.Group)
                EditorGUILayout.HelpBox("対象の親の移動・回転・拡縮・表示切替に追従。統合する子は相互に固定してください。",MessageType.Info);
            options.LightVolumes=EditorGUILayout.ToggleLeft("VRCLV 3   Unlit に VRC Light Volumes の照明を追加",options.LightVolumes);
            if(options.LightVolumes)
            {
                EditorGUI.indentLevel++;
                options.Additive=EditorGUILayout.ToggleLeft("加算のみ（元の色を残して光を足す）",options.Additive);
                options.Strength=EditorGUILayout.Slider("照明の強さ",options.Strength,0f,1f);
                options.Specular=EditorGUILayout.ToggleLeft("鏡面反射（GPU 負荷増）",options.Specular);
                if(options.Specular)
                {
                    options.Metallic=EditorGUILayout.Slider("金属度",options.Metallic,0,1);
                    options.Smoothness=EditorGUILayout.Slider("滑らかさ",options.Smoothness,0,1);
                }
                options.Bias=EditorGUILayout.Slider("法線方向の補正 (m)",options.Bias,-.25f,.25f);
                options.PointShading=EditorGUILayout.Slider("点光源の陰影",options.PointShading,0,8);
                EditorGUI.indentLevel--;
                EditorGUILayout.HelpBox("シーンの公式 Manager を使用。Teleology 側で追加する Udon は 0 です。元の Unlit の見た目が変わります。既存の対応シェーダーは保持します。",MessageType.Info);
                if(options.Mode==Strategy.Native)
                    EditorGUILayout.HelpBox("Native は元のシェーダーを維持するため、Unlit には照明を追加しません。",MessageType.Warning);
            }
            if(options.Expand)
            {
                options.Stereo=(StereoMode)EditorGUILayout.Popup("両眼描画",(int)options.Stereo,StereoSettings.Names);
                EditorGUILayout.HelpBox(StereoSettings.Advice(options.Stereo),MessageType.None);
                if(StereoSettings.Resolve(options.Stereo,options.LightVolumes && !options.Specular)!=options.Stereo)
                    EditorGUILayout.HelpBox(options.Stereo==StereoMode.SharedExact ?
                        "現在は形状だけ共有します。画質優先の拡散光共有には VRCLV を ON、鏡面反射を OFF にしてください。" :
                        "頂点拡散光の共有は VRCLV ON、鏡面 OFF、Linear が条件です。現在は形状だけ共有します。",MessageType.Info);
            }
            options.BakedOcclusion=EditorGUILayout.ToggleLeft("Unity のベイク済み遮蔽を許可（Dynamic Occlusion）",options.BakedOcclusion);
            if(options.BakedOcclusion)
                EditorGUILayout.HelpBox("生成先で Dynamic Occlusion を有効にします。静的遮蔽物とベイク済みデータが必要です。ベイク処理は実行しません。",MessageType.Info);
            useWall=EditorGUILayout.ToggleLeft("GPU 壁判定を使う（実験・PC）",useWall);
            if(useWall)
            {
                discover=EditorGUILayout.ToggleLeft("Occluder Static の不透明な壁面をシーンから自動検出",discover);
                if(discover) EditorGUILayout.HelpBox("対象の外にある Default Layer の固定壁から、各グループに最大 4 枚を割り当てます。移動や開閉する壁を Occluder Static にしないでください。",MessageType.Info);
                else wall=(MeshRenderer)EditorGUILayout.ObjectField("固定壁の Renderer",wall,typeof(MeshRenderer),true);
                EditorGUILayout.HelpBox("常時表示される不透明面専用。手動指定は標準 Cube。穴・扉・移動・表示切替不可。Unlit 専用。壁の変更後は再生成してください。描画命令や頂点呼び出しは残ります。",MessageType.Warning);
                if(!options.Expand) options.Mode=Strategy.Auto;
            }
            if(options.Motion!=Motion.Individual)
            {
                if(!useWall && !options.Expand) options.Mode=(Strategy)EditorGUILayout.Popup("方式",(int)options.Mode,Labels);
                options.Span=EditorGUILayout.Slider("最大幅 (m)",options.Span,2,64);
                options.Cap=EditorGUILayout.IntSlider("最大個数",options.Cap,8,256);
            }
            if(options.Motion!=Motion.Individual || options.Expand)
            {
                options.BudgetMiB=EditorGUILayout.IntSlider("追加データ (MiB)",options.BudgetMiB,1,512);
            }
            if(!useWall || options.Motion!=Motion.Individual)
                options.Minimum=EditorGUILayout.IntSlider("最小個数",options.Minimum,options.LightVolumes ? 1 : 2,Math.Min(32,options.Cap));
            if(options.Motion==Motion.Fixed)
                options.IncludeUnmarked=EditorGUILayout.ToggleLeft("Batching Static 未設定の物も固定物とみなす",options.IncludeUnmarked);
            if(EditorGUI.EndChangeCheck()) ResetPlan();
            if(EditorUserBuildSettings.activeBuildTarget!=BuildTarget.StandaloneWindows64)
                EditorGUILayout.HelpBox("Resident は Windows x64 専用です。他のビルド先では Auto は Packed / Native を検討します。",MessageType.Warning);
            if(GUILayout.Button("解析する",GUILayout.Height(29)))
            {
                try
                {
                    ResetPlan(); result=null;
                    VerifyTarget(target);
                    options.Wall=useWall ? ReadWall() : null;
                    stamp=new PreviewStamp(target.scene);
                    plan=Planner.Scan(target,options);
                    summary=plan.Summary();
                    if(options.LightVolumes)
                    {
                        try { lvStatus=VolumeLighting.Inspect(target.scene); }
                        catch(Exception e) {lvStatus="Manager の設定を取得できません。"+e.Message;}
                    }
                    if(plan.Taken>0) visibility=Visibility.Inspect(plan);
                }
                catch(Exception e) {ResetPlan();result=e.Message;Debug.LogException(e);}
            }
            if(lvStatus!=null) EditorGUILayout.HelpBox(lvStatus,MessageType.Info);
            if(summary!=null) EditorGUILayout.HelpBox(summary,MessageType.None);
            if(visibility!=null && plan!=null)
            {
                EditorGUILayout.HelpBox(visibility,MessageType.None);
                if(GUILayout.Button("現在の Scene ビューで再計算")) visibility=Visibility.Inspect(plan);
            }
            if(plan!=null && plan.Batches.Count>0)
            {
                EditorGUILayout.HelpBox("上記は推定です。個別追従と Native は Renderer 数を保ちます。保存済みシーンを複製して開きます。複製の Blueprint ID も元と同じです。",MessageType.Warning);
                confirm=EditorGUILayout.ToggleLeft(options.Motion==Motion.Individual ? "メッシュ・材質に外部制御がなく、壁は固定・常時表示" :
                    options.Motion==Motion.Group ? "子を相互に固定し、壁を使う場合は常に固定・表示する" :
                    "対象は固定で、外部から移動・表示・材質を制御しない",confirm);
                using(new EditorGUI.DisabledScope(!confirm))
                if(GUILayout.Button("別シーンに変換",GUILayout.Height(32)))
                {
                    try
                    {
                        stamp.Verify();
                        if(useWall) options.Wall=ReadWall();
                        string path=BuildCopy(target,options,plan);
                        result="作成完了   "+path;
                    }
                    catch(OperationCanceledException){result="変換を中止しました。";}
                    catch(Exception e){result=e.Message;Debug.LogException(e);}
                    ResetPlan();
                }
            }
            if(result!=null) EditorGUILayout.HelpBox(result,MessageType.Info);
            EditorGUILayout.EndScrollView();
        }
        [MenuItem("Tools/Teleology/Run Image Test")]
        static void DemoMenu() => TestMenu(false);
        [MenuItem("Tools/Teleology/Run Motion Test")]
        static void MotionMenu() => TestMenu(true);
        [MenuItem("Tools/Teleology/Run Expansion Test")]
        static void ExpansionMenu() => TestMenu(true,true);
        static void TestMenu(bool moving,bool expand=false)
        {
            try
            {
                Check(false);
                if(EditorUserBuildSettings.activeBuildTarget!=BuildTarget.StandaloneWindows64)
                    throw new InvalidOperationException("Windows x64 を選択してください。");
                if(!EditorUtility.DisplayDialog("Teleology","現在のシーンを閉じ、テスト用の A と B を新規作成します。終了時は B が開きます。","開始","戻る")) return;
                var report=moving ? MotionDemo.Run(expand) : Demo.Run();
                Debug.Log(report);
                EditorUtility.DisplayDialog("Teleology",report,"OK");
            }
            catch(Exception e){Debug.LogException(e);EditorUtility.DisplayDialog("Teleology",e.Message,"OK");}
        }
    }
}
#endif
