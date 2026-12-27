#if UNITY_EDITOR && UNITY_6000_0_OR_NEWER
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object=UnityEngine.Object;

namespace Teleology
{
    public sealed class ScreenSkipWindow:EditorWindow
    {
        const string Script="Assets/Teleology/Extras/TeleologyVisibility.cs";
        const string Program="Assets/Teleology/Extras/TeleologyVisibility.asset";
        const string Controller="Teleology | Screen Skip";
        const string ShaderName="Teleology/Layer Visibility";
        const string Prefix=DrawWindow.Base+"/";
        int maxLayers=4;
        bool allowNamed;
        string status;
        bool accepted;
        Vector2 scroll;
        Layout preview;
        DrawWindow.PreviewStamp stamp;
        [MenuItem("Tools/Teleology/Screen Skip")]
        static void ShowTool()
        {
            var w=GetWindow<ScreenSkipWindow>("Screen Skip");
            w.minSize=new Vector2(440,465); w.ResetPlan();
        }
        void ResetPlan() {preview=null; accepted=false;}
        void OnHierarchyChange(){ResetPlan();Repaint();}
        static Type Find(string name)
        {
            return AppDomain.CurrentDomain.GetAssemblies().Select(a=>a.GetType(name,false)).FirstOrDefault(t=>t!=null);
        }
        static Type Runtime()
        {
            var asset=AssetDatabase.LoadAssetAtPath<MonoScript>(Script);
            var t=asset ? asset.GetClass() : null;
            return t!=null && t.FullName=="TeleologyVisibility" && t.BaseType?.FullName=="UdonSharp.UdonSharpBehaviour" ? t : null;
        }
        static bool Matches(string template)=>File.ReadAllText(Script).Replace("\r\n","\n")==template.Replace("\r\n","\n");
        static void Install()
        {
            var programType=Find("UdonSharp.UdonSharpProgramAsset");
            if(programType==null) throw new InvalidOperationException("VRChat Worlds SDK の UdonSharp が必要です。");
            if(EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || BuildPipeline.isBuildingPlayer)
                throw new InvalidOperationException("再生・ビルド・コンパイルの終了後に実行してください。");
            string text=File.ReadAllText(Script+".txt");
            if(File.Exists(Script) && !Matches(text))
                throw new IOException("同名のスクリプトが異なるため上書きしません。差分を確認してください。");
            if(!File.Exists(Script) && Find("TeleologyVisibility")!=null)
                throw new InvalidOperationException("別の TeleologyVisibility が既にあります。");
            if(!File.Exists(Script)) File.WriteAllText(Script,text);
            AssetDatabase.ImportAsset(Script,ImportAssetOptions.ForceSynchronousImport);
            var script=AssetDatabase.LoadAssetAtPath<MonoScript>(Script);
            if(!script) throw new IOException("スクリプトが読み込まれるまで待って再実行してください。");
            if(!File.Exists(Program))
            {
                var p=CreateInstance(programType);
                var field=programType.GetField("sourceCsScript");
                if(field==null) throw new MissingFieldException("UdonSharpProgramAsset.sourceCsScript");
                field.SetValue(p,script); AssetDatabase.CreateAsset(p,Program);
            }
            if(!Registered()) throw new InvalidOperationException("プログラムの関連付けを確認してください。");
        }
        static bool Registered()
        {
            var prog=AssetDatabase.LoadMainAssetAtPath(Program);
            var script=AssetDatabase.LoadAssetAtPath<MonoScript>(Script);
            return prog && script && prog.GetType().FullName=="UdonSharp.UdonSharpProgramAsset" &&
                (prog.GetType().GetField("sourceCsScript")?.GetValue(prog) as Object)==script;
        }

