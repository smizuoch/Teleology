#if UNITY_EDITOR && UNITY_6000_0_OR_NEWER
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;

namespace Teleology.IndirectLab
{
    public sealed class NativeIndirectLab : EditorWindow
    {
        const string Folder="Assets/Teleology/Editor/IndirectLab/";
        const int Size=512,Levels=10;
        GameObject source,blockers;
        Camera viewpoint;
        bool diagnostic,useDepth=true,live,request,demo;
        string summary,error,measurement;
        int volumeMode;
        bool volumeSpecular;
        static readonly string[] LightingModes={"元の Unlit","VRCLV  シーンの照明","VRCLV  合成テスト照明"};
        double next;
        Vector2 scroll;
        Session resources;

        [MenuItem("Tools/Teleology/Native Indirect Lab")]
        static void ShowLab()
        {
            var window=GetWindow<NativeIndirectLab>("Native Indirect Lab");
            window.minSize=new Vector2(460,430);
            var selected=Selection.activeGameObject;
            bool showDemo=!selected;
            if(window.source!=selected || window.demo!=showDemo)
            {
                window.Stop();
                window.error=null;
                window.source=selected;
                window.demo=showDemo;
            }
            if(window.demo) window.request=true;
        }

        void OnEnable()
        {
            EditorApplication.update+=Tick;
            EditorApplication.playModeStateChanged+=PlayChanged;
        }
        void OnDisable()
        {
            EditorApplication.update-=Tick;
            EditorApplication.playModeStateChanged-=PlayChanged;
            Stop();
        }
        void PlayChanged(PlayModeStateChange state) => Stop();
        void Stop()
        {
            request=live=false;
            resources?.Dispose(); resources=null; summary=measurement=null;
        }

        void OnGUI()
        {
            scroll=EditorGUILayout.BeginScrollView(scroll);
            EditorGUILayout.HelpBox("Unity 6 Editor 専用の比較実験です。VRChat ワールドには組み込まれません。元シーンを変更せず、独立した正方形の画面に描画します。",MessageType.Info);
            EditorGUI.BeginChangeCheck();
            demo=EditorGUILayout.ToggleLeft("内蔵の立方体 441 個で試す",demo);
            using(new EditorGUI.DisabledScope(demo))
            {
                source=(GameObject)EditorGUILayout.ObjectField("同一メッシュの親",source,typeof(GameObject),true);
                blockers=(GameObject)EditorGUILayout.ObjectField("遮蔽物の親（任意）",blockers,typeof(GameObject),true);
                viewpoint=(Camera)EditorGUILayout.ObjectField("視点（空欄で Scene）",viewpoint,typeof(Camera),true);
            }
            volumeMode=EditorGUILayout.Popup("対象の照明",volumeMode,LightingModes);
            if(volumeMode!=0)
            {
                volumeSpecular=EditorGUILayout.ToggleLeft("VRCLV の鏡面反射",volumeSpecular);
                if(volumeMode==1) EditorGUILayout.HelpBox("現在の VRCLV グローバル値を参照します。Manager が未設定・無効なら元の色です。合成テスト照明は Manager なしで試せます。",MessageType.Info);
            }
            useDepth=EditorGUILayout.ToggleLeft("遮蔽物の深度から GPU で可視判定する",useDepth);
            diagnostic=EditorGUILayout.ToggleLeft("遮蔽物を結果画像から外して判定を確認する",diagnostic);
            if(EditorGUI.EndChangeCheck()) {request=true;error=null;}
            EditorGUILayout.HelpBox("対象は Unity 標準の Unlit/Color または Unlit/Texture です。すべて同じ材質とメッシュを共有してください。遮蔽物は別の親に入れます。視点は位置・回転・画角を使用し、Layer とポスト処理は再現しません。",MessageType.None);
            EditorGUILayout.BeginHorizontal();
            if(GUILayout.Button("比較を更新",GUILayout.Height(26))) request=true;
            if(GUILayout.Button("終了・メモリ解放",GUILayout.Height(26))) {Stop();error=null;}
            EditorGUILayout.EndHorizontal();
            live=EditorGUILayout.ToggleLeft("追従表示（最大 5 回 / 秒）",live);
            if(error!=null) EditorGUILayout.HelpBox(error,MessageType.Warning);
            if(resources!=null && summary!=null)
            {
                EditorGUILayout.HelpBox(summary,MessageType.None);
                using(new EditorGUI.DisabledScope(live || request))
                if(GUILayout.Button("直前の間接描画の個数を確認（診断用・1 回読戻し）"))
                {
                    try {measurement=resources.InspectLastDraw();error=null;}
                    catch(Exception e) {measurement=null;error=e.Message;}
                }
                if(measurement!=null) EditorGUILayout.HelpBox(measurement,MessageType.Info);
                EditorGUILayout.BeginHorizontal();
                Preview("A   個別描画",resources.reference);
                Preview("B   間接描画",resources.indirect);
                EditorGUILayout.EndHorizontal();
                EditorGUILayout.BeginHorizontal();
                Preview("差分   RGB × 4",resources.delta);
                if(resources.depthActive) Preview("遮蔽物の距離 / far",resources.levels[0]);
                EditorGUILayout.EndHorizontal();
                EditorGUILayout.HelpBox(resources.inspection ?
                    "遮蔽物を表示しない診断画像です。B で除外できた物が差分に残ります。" :
                    "黒い差分画像は両者の一致を示します。対象が実際に映っているかも確認してください。",MessageType.None);
            }
            EditorGUILayout.EndScrollView();
        }

