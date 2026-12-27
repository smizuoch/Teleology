#if UNITY_EDITOR && UNITY_6000_0_OR_NEWER
using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Teleology
{
    public sealed class SDAutoWindow:EditorWindow
    {
        [SerializeField] SDSettings settings=new SDSettings();
        [SerializeField] bool paint=true,advanced,showKept;
        [SerializeField] Vector2 scroll;
        bool confirmed;
        SDAutoPlan preview;
        SDAutoPlan.Target[] rows;
        string summary;
        bool hasWork;
        SDAutoBuild build;
        string status,query="";
        int page;

        [MenuItem("Tools/Teleology/Auto Optimize")]
        internal static void Open()
        {
            var w=GetWindow<SDAutoWindow>("Teleology Auto");
            w.minSize=new Vector2(450,495);
            w.Show();
        }
        void OnEnable(){titleContent=new GUIContent("Teleology Auto");SceneView.duringSceneGui+=Paint;}
        void OnDisable(){SceneView.duringSceneGui-=Paint;SceneView.RepaintAll();}
        void OnHierarchyChange(){ResetPlan();Repaint();}
        void ResetPlan(){preview=null;build=null;rows=null;summary=null;confirmed=false;page=0;SceneView.RepaintAll();}
        static Color Tint(SDStep step)
        {
            switch(step)
            {
                case SDStep.NewShader:return new Color(1,.68f,.24f);
                case SDStep.Native:return new Color(.23f,.87f,.55f);
                case SDStep.Cluster:return new Color(.22f,.68f,1);
                case SDStep.Split:return new Color(.93f,.48f,.86f);
                case SDStep.Mesh:return new Color(.52f,.99f,.93f);
                default:return new Color(.65f,.67f,.72f,.5f);
            }
        }
        void Paint(SceneView view)
        {
            if(!paint || preview==null || Event.current.type!=EventType.Repaint)return;
            var old=Handles.color;
            try
            {
                int count=0;
                foreach(var t in preview.Targets.Values)
                {
                    if(!t.R || (!showKept && t.Step==SDStep.Original))continue;
                    if(count++>=2500)break;
                    Handles.color=Tint(t.Step);
                    var b=t.R.bounds;Handles.DrawWireCube(b.center,b.size);
                }
            }
            finally{Handles.color=old;}
        }
        void Execute(Action work)
        {
            try{status=null;work();}
            catch(OperationCanceledException){status="処理を中止しました。";}
            catch(Exception e){status=e.Message;Debug.LogException(e);}
            finally{EditorUtility.ClearProgressBar();SceneView.RepaintAll();}
        }
        void Settings()
        {
            var s=settings;
            EditorGUI.BeginChangeCheck();
            s.Scope=(GameObject)EditorGUILayout.ObjectField("対象の親（空で全体）",s.Scope,typeof(GameObject),true);
            s.Focus=(Transform)EditorGUILayout.ObjectField("基準視点（任意）",s.Focus,typeof(Transform),true);
            s.Evolve=EditorGUILayout.Toggle("ローカル自己進化",s.Evolve);
            if(s.Evolve)
            {
                s.Profile=0;s.Timing=true;
                s.Evaluations=EditorGUILayout.IntSlider("複製で試す上限",s.Evaluations,1,24);
                EditorGUILayout.HelpBox("画質維持専用。配置式を世代ごとに改善し、複製の検査結果から次の案を選びます。最終案は別の視点でも再検査します。外部通信はありません。",MessageType.Info);
            }
            using(new EditorGUI.DisabledScope(s.Evolve))
                s.Profile=EditorGUILayout.Popup("画質",s.Profile,new[]{"維持   検査差ゼロ","バランス   近似を許容","軽さ優先   近似を許容"});
            if(s.Profile==0)EditorGUILayout.HelpBox("色と深度に差があれば、次の候補を検査します。遠景の簡略化と微小物省略は使いません。検査は指定視点の範囲に限ります。",MessageType.Info);
            else EditorGUILayout.HelpBox("遠景のみ差を許容します。見た目、輪郭、切替時の変化があり得ます。",MessageType.Warning);
            s.Measured=EditorGUILayout.Toggle("CPU・GPU 計測値を使用",s.Measured);
            if(s.Measured)EditorGUILayout.HelpBox("再生中の Frame Sample で元シーンを測定できます。測定値が使えないときは標準の重みで計算します。",MessageType.None);
            s.AnalyzeNew=EditorGUILayout.Toggle("未知の材質を構造解析",s.AnalyzeNew);
            s.Mesh=EditorGUILayout.Toggle("単体メッシュの最適化",s.Mesh);
            s.Cluster=EditorGUILayout.Toggle("可視性で固定物を統合",s.Cluster);
            s.Split=EditorGUILayout.Toggle("大型建築を分割して比較",s.Split);
            if(s.Cluster || s.Split)
                EditorGUILayout.HelpBox("統合・分割は常時固定された標準 Unlit が対象です。文字列検索などで動かす物がある場合は、対象の親を絞ってください。",MessageType.None);
            if(s.Profile>0 && s.Mesh)
            {
                s.Lod=EditorGUILayout.Toggle("メッシュ LOD を自動生成",s.Lod);
                if(s.Lod)
                {
                    s.ShaderLod=EditorGUILayout.Toggle("遠景 Standard を簡略化",s.ShaderLod);
                    s.Small=EditorGUILayout.Toggle("微小な Unlit 小物を省略",s.Small);
                }
            }
            s.Occlusion=EditorGUILayout.Toggle("遮蔽面抽出と可視性ベイク",s.Occlusion);
            if(s.Occlusion)
            {
                s.Radius=EditorGUILayout.Slider("視点範囲の半幅（m）",s.Radius,.05f,4);
                EditorGUILayout.HelpBox("シーン全体の Occluder Static を参照します。扉・消える壁・レイヤーや材質を切り替える壁は使用できません。",MessageType.Warning);
            }
            advanced=EditorGUILayout.Foldout(advanced,"詳細設定",true);
            if(advanced)
            {
                s.Exclude=(Material)EditorGUILayout.ObjectField("除外する材質",s.Exclude,typeof(Material),false);
                s.Particles=EditorGUILayout.Toggle("対応するメッシュ粒子",s.Particles);
                s.GPV=EditorGUILayout.Toggle("GPV 1.1.0 も比較",s.GPV);
                if(s.GPV)s.GPVStableIds=EditorGUILayout.Toggle("粒子 ID を格納（+4 B/粒子）",s.GPVStableIds);
                if(s.Mesh)s.SharedCopies=EditorGUILayout.Toggle("安全な共有メッシュを再共有",s.SharedCopies);
                if(s.Cluster && s.Profile==0)
                {
                    s.CompareRoutes=EditorGUILayout.Toggle("描画方式を比較（時間判定時）",s.CompareRoutes);
                    s.SampleCoverage=EditorGUILayout.Toggle("可視面積を描画して配置に使用",s.SampleCoverage);
                }
                s.CheckCameras=EditorGUILayout.Toggle("撮影・ズームの追加検査",s.CheckCameras);
                s.CheckMirrors=EditorGUILayout.Toggle("鏡の反射視点を追加検査",s.CheckMirrors);
                s.EstimatedHz=EditorGUILayout.IntSlider("RT の想定更新回数 / 秒",s.EstimatedHz,1,240);
                s.KeepCandidates=EditorGUILayout.Toggle("実機比較用の別案を残す",s.KeepCandidates);
                EditorGUILayout.LabelField("検査専用の状態再生（任意）",EditorStyles.boldLabel);
                s.ReplayRoot=(GameObject)EditorGUILayout.ObjectField("再生対象",s.ReplayRoot,typeof(GameObject),true);
                s.ReplayClip=(AnimationClip)EditorGUILayout.ObjectField("クリップ",s.ReplayClip,typeof(AnimationClip),false);
                s.AudioStart=(Texture2D)EditorGUILayout.ObjectField("AudioLink 静止入力 A",s.AudioStart,typeof(Texture2D),false);
                s.AudioEnd=(Texture2D)EditorGUILayout.ObjectField("AudioLink 静止入力 B",s.AudioEnd,typeof(Texture2D),false);
                EditorGUILayout.HelpBox("鏡とカメラは模擬投影です。複製上で指定クリップと音声テクスチャを検査します。Udon・通信・音源の再生は行いません。",MessageType.None);
                s.Alpha=EditorGUILayout.Toggle("標準透明・Cutout の変換",s.Alpha);
                s.Static=EditorGUILayout.Toggle("Batching Static も候補に",s.Static);
                s.BudgetMiB=EditorGUILayout.IntSlider("統合・分割の上限 MiB",s.BudgetMiB,1,512);
                s.Alternatives=EditorGUILayout.IntSlider("配置の候補数",s.Alternatives,1,8);
                if(s.Evolving)
                {
                    s.Generations=EditorGUILayout.IntSlider("配置式の世代上限",s.Generations,1,24);
                    s.Seed=EditorGUILayout.IntField("探索の乱数シード",s.Seed);
                    s.Remember=EditorGUILayout.Toggle("次回へ学習を引き継ぐ",s.Remember);
                    EditorGUILayout.HelpBox("同じシーン・描画環境・検査条件で数値の履歴を最大 128 件まで共有します。オフでは読み書きしません。",MessageType.None);
                    if(GUILayout.Button("この環境の学習履歴を消去"))
                        Execute(()=>{SDLocalHistory.Clear(SDSceneAudit.Scope(UnityEngine.SceneManagement.SceneManager.GetActiveScene(),s));status="この環境の学習履歴を消去しました。";});
                }
                else
                {
                    s.Combinations=EditorGUILayout.IntSlider("機能の組合せ上限",s.Combinations,1,8);
                    s.Timing=EditorGUILayout.Toggle("時間増を検出して保留",s.Timing);
                }
                s.RequireGain=EditorGUILayout.Toggle("時間短縮を採用条件にする",s.RequireGain);
                EditorGUILayout.HelpBox("時間判定は画像の読み戻しを除外した Editor の Camera.Render 5 回の中央値です。実機の GPU 時間は別途測定してください。ばらつきが大きい場合、短縮の必須化で全案が保留になることがあります。",MessageType.None);
                s.Minimum=EditorGUILayout.IntSlider("まとめる最少個数",s.Minimum,2,32);
                s.Span=EditorGUILayout.Slider("統合範囲（m）",s.Span,1,64);
                s.ViewLimit=EditorGUILayout.IntSlider("段階ごとの最大視点数",s.ViewLimit,3,16);
                s.Resolution=EditorGUILayout.IntPopup("検査解像度",s.Resolution,new[]{"256 × 256","384 × 384","512 × 512","768 × 768"},new[]{256,384,512,768});
            }
            if(EditorGUI.EndChangeCheck()){ResetPlan();status=null;}
        }
        void Results()
        {
            var p=preview;
            EditorGUILayout.Space();
            if(summary==null){summary=p.Summary();hasWork=p.HasWork;}
            EditorGUILayout.HelpBox(summary,MessageType.None);
            if(settings.Occlusion)confirmed=EditorGUILayout.ToggleLeft("遮蔽に使う壁は常に固定・表示され、材質が変化しない",confirmed);
            using(new EditorGUILayout.HorizontalScope())
            {
                using(new EditorGUI.DisabledScope(!hasWork || (settings.Occlusion && !confirmed)))
                    if(GUILayout.Button("複製で検査して適用",GUILayout.Height(29)))
                    {
                        Execute(()=>
                        {
                            var context=build;bool walls=confirmed;
                            ResetPlan();status=context.Run(p,walls);
                        });
                        return;
                    }
                if(GUILayout.Button("解析結果を保存",GUILayout.Height(29)))
                    Execute(()=>{var path=DrawWindow.NewFolder("Analysis")+"/Plan.txt";SDAutoBuild.Write(path,p.Report());status=path;});
            }
            EditorGUI.BeginChangeCheck();
            using(new EditorGUILayout.HorizontalScope())
            {
                paint=EditorGUILayout.ToggleLeft("Scene に色別表示",paint,GUILayout.Width(150));
                showKept=EditorGUILayout.ToggleLeft("維持した物も表示",showKept,GUILayout.Width(150));
            }
            query=EditorGUILayout.TextField("名前・理由の検索",query);
            if(EditorGUI.EndChangeCheck()){rows=null;page=0;SceneView.RepaintAll();}
            rows??=p.Targets.Values.Where(t=>(showKept || t.Step!=SDStep.Original) &&
                (string.IsNullOrWhiteSpace(query) || (t.Path+" "+t.Row.ShaderName+" "+t.Detail).IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0)).ToArray();
            const int n=30;int last=Math.Max(0,(rows.Length-1)/n);
            page=Mathf.Clamp(page,0,last);
            EditorGUILayout.LabelField($"メッシュ候補 {rows.Length} 件   Scene は先頭 2,500 件まで");
            if(last>0)page=EditorGUILayout.IntSlider("ページ",page+1,1,last+1)-1;
            foreach(var t in rows.Skip(page*n).Take(n))
            {
                if(!t.R)continue;
                using(new EditorGUILayout.HorizontalScope())
                {
                    EditorGUI.DrawRect(GUILayoutUtility.GetRect(6,18,GUILayout.Width(6)),Tint(t.Step));
                    if(GUILayout.Button(t.Step.ToString(),GUILayout.Width(85))) {Selection.activeObject=t.R.gameObject;EditorGUIUtility.PingObject(t.R.gameObject);}
                    EditorGUILayout.LabelField(t.Path,EditorStyles.wordWrappedLabel);
                }
                EditorGUILayout.LabelField(t.Detail??"",EditorStyles.wordWrappedMiniLabel);
            }
        }
        void OnGUI()
        {
            scroll=EditorGUILayout.BeginScrollView(scroll);
            EditorGUILayout.LabelField("Teleology  0.13.0    /    Auto Optimize",EditorStyles.boldLabel);
            EditorGUILayout.LabelField("Unity 6 β    •    Windows DX11    •    Built-in    •    追加 Udon 0",EditorStyles.miniLabel);
            EditorGUILayout.Space();
            Settings();
            using(new EditorGUILayout.HorizontalScope())
            {
                if(GUILayout.Button("解析",GUILayout.Height(28)))Execute(()=>{ResetPlan();build=new SDAutoBuild(settings);preview=build.Analyze();});
                if(GUILayout.Button("フレーム計測",GUILayout.Height(28)))EditorApplication.ExecuteMenuItem("Tools/Teleology/Frame Sample");
            }
            if(!string.IsNullOrEmpty(status))EditorGUILayout.HelpBox(status,MessageType.Info);
            if(preview!=null)Results();
            EditorGUILayout.EndScrollView();
        }
    }
}
#endif
