#if UNITY_EDITOR && UNITY_6000_0_OR_NEWER
using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace Teleology
{
    public sealed class WorldShadersWindow : EditorWindow
    {
        readonly WorldShaders.Options options=new WorldShaders.Options();
        GameObject scope;
        MeshRenderer wall;
        Material exclude;
        bool compare,confirmed;
        WorldShaders preview;
        WorldShaders.Slot[] matches;
        string summary;
        int changes;
        DrawWindow.PreviewStamp stamp;
        Vector2 scroll;
        int filter,page;
        string message,search="";
        const int PageSize=32;
        [MenuItem("Tools/Teleology/World Shaders")]
        internal static void Open()
        {
            var w=GetWindow<WorldShadersWindow>("World Shaders");
            w.minSize=new Vector2(430,470);
            w.ResetScan();
        }
        void OnProjectChange(){matches=null;summary=null;Repaint();}
        void ResetScan() {preview=null;matches=null;summary=null;message=null;confirmed=false;page=0;}
        WorldShaders Scan()
        {
            DrawWindow.Check(true);
            var scene=SceneManager.GetActiveScene();
            if(scope && (scope.scene!=scene || EditorUtility.IsPersistent(scope)))
                throw new InvalidOperationException("今開いているシーン内の親を選択してください。");
            if(wall && (!scope || !options.Alpha)) throw new InvalidOperationException("固定壁を使う場合は描画対象の親を指定してください。");
            options.Wall=wall ? WallData.From(wall,scope) : null;
            options.Exclude=exclude;
            return WorldShaders.Scan(scene,scope,options);
        }
        void Export()
        {
            if(preview==null) return;
            stamp.Verify();
            WorldShaderBuild.Verify(preview,Scan(),false);
            string folder=DrawWindow.NewFolder("ShaderScan");
            string file=folder+"/Report.txt";
            File.WriteAllText(file,"Teleology 0.13.0   変更前の候補一覧\n"+SceneManager.GetActiveScene().path+"\n"+preview.Report());
            AssetDatabase.ImportAsset(file);
            EditorGUIUtility.PingObject(AssetDatabase.LoadAssetAtPath<TextAsset>(file));
            message=file;
        }
        void OnGUI()
        {
            scroll=EditorGUILayout.BeginScrollView(scroll);
            GUILayout.Label("World Shaders    /    PC ・ Built-in",EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("標準 22 種と導入済みのカスタム材質を検査します。空・UI・文字・特殊効果は元の描画を維持します。未導入のシェーダーは別途用意してください。",MessageType.Info);
            EditorGUI.BeginChangeCheck();
            scope=(GameObject)EditorGUILayout.ObjectField("対象の親（空で全体）",scope,typeof(GameObject),true);
            exclude=(Material)EditorGUILayout.ObjectField("変更しない材質",exclude,typeof(Material),false);
            options.Native=EditorGUILayout.ToggleLeft("標準の材質で GPU Instancing を有効化",options.Native);
            using(new EditorGUI.DisabledScope(!options.Native))
                options.Custom=EditorGUILayout.ToggleLeft("対応するカスタム材質でも元のシェーダーを使う",options.Custom);
            options.Particles=EditorGUILayout.ToggleLeft("Particles/Standard の対応メッシュ粒子を最適化",options.Particles);
            options.Alpha=EditorGUILayout.ToggleLeft("Unlit/Transparent と Cutout を専用シェーダーに変換",options.Alpha);
            if(options.Alpha)
            {
                wall=(MeshRenderer)EditorGUILayout.ObjectField("固定壁（任意）",wall,typeof(MeshRenderer),true);
                if(wall) EditorGUILayout.HelpBox("同じ Layer の常時表示される固定 Cube 専用。対象の親の外に置きます。",MessageType.Warning);
            }
            else wall=null;
            options.Static=EditorGUILayout.ToggleLeft("変換対象に限り Batching Static を解除",options.Static);
            options.Minimum=EditorGUILayout.IntSlider("最小個数",options.Minimum,1,64);
            if(EditorGUI.EndChangeCheck()) ResetScan();
            EditorGUILayout.BeginHorizontal();
            if(GUILayout.Button("解析",GUILayout.Height(29)))
            {
                ResetScan();
                try {stamp=new DrawWindow.PreviewStamp(SceneManager.GetActiveScene()); preview=Scan();}
                catch(Exception e) {message=e.Message;Debug.LogException(e);}
            }
            using(new EditorGUI.DisabledScope(preview==null))
                if(GUILayout.Button("一覧を保存",GUILayout.Height(29)))
                    try {Export();} catch(Exception e) {message=e.Message;Debug.LogException(e);}
            EditorGUILayout.EndHorizontal();
            if(preview!=null)
            {
                if(summary==null){summary=preview.Summary();changes=preview.Changes;}
                EditorGUILayout.HelpBox(summary,MessageType.None);
                compare=EditorGUILayout.ToggleLeft("Scene ビューの視点から変換前後と差分を PNG 保存",compare);
                EditorGUILayout.HelpBox("外部 Udon やアニメーションによる材質・メッシュ変更は完全には検出できません。複製にも同じ Blueprint ID が残ります。",MessageType.Warning);
                confirmed=EditorGUILayout.ToggleLeft("対象と外部制御を確認し、別シーンで試す",confirmed);
                using(new EditorGUI.DisabledScope(!confirmed || (changes==0 && !compare)))
                    if(GUILayout.Button("複製シーンに適用",GUILayout.Height(31)))
                    {
                        try
                        {
                            if(EditorUserBuildSettings.activeBuildTarget!=BuildTarget.StandaloneWindows64 ||
                                SystemInfo.graphicsDeviceType!=GraphicsDeviceType.Direct3D11)
                                throw new InvalidOperationException("適用には Windows x64・DX11 が必要です。");
                            stamp.Verify();
                            var current=Scan();
                            WorldShaderBuild.Verify(preview,current,false);
                            string result=WorldShaderBuild.Build(current,options,scope,compare);
                            ResetScan(); message=result;
                        }
                        catch(Exception e) {ResetScan();message=e.Message;Debug.LogException(e);}
                    }
            }
            if(message!=null) EditorGUILayout.HelpBox(message,MessageType.Info);
            if(preview!=null) Rows();
            EditorGUILayout.EndScrollView();
        }
        void Rows()
        {
            EditorGUI.BeginChangeCheck();
            search=EditorGUILayout.TextField("材質・名前・階層で検索",search);
            filter=GUILayout.Toolbar(filter,new[]{"すべて","変更候補","維持","要確認"});
            if(EditorGUI.EndChangeCheck()){page=0;matches=null;}
            matches??=preview.Rows.Where(a=>(filter==0 || (filter==1 && a.Change) ||
                (filter==2 && a.Mode==WorldShaders.Route.Keep) || (filter==3 && a.Mode==WorldShaders.Route.Warning)) &&
                (string.IsNullOrWhiteSpace(search) || (a.Family+" "+a.Line).IndexOf(search,StringComparison.OrdinalIgnoreCase)>=0)).ToArray();
            int pages=Math.Max(1,(matches.Length+PageSize-1)/PageSize);
            page=Math.Min(page,pages-1);
            EditorGUILayout.BeginHorizontal();
            using(new EditorGUI.DisabledScope(page==0)) if(GUILayout.Button("前へ")) page--;
            GUILayout.Label($"{matches.Length} 件    {page+1} / {pages}");
            using(new EditorGUI.DisabledScope(page+1>=pages)) if(GUILayout.Button("次へ")) page++;
            EditorGUILayout.EndHorizontal();
            foreach(var a in matches.Skip(page*PageSize).Take(PageSize))
            {
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                if(GUILayout.Button(a.Mode+"    "+a.ShaderName+"    "+(a.Material ? a.Material.name : "—"),EditorStyles.miniButton))
                    EditorGUIUtility.PingObject(a.Owner ? a.Owner : a.Material);
                GUILayout.Label(a.Path+"    "+a.Kind+"\n"+a.Reason,EditorStyles.wordWrappedMiniLabel);
                EditorGUILayout.EndVertical();
            }
        }
    }
}
#endif