        void Preview(string label,Texture texture)
        {
            float side=Mathf.Clamp((position.width-44)*.5f,160,Size);
            EditorGUILayout.BeginVertical(GUILayout.Width(side));
            GUILayout.Label(label,EditorStyles.boldLabel);
            var rect=GUILayoutUtility.GetRect(side,side);
            if(Event.current.type==EventType.Repaint)
                EditorGUI.DrawPreviewTexture(rect,texture,null,ScaleMode.ScaleToFit);
            EditorGUILayout.EndVertical();
        }

        void Tick()
        {
            if(!request && (!live || EditorApplication.timeSinceStartup<next)) return;
            request=false;
            next=EditorApplication.timeSinceStartup+.2;
            try
            {
                if(EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode ||
                   GraphicsSettings.currentRenderPipeline || BuildPipeline.isBuildingPlayer)
                    throw new InvalidOperationException("Built-in の編集モードで実行してください。");
                if(!SystemInfo.supportsComputeShaders || !SystemInfo.supportsInstancing || !SystemInfo.supportsIndirectArgumentsBuffer ||
                   !SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RFloat) ||
                   !SystemInfo.SupportsRandomWriteOnRenderTextureFormat(RenderTextureFormat.RFloat))
                    throw new InvalidOperationException("Compute・Indirect・RFloat UAV に対応する GPU が必要です。");
                var api=SystemInfo.graphicsDeviceType;
                if(api!=GraphicsDeviceType.Direct3D11 && api!=GraphicsDeviceType.Direct3D12)
                    throw new InvalidOperationException("この実験は Windows の Direct3D 11 / 12 専用です。");
                var cam=viewpoint ? viewpoint : SceneView.lastActiveSceneView ? SceneView.lastActiveSceneView.camera : null;
                if(!demo && !cam) throw new InvalidOperationException("Scene ビューを開くか Camera を指定してください。");
                if(resources==null) {resources=new Session();resources.Init();}
                var input=demo ? resources.Example() : Collect(source,blockers);
                bool previous=ShaderUtil.allowAsyncCompilation;
                var active=RenderTexture.active;
                try
                {
                    ShaderUtil.allowAsyncCompilation=false;
                    resources.Render(input,demo ? null : cam,useDepth,diagnostic,volumeMode,volumeSpecular);
                }
                finally { RenderTexture.active=active; ShaderUtil.allowAsyncCompilation=previous; }
                measurement=null;
                summary=$"候補 {input.rows.Length:N0} 個、遮蔽物 {input.walls.Count:N0} 個。対象の間接描画コマンド 1 件。"+
                    (resources.depthActive ? "現在視点の Hi-Z 10 段と視錐台を使用。" : "視錐台のみ。")+
                    "描画時の可視数読戻しはありません。個数確認時だけ同期します。速度測定には使用できません。";
                error=null;
            }
            catch(Exception ex)
            {
                Stop(); error=ex.Message;
                if(!(ex is InvalidOperationException)) Debug.LogException(ex);
            }
            Repaint();
        }