        sealed class Layout
        {
            public WallData[] Walls;
            public int[] Layers;
            public Vector4[] Geometry;
            public readonly List<List<MeshRenderer>> Regions=new List<List<MeshRenderer>>();
            public string Description()
            {
                return $"自動検出した壁 {Walls.Length} 枚   固定グループ {Regions.Sum(g=>g.Count)} 個\n使用する Layer  {string.Join(", ",Layers.Select(i=>i+" "+LayerMask.LayerToName(i)))}\n"+
                    string.Join("   ",Regions.Select((g,i)=>$"L{Layers[i]}  {g.Count} 個"));
            }
        }
        static Bounds Box(List<MeshRenderer> group)
        {
            var box=group[0].bounds;
            foreach(var r in group) box.Encapsulate(r.bounds);
            return box;
        }
        static Scene Ready()
        {
            var scene=SceneManager.GetActiveScene();
            DrawWindow.Check(true);
            if(!scene.path.StartsWith(Prefix,StringComparison.Ordinal))
                throw new InvalidOperationException("保存済みの TeleologyBuilds の変換先を 1 つだけ開いてください。");
            if(EditorUserBuildSettings.activeBuildTarget!=BuildTarget.StandaloneWindows64 ||
                !SystemInfo.supportsAsyncGPUReadback || !SystemInfo.SupportsTextureFormat(TextureFormat.RGBAFloat))
                throw new InvalidOperationException("Windows x64 / AsyncGPUReadback / RGBAFloat が必要です。");
            if(!Registered() || Runtime()==null) throw new InvalidOperationException("先に UdonSharp 連携を導入してください。");
            return scene;
        }
        static bool SupportedProxy(MeshRenderer r)
        {
            var m=r.sharedMaterial;
            if(!m || !m.shader) return false;
            var name=m.shader.name;
            if(name=="Unlit/Texture" || name=="Unlit/Color") return SDOccPanels.SafeMaterial(m);
            return (name==Planner.ShaderName || name==Planner.ExpansionShader || name==Planner.MovingShader) &&
                HiZProbe.Receiver(r);
        }
        static Layout Scan(Scene scene,int max,bool named)
        {
            var top=scene.GetRootGameObjects();
            Type script=Runtime();
            if(top.Any(g=>g.name==Controller || g.GetComponentsInChildren(script,true).Length!=0))
                throw new InvalidOperationException("同じシーンで複数の制御はできません。連携前のシーンを開いてください。");
            var roots=top.Where(g=>g.name=="Teleology | Fixed").ToArray();
            if(roots.Length!=1 || !roots[0].activeInHierarchy)
                throw new InvalidOperationException("有効な Teleology | Fixed が 1 つ必要です。固定モードで変換してください。");
            var root=roots[0];
            if(root.GetComponents<Component>().Length!=1) throw new InvalidOperationException("生成した親が変更されています。");
            var p=new Layout();
            var entries=new List<MeshRenderer>();
            foreach(var r in root.GetComponentsInChildren<MeshRenderer>(true))
            {
                if(r.gameObject.layer!=0) continue;
                var filter=r.GetComponent<MeshFilter>();
                if(!filter || !filter.sharedMesh || !r.enabled || r.forceRenderingOff || !r.gameObject.activeInHierarchy ||
                    r.transform.parent!=root.transform || r.transform.childCount!=0 || r.GetComponents<Component>().Length!=3 ||
                    r.additionalVertexStreams || r.enlightenVertexStream || r.isPartOfStaticBatch || r.sharedMaterials.Length!=1 ||
                    r.HasPropertyBlock() || !AssetDatabase.GetAssetPath(filter.sharedMesh).StartsWith(Prefix,StringComparison.Ordinal) ||
                    r.shadowCastingMode!=ShadowCastingMode.Off || !SupportedProxy(r) ||
                    !SDOccPanels.Encloses(r,filter.sharedMesh.bounds) ||
                    !(r.bounds.center.magnitude+r.bounds.extents.magnitude<=3000f))
                    throw new InvalidOperationException("変更済み、範囲外、または非対応の代理描画があります。未編集の変換先を使ってください。");
                entries.Add(r);
            }
            if(entries.Count==0) throw new InvalidOperationException("Default Layer の固定描画がありません。");
            var used=new HashSet<int>(top.SelectMany(g=>g.GetComponentsInChildren<Transform>(true)).Select(t=>t.gameObject.layer));
            p.Layers=Enumerable.Range(22,9).Where(i=>!used.Contains(i) && (named || string.IsNullOrEmpty(LayerMask.LayerToName(i))))
                .Take(Math.Min(max,entries.Count)).ToArray();
            if(p.Layers.Length==0) throw new InvalidOperationException("割り当て可能な未使用の User Layer 22～30 がありません。");
            p.Walls=WallData.Discover(root).Pool.Take(128).ToArray();
            p.Regions.Add(entries);
            while(p.Regions.Count<p.Layers.Length)
            {
                var g=p.Regions.Where(x=>x.Count>1).OrderByDescending(x=>Box(x).size.sqrMagnitude*x.Count).First();
                var dims=Box(g).size;
                int axis=dims.x>=dims.y ? 0 : 1; if(dims.z>dims[axis]) axis=2;
                var list=g.OrderBy(r=>r.bounds.center[axis]).ToList();
                p.Regions.Remove(g);
                p.Regions.Add(list.Take(list.Count/2).ToList());
                p.Regions.Add(list.Skip(list.Count/2).ToList());
            }
            var rows=new List<Vector4>();
            foreach(var g in p.Regions)
            {
                var bounds=Box(g);
                rows.Add(bounds.center);rows.Add(bounds.extents);
            }
            foreach(var w in p.Walls) {rows.Add(w.Center);rows.Add(w.U);rows.Add(w.V);rows.Add(w.Normal);}
            p.Geometry=rows.ToArray();
            return p;
        }

        static void Configure(string dir,Layout p,bool enable,bool live)
        {
            var shader=AssetDatabase.LoadAssetAtPath<Shader>("Assets/Teleology/Shaders/LayerMask.shader");
            if(!shader || shader.name!=ShaderName || !shader.isSupported || ShaderUtil.ShaderHasError(shader))
                throw new InvalidOperationException("判定シェーダーを読み込めません。");
            void Save(Object value,string file)
            {
                string path=dir+"/"+file;
                AssetDatabase.CreateAsset(value,path);
                if(!value || AssetDatabase.LoadMainAssetAtPath(path)!=value) throw new IOException("保存できません。 "+path);
            }
            int count=p.Layers.Length;
            for(int i=0;i<count;i++)
                foreach(var r in p.Regions[i])
                {
                    r.gameObject.layer=p.Layers[i]; Builder.Record(r.gameObject);
                }
            var data=Builder.DataTexture(p.Geometry.Length,1,p.Geometry);
            Save(data,"LayerGeometry.asset");
            RenderTexture Target(int w,int h,RenderTextureFormat format) =>
                new RenderTexture(w,h,0,format,RenderTextureReadWrite.Linear)
                    {useMipMap=false,autoGenerateMips=false,antiAliasing=1,filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp};
            var rt=Target(count,1,RenderTextureFormat.ARGB32);
            Save(rt,"Visibility.renderTexture");
            var m=new Material(shader);
            m.SetFloat("_SDGroups",count);m.SetFloat("_SDWalls",p.Walls.Length);m.mainTexture=data;
            Material levels=null;var targets=new RenderTexture[4];
            if(live)
            {
                var sh=AssetDatabase.LoadAssetAtPath<Shader>("Assets/Teleology/Shaders/LiveDepth.shader");
                if(!sh || sh.name!="Teleology/Live Depth" || !sh.isSupported || ShaderUtil.ShaderHasError(sh) ||
                   !SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBFloat))
                    throw new InvalidOperationException("Live Depth のコンパイル結果または ARGBFloat 対応を確認してください。");
                levels=new Material(sh);
                levels.SetFloat("_SDGroups",count); levels.SetFloat("_SDWalls",p.Walls.Length);
                Save(levels,"Pyramid.mat");
                for(int i=0;i<4;i++)
                {
                    int n=64>>i;
                    targets[i]=Target(n,n,RenderTextureFormat.ARGBFloat);
                    Save(targets[i],"Depth"+n+".renderTexture");
                    m.SetTexture("_SDL"+i,targets[i]);
                }
                m.EnableKeyword("SD_LIVE");
            }
            Save(m,"Evaluator.mat");
            Type type=Runtime(),ext=Find("UdonSharpEditor.UdonSharpComponentExtensions"),
                util=Find("UdonSharpEditor.UdonSharpEditorUtility"),baseType=type.BaseType;
            var go=new GameObject(Controller);
            var add=ext?.GetMethod("AddUdonSharpComponent",new[]{typeof(GameObject),typeof(Type)});
            var copy=util?.GetMethod("CopyProxyToUdon",new[]{baseType});
            var get=util?.GetMethod("GetBackingUdonBehaviour",new[]{baseType});
            if(add==null || get==null) throw new InvalidOperationException("UdonSharp Editor API が見つかりません。");
            var component=add.Invoke(null,new object[]{go,type}) as Component;
            if(!component) throw new InvalidOperationException("Udon を作成できません。コンパイルを確認してください。");
            void Field(string key,object val)
            {
                var f=type.GetField(key); if(f==null) throw new MissingFieldException(key);
                f.SetValue(component,val);
            }
            Field("layers",p.Layers); Field("wallLayer",0); Field("geometry",data);
            Field("mask",rt);Field("evaluator",m); Field("enableExperimental",enable);
            Field("useLiveDepth",live);
            if(live)
            {
                Field("pyramid",levels);
                for(int i=0;i<4;i++) Field("depth"+(64>>i),targets[i]);
            }
            if(copy!=null) copy.Invoke(null,new object[]{component});
            else util.InvokeMember("CopyProxyToUdon",BindingFlags.Public|BindingFlags.Static|BindingFlags.InvokeMethod|
                BindingFlags.OptionalParamBinding,null,null,new object[]{component});
            var backing=get.Invoke(null,new object[]{component}) as Component;
            if(!backing) throw new InvalidOperationException("Udon の関連付けに失敗しました。");
            var prog=backing.GetType().GetProperty("programSource");
            if(prog!=null && prog.GetValue(backing,null) as Object!=AssetDatabase.LoadMainAssetAtPath(Program))
                throw new InvalidOperationException("Udon の Program Asset が一致しません。");
            if(!enable) go.SetActive(false);
            EditorUtility.SetDirty(go);EditorUtility.SetDirty(component);EditorUtility.SetDirty(backing);
        }
        string Build(Layout preview,int limit,bool enable,bool live,bool named)
        {
            stamp.Verify();
            var src=Ready();string origin=src.path;
            var dir=DrawWindow.NewFolder("ScreenSkip");string path=dir+"/ScreenSkip.unity";
            return DrawWindow.WithCopy(origin,path,dir,clone=>
            {
                var layout=Scan(clone,limit,named);
                if(layout.Description()!=preview.Description() || !layout.Geometry.SequenceEqual(preview.Geometry))
                    throw new InvalidOperationException("解析結果が変化しました。再解析してください。");
                Configure(dir,layout,enable,live);
                DrawWindow.SaveCopy(clone,path,origin);
                File.WriteAllText(dir+"/Layers.txt",layout.Description()+"\nSource  "+origin+"\nExperimental  "+enable+"\nLiveDepth  "+live);
                AssetDatabase.ImportAsset(dir+"/Layers.txt");
                return path;
            });
        }
        bool enable,live;
        void OnGUI()
        {
            scroll=EditorGUILayout.BeginScrollView(scroll);
            GUILayout.Label("Screen Skip   /   PC 実験機能",EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("固定の代理描画を未使用 Layer に分け、GPU の遮蔽結果から画面カメラだけで描画を省きます。Unity 標準の Bake Occlusion を先に比較してください。",MessageType.Info);
            if(File.Exists(Script) && File.Exists(Script+".txt") && !Matches(File.ReadAllText(Script+".txt")))
            {
                EditorGUILayout.HelpBox("導入済みの Udon は配布版と異なります。自動更新は行いません。",MessageType.Warning);
            }
            if(!Registered() || Runtime()==null)
            {
                EditorGUILayout.HelpBox("Worlds SDK が必要です。Extras に任意の .cs と Program Asset を追加します。完了後、再コンパイルを待ってください。",MessageType.None);
                if(GUILayout.Button("UdonSharp 連携を導入"))
                    try {Install();status="導入後のコンパイルを待ってください。";} catch(Exception e){status=e.Message;Debug.LogException(e);}
            }
            else
            {
                EditorGUI.BeginChangeCheck();
                maxLayers=EditorGUILayout.IntSlider("使用枠の上限",maxLayers,1,9);
                allowNamed=EditorGUILayout.ToggleLeft("名前付きの未使用 Layer も候補にする",allowNamed);
                if(EditorGUI.EndChangeCheck()) ResetPlan();
                if(GUILayout.Button("固定グループと遮蔽物を解析"))
                {
                    ResetPlan();status=null;
                    try
                    {
                        var scene=Ready();
                        stamp=new DrawWindow.PreviewStamp(scene);
                        preview=Scan(scene,maxLayers,allowNamed);
                    }
                    catch(Exception e){status=e.Message;}
                }
                if(preview!=null)
                {
                    EditorGUILayout.HelpBox(preview.Description(),MessageType.None);
                    EditorGUILayout.HelpBox("複製でも Layer が変わるとカメラや鏡に映らなくなる場合があります。選んだ全 Layer と Default を同様に映す設定が必要です。Blueprint ID は同じです。",MessageType.Warning);
                    accepted=EditorGUILayout.ToggleLeft("使用枠を専用にし、対象と壁は常時表示・固定、Layer の描画距離も固定",accepted);
                    live=EditorGUILayout.ToggleLeft("視点に合わせて 4 段の階層深度を GPU で再生成",live);
                    if(live) EditorGUILayout.HelpBox("固定壁から前方の深度を計算します。1 回の判定につき描画処理が 4 回増えます。",MessageType.Info);
                    enable=EditorGUILayout.ToggleLeft("複製で GPU 判定を有効化する（初期値 OFF）",enable);
                    if(!enable) EditorGUILayout.HelpBox("OFF では制御オブジェクトも休止します。後から使う場合は Teleology | Screen Skip と enableExperimental を両方 ON にします。",MessageType.None);
                    using(new EditorGUI.DisabledScope(!accepted))
                        if(GUILayout.Button("別シーンに生成"))
                        {
                            try {status=Build(preview,maxLayers,enable,live,allowNamed);}
                            catch(Exception e) {status=e.GetBaseException().Message;Debug.LogException(e);}
                            ResetPlan();
                        }
                }
            }
            if(!string.IsNullOrEmpty(status)) EditorGUILayout.HelpBox(status,MessageType.Info);
            EditorGUILayout.EndScrollView();
        }
    }
}
#endif