        struct Rows
        {
            public Vector4 a,b,c;
            public Rows(Matrix4x4 m) {a=m.GetRow(0);b=m.GetRow(1);c=m.GetRow(2);}
        }
        struct Part
        {
            public Mesh mesh;
            public Material material;
            public Matrix4x4 matrix;
            public Bounds bounds;
        }
        sealed class Input
        {
            public readonly List<Part> objects=new List<Part>(),walls=new List<Part>();
            public Rows[] rows;
            public Bounds bounds;
            public Input Prepare()
            {
                if(objects.Count<1 || objects.Count>32768 || walls.Count>2048)
                    throw new InvalidOperationException("表示中の対象 1 ～ 32,768 個、遮蔽物 2,048 個以内で試してください。");
                var prototype=objects[0];
                bounds=prototype.bounds;
                rows=new Rows[objects.Count];
                for(int i=0;i<objects.Count;i++)
                {
                    var item=objects[i];
                    if(item.mesh!=prototype.mesh || item.material!=prototype.material)
                        throw new InvalidOperationException("対象の Mesh とマテリアルを 1 種類に統一してください。");
                    rows[i]=new Rows(item.matrix);
                    bounds.Encapsulate(item.bounds);
                }
                bounds.Expand(.01f);
                return this;
            }
        }
        static Input Collect(GameObject root,GameObject walls)
        {
            if(!root || !root.scene.IsValid() || !root.scene.isLoaded || EditorUtility.IsPersistent(root))
                throw new InvalidOperationException("Hierarchy で対象の親を指定してください。");
            if(walls && (walls.scene!=root.scene || root.transform.IsChildOf(walls.transform) || walls.transform.IsChildOf(root.transform)))
                throw new InvalidOperationException("対象と遮蔽物は同じシーンで、別の階層を選んでください。");
            var input=new Input();
            var checkedMaterials=new HashSet<Material>();
            var renderers=new List<MeshRenderer>();
            var materials=new List<Material>(1);
            void Add(GameObject parent,List<Part> group)
            {
                parent.GetComponentsInChildren(false,renderers);
                foreach(var r in renderers)
                {
                    if(!r.enabled || !r.gameObject.activeInHierarchy || r.forceRenderingOff) continue;
                    var f=r.GetComponent<MeshFilter>();
                    r.GetSharedMaterials(materials);
                    var m=materials.Count==1 ? materials[0] : null;
                    var mesh=f ? f.sharedMesh : null;
                    var matrix=r.localToWorldMatrix;
                    float determinant=matrix.determinant;
                    var local=mesh ? mesh.bounds : default;
                    var world=r.bounds;
                    if(!mesh || !m || mesh.subMeshCount!=1 || mesh.GetIndexCount(0)==0 ||
                       mesh.GetTopology(0)!=MeshTopology.Triangles || r.HasPropertyBlock() ||
                       r.additionalVertexStreams || r.enlightenVertexStream || r.isPartOfStaticBatch || r.GetComponentInParent<LODGroup>() ||
                       r.shadowCastingMode==ShadowCastingMode.ShadowsOnly || !mesh.HasVertexAttribute(VertexAttribute.Position) ||
                       (checkedMaterials.Add(m) && (!SDOccPanels.SafeMaterial(m) ||
                        !(m.shader.name=="Unlit/Color" || m.shader.name=="Unlit/Texture"))) ||
                       !(determinant>1e-10f) || !float.IsFinite(determinant) ||
                       !float.IsFinite(local.size.magnitude) || !float.IsFinite(local.center.magnitude) ||
                       !float.IsFinite(world.size.magnitude) || !float.IsFinite(world.center.magnitude))
                        throw new InvalidOperationException(r.name+" は対象外です。単一サブメッシュ、通常の不透明 Unlit、正の拡縮で、LOD や追加の描画設定がない物を使ってください。");
                    group.Add(new Part{mesh=mesh,material=m,matrix=matrix,bounds=world});
                }
            }
            Add(root,input.objects);
            if(walls) Add(walls,input.walls);
            return input.Prepare();
        }

        sealed class Session : IDisposable
        {
            public RenderTexture reference,indirect,delta;
            public readonly RenderTexture[] levels=new RenderTexture[Levels];
            public bool inspection,depthActive;
            readonly List<Object> owned=new List<Object>();
            readonly List<PreviewRenderUtility> views=new List<PreviewRenderUtility>();
            readonly Plane[] planes=new Plane[6];
            readonly Vector4[] planeVectors=new Vector4[6];
            readonly GraphicsBuffer.IndirectDrawIndexedArgs[] commands=new GraphicsBuffer.IndirectDrawIndexedArgs[1];
            readonly MaterialPropertyBlock buffers=new MaterialPropertyBlock();
            GraphicsBuffer transforms,visible,args;
            ComputeShader compute;
            Material draw,depth,difference,cyan,orange,lit;
            Texture3D atlas;
            int reduce,classify;

            T Own<T>(T value) where T:Object
            {
                owned.Add(value);
                value.hideFlags=HideFlags.HideAndDontSave;
                return value;
            }
            T Asset<T>(string name) where T:Object
            {
                var a=AssetDatabase.LoadAssetAtPath<T>(Folder+name);
                if(!a) throw new InvalidOperationException(Folder+name+" を確認してください。");
                return a;
            }
            Material Mat(string file)
            {
                var shader=Asset<Shader>(file+".shader");
                if(!shader.isSupported || ShaderUtil.ShaderHasError(shader)) throw new InvalidOperationException(file+" が GPU で使えません。");
                return Own(new Material(shader));
            }
            RenderTexture Surface(int width,bool linear,bool uav)
            {
                var rt=Own(new RenderTexture(width,width,uav ? 0 : 24,linear ? RenderTextureFormat.RFloat : RenderTextureFormat.ARGB32,
                    linear ? RenderTextureReadWrite.Linear : RenderTextureReadWrite.Default));
                rt.filterMode=FilterMode.Point;
                rt.wrapMode=TextureWrapMode.Clamp;
                rt.enableRandomWrite=uav;
                if(!rt.Create()) throw new InvalidOperationException("プレビュー用 RT の作成に失敗しました。");
                return rt;
            }
            public void Init()
            {
                for(int i=0;i<3;i++) views.Add(new PreviewRenderUtility());
                draw=Mat("Draw");depth=Mat("Depth");difference=Mat("Difference");
                compute=Own(Object.Instantiate(Asset<ComputeShader>("Cull.compute")));
                reduce=compute.FindKernel("Reduce");classify=compute.FindKernel("Classify");
                if(!compute.IsSupported(reduce) || !compute.IsSupported(classify))
                    throw new InvalidOperationException("Compute カーネルを実行できません。");
                for(int i=0;i<Levels;i++) levels[i]=Surface(Size>>i,true,i>0);
                reference=Surface(Size,false,false);indirect=Surface(Size,false,false);delta=Surface(Size,false,false);
                args=new GraphicsBuffer(GraphicsBuffer.Target.IndirectArguments,1,GraphicsBuffer.IndirectDrawIndexedArgs.size);
            }
            public Input Example()
            {
                var mesh=Resources.GetBuiltinResource<Mesh>("Cube.fbx");
                var shader=Shader.Find("Unlit/Color");
                if(!mesh || !shader || !shader.isSupported || !ShaderCatalog.IsBuiltIn(AssetDatabase.GetAssetPath(shader)))
                    throw new InvalidOperationException("Unity 標準の Cube と Unlit/Color が必要です。");
                if(!cyan) cyan=Own(new Material(shader){color=new Color(.1f,.85f,.95f)});
                if(!orange) orange=Own(new Material(shader){color=new Color(.95f,.36f,.12f)});
                Part Box(Vector3 center,Vector3 size,Material m) =>
                    new Part{mesh=mesh,matrix=Matrix4x4.TRS(center,Quaternion.identity,size),bounds=new Bounds(center,size),material=m};
                var data=new Input();
                for(int y=-10;y<=10;y++) for(int x=-10;x<=10;x++)
                    data.objects.Add(Box(new Vector3(x*.55f,y*.55f,8),Vector3.one*.32f,cyan));
                data.walls.Add(Box(new Vector3(-.5f,.4f,4),new Vector3(1.9f,2.3f,.1f),orange));
                return data.Prepare();
            }
            Camera Configure(int index,Camera source,RenderTexture target)
            {
                var cam=views[index].camera;
                Demo.ConfigurePreview(cam);
                cam.transform.SetPositionAndRotation(source ? source.transform.position : Vector3.zero,
                    source ? source.transform.rotation : Quaternion.identity);
                cam.orthographic=source && source.orthographic;
                cam.orthographicSize=source ? source.orthographicSize : 5;
                cam.fieldOfView=source ? source.fieldOfView : 60;
                cam.nearClipPlane=source ? source.nearClipPlane : .1f;
                cam.farClipPlane=source ? source.farClipPlane : 15;
                cam.cullingMask=1;
                cam.clearFlags=CameraClearFlags.SolidColor;
                cam.backgroundColor=index==0 ? Color.white : new Color(.05f,.06f,.09f,1);
                cam.targetTexture=target;
                cam.rect=new Rect(0,0,1,1);
                cam.aspect=1;
                cam.ResetProjectionMatrix();
                return cam;
            }
            static RenderParams Parameters(Camera c,Material m,Bounds b,ulong sceneMask) => new RenderParams(m){
                camera=c,worldBounds=b,layer=0,shadowCastingMode=ShadowCastingMode.Off,receiveShadows=false,
                overrideSceneCullingMask=true,sceneCullingMask=sceneMask
            };
            static void DrawAll(Camera cam,List<Part> group,Material replacement=null,MaterialPropertyBlock props=null)
            {
                if(group.Count==0) return;
                var mask=EditorSceneManager.GetSceneCullingMask(cam.scene);
                bool replace=replacement;
                foreach(var p in group)
                {
                    var direct=Parameters(cam,replace ? replacement : p.material,p.bounds,mask);
                    direct.matProps=props;
                    Graphics.RenderMesh(direct,p.mesh,0,p.matrix);
                }
            }
            void BuildDepth(Input data,Camera cam)
            {
                DrawAll(cam,data.walls,depth);
                cam.Render();
                for(int i=1;i<Levels;i++)
                {
                    int threads=(levels[i].width+7)/8;
                    compute.SetTexture(reduce,"_InputDepth",levels[i-1]);
                    compute.SetTexture(reduce,"_MaxDepth",levels[i]);
                    compute.Dispatch(reduce,threads,threads,1);
                }
            }

            void Dispatch(Input data,Camera cam)
            {
                int count=data.rows.Length;
                if(transforms==null || transforms.count!=count)
                {
                    transforms?.Release();visible?.Release();
                    transforms=null;visible=null;
                    transforms=new GraphicsBuffer(GraphicsBuffer.Target.Structured,count,48);
                    visible=new GraphicsBuffer(GraphicsBuffer.Target.Append,count,sizeof(uint));
                }
                transforms.SetData(data.rows);
                var mesh=data.objects[0].mesh;
                commands[0]=new GraphicsBuffer.IndirectDrawIndexedArgs{
                    indexCountPerInstance=mesh.GetIndexCount(0),startIndex=mesh.GetIndexStart(0),
                    baseVertexIndex=mesh.GetBaseVertex(0),instanceCount=0,startInstance=0
                };
                args.SetData(commands);
                visible.SetCounterValue(0);
                GeometryUtility.CalculateFrustumPlanes(cam,planes);
                for(int i=0;i<planes.Length;i++)
                {
                    var normal=planes[i].normal;
                    planeVectors[i]=new Vector4(normal.x,normal.y,normal.z,planes[i].distance);
                }
                compute.SetVectorArray("_Planes",planeVectors);
                var bounds=mesh.bounds;
                compute.SetVector("_Center",bounds.center);compute.SetVector("_Extent",bounds.extents);
                var view=cam.worldToCameraMatrix;
                compute.SetVector("_DepthAxis",-view.GetRow(2));
                compute.SetMatrix("_ViewProjection",GL.GetGPUProjectionMatrix(cam.projectionMatrix,true)*view);
                compute.SetFloat("_Near",cam.nearClipPlane);compute.SetFloat("_Far",cam.farClipPlane);
                compute.SetFloat("_YSign",SystemInfo.graphicsUVStartsAtTop ? -1 : 1);
                compute.SetInt("_UseDepth",depthActive ? 1 : 0);
                compute.SetInt("_Count",count);
                compute.SetBuffer(classify,"_Transforms",transforms); compute.SetBuffer(classify,"_Visible",visible);
                for(int i=0;i<Levels;i++) compute.SetTexture(classify,"_Level"+i,levels[i]);
                compute.Dispatch(classify,(count+63)/64,1,1);
                // DX11/12 DrawIndexedInstancedIndirect has InstanceCount at byte 4.
                GraphicsBuffer.CopyCount(visible,args,sizeof(uint));
            }

            MaterialPropertyBlock SetupLighting(Input data,int mode,bool specular)
            {
                draw.DisableKeyword("SD_LV");
                draw.DisableKeyword("SD_LV_SPECULAR");
                if(mode==0) return null;
                var prototype=data.objects[0];
                if(!prototype.mesh.HasVertexAttribute(VertexAttribute.Normal))
                    throw new InvalidOperationException("照明を試すには法線付きメッシュが必要です。");
                if(!lit)
                {
                    var shader=AssetDatabase.LoadAssetAtPath<Shader>("Assets/Teleology/Shaders/Moving.shader");
                    if(!shader || shader.name!=Planner.MovingShader || !shader.isSupported || ShaderUtil.ShaderHasError(shader))
                        throw new InvalidOperationException("Teleology の Moving.shader を確認してください。");
                    lit=Own(new Material(shader));
                }
                lit.DisableKeyword("SD_SOLID");
                lit.DisableKeyword("SD_LV");
                lit.DisableKeyword("SD_LV_SPECULAR");
                Builder.CopyUnlit(prototype.material,lit);
                var settings=new VolumeLighting(new Options{Specular=specular});
                settings.Apply(lit); settings.Apply(draw);
                if(mode!=2) return null;
                if(!atlas) atlas=Own(LightVolumeTest.CreateAtlas());
                return LightVolumeTest.Inputs(atlas,data.bounds.center);
            }
            public void Render(Input data,Camera source,bool useDepth,bool diagnostic,int volumeMode,bool specular)
            {
                depthActive=useDepth && data.walls.Count>0;
                inspection=depthActive && diagnostic;
                var z=depthActive ? Configure(0,source,levels[0]) : null;
                var a=Configure(1,source,reference);
                var b=Configure(2,source,indirect);
                try
                {
                    if(depthActive) BuildDepth(data,z);
                    Dispatch(data,b);
                    if(!inspection) { DrawAll(a,data.walls); DrawAll(b,data.walls); }
                    var synthetic=SetupLighting(data,volumeMode,specular);
                    DrawAll(a,data.objects,volumeMode==0 ? null : lit,synthetic);
                    a.Render();
                    var common=data.objects[0];
                    var src=common.material;
                    bool solid=src.shader.name=="Unlit/Color";
                    draw.SetColor("_Color",solid ? src.GetColor("_Color") : Color.white);
                    draw.SetTexture("_MainTex",solid ? Texture2D.whiteTexture : src.mainTexture);
                    draw.SetTextureScale("_MainTex",solid ? Vector2.one : src.mainTextureScale);
                    draw.SetTextureOffset("_MainTex",solid ? Vector2.zero : src.mainTextureOffset);
                    var props=synthetic ?? buffers;
                    props.SetBuffer("_Transforms",transforms);props.SetBuffer("_Visible",visible);
                    var rp=Parameters(b,draw,data.bounds,EditorSceneManager.GetSceneCullingMask(b.scene));
                    rp.matProps=props;
                    Graphics.RenderMeshIndirect(rp,common.mesh,args,1);
                    b.Render();
                    difference.SetTexture("_Other",indirect);
                    Graphics.Blit(reference,delta,difference);
                }
                finally {if(z) z.targetTexture=null;a.targetTexture=null;b.targetTexture=null;}
            }
            public string InspectLastDraw()
            {
                var data=new GraphicsBuffer.IndirectDrawIndexedArgs[1];
                args.GetData(data);
                uint n=data[0].instanceCount;
                int total=transforms.count;
                if(n>total) throw new InvalidOperationException("間接描画の個数が候補数を超えました。");
                return $"直前の GPU 引数    描画 {n:N0} / {total:N0} 個    除外 {total-n:N0} 個\n"+
                    $"1 個あたりのインデックス数 {data[0].indexCountPerInstance:N0}。視錐台と遮蔽による合計です。";
            }

            public void Dispose()
            {
                foreach(var v in views) v.Cleanup();
                transforms?.Release();visible?.Release();args?.Release();
                foreach(var item in owned) if(item) Object.DestroyImmediate(item);
            }
        }
    }
}
#endif
