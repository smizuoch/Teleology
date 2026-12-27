#if UNITY_EDITOR && UNITY_6000_0_OR_NEWER
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Teleology
{
    public sealed class HiZProbe : EditorWindow
    {
        GameObject targets,solids;
        Transform probe;
        readonly Transform[] extra=new Transform[3];
        float radius=.5f;
        int choice=1;
        bool confirmed;
        string result;
        Vector2 scroll;
        static readonly string[] Sizes={"32  /  約 85 KiB","64  /  約 341 KiB","128  /  約 1.33 MiB","256  /  約 5.33 MiB"};

        [MenuItem("Tools/Teleology/Hi-Z Probe")]
        static void ShowPanel()
        {
            var w=GetWindow<HiZProbe>("Hi-Z Probe");
            w.minSize=new Vector2(410,440);
            w.targets=Selection.activeGameObject;
            w.confirmed=false;
        }
        void OnGUI()
        {
            scroll=EditorGUILayout.BeginScrollView(scroll);
            GUILayout.Label("Hi-Z Probe    /    Windows x64",EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("Resident・Moving・GPU Expansion・変換済み透明 / Cutout・変換済み GPU Particle Volumes に使用できます。不透明な固定 Cube または Occluder Static の実メッシュを選び、指定した視点の周囲だけで使える 6 方向の階層深度を事前計算します。",MessageType.Info);
            EditorGUI.BeginChangeCheck();
            targets=(GameObject)EditorGUILayout.ObjectField("描画対象の親",targets,typeof(GameObject),true);
            solids=(GameObject)EditorGUILayout.ObjectField("固定壁の親",solids,typeof(GameObject),true);
            probe=(Transform)EditorGUILayout.ObjectField("視点の基準位置",probe,typeof(Transform),true);
            for(int i=0;i<extra.Length;i++)
                extra[i]=(Transform)EditorGUILayout.ObjectField("追加位置 "+(i+1)+" (任意)",extra[i],typeof(Transform),true);
            if(extra.Any(t=>t))EditorGUILayout.HelpBox("2～4 地点ではメモリは表示の 4 倍です。基準位置の向きと半径を全地点で共有し、眼ごとに範囲内で最も近い地点を使います。各地点の向きで色・HDR・深度も比較します。",MessageType.Info);
            radius=EditorGUILayout.Slider("有効半径 (m)",radius,.1f,4f);
            choice=EditorGUILayout.Popup("各面の解像度",choice,Sizes);
            if(EditorGUI.EndChangeCheck()) {confirmed=false;result=null;}
            EditorGUILayout.HelpBox("固定モードの描画対象は生成後の Teleology | Fixed を選びます。基準位置には目の高さの空オブジェクトを使えます。視点が球の外、顔・撮影・鏡カメラ、境界付近では判定を省きます。",MessageType.None);
            EditorGUILayout.HelpBox("同じ Layer の標準 Unlit / Standard 不透明面が対象です。外部制御で壁を隠すと誤って消えることがあります。別シーンを開きます。Blueprint ID は元と同じです。",MessageType.Warning);
            confirmed=EditorGUILayout.ToggleLeft("壁が固定・常時表示で、非表示ギミックがない",confirmed);
            using(new EditorGUI.DisabledScope(!confirmed))
            if(GUILayout.Button("複製シーンで深度をベイク",GUILayout.Height(32)))
            {
                try { result=Create(targets,solids,probe,radius,32<<choice,extra); }
                catch(OperationCanceledException) {result="中止しました。";}
                catch(Exception e) {result=e.Message; Debug.LogException(e);}
                confirmed=false;
            }
            if(result!=null) EditorGUILayout.HelpBox(result,MessageType.Info);
            EditorGUILayout.EndScrollView();
        }
        internal sealed class Ref
        {
            readonly int[] indices;
            readonly string name;
            internal Ref(GameObject obj,Scene src)
            {
                if(!obj || obj.scene!=src || EditorSceneManager.IsPreviewSceneObject(obj))
                    throw new InvalidOperationException("現在のシーン内のオブジェクトを指定してください。");
                name=obj.name;
                var path=new Stack<int>();
                for(var t=obj.transform;t;t=t.parent) path.Push(t.GetSiblingIndex());
                indices=path.ToArray();
            }
            internal GameObject Resolve(Scene scene)
            {
                var t=scene.GetRootGameObjects().Single(g=>g.transform.GetSiblingIndex()==indices[0]).transform;
                for(int i=1;i<indices.Length;i++) t=t.GetChild(indices[i]);
                if(t.name!=name) throw new InvalidOperationException("複製したシーンの階層が変わりました。");
                return t.gameObject;
            }
        }
        static string Create(GameObject root,GameObject walls,Transform anchor,float r,int size,Transform[] extras)
        {
            var src=SceneManager.GetActiveScene();
            DrawWindow.Check(true);
            if(EditorUserBuildSettings.activeBuildTarget!=BuildTarget.StandaloneWindows64 ||
               !SystemInfo.SupportsTextureFormat(TextureFormat.RGFloat))
                throw new InvalidOperationException("Windows x64 と RGFloat 対応が必要です。");
            var a=new Ref(root,src); var b=new Ref(walls,src); var anchors=new[]{anchor}.Concat(extras.Where(t=>t)).Distinct().Select(t=>new Ref(t?t.gameObject:null,src)).ToArray();
            if(root.transform.IsChildOf(walls.transform) || walls.transform.IsChildOf(root.transform))
                throw new InvalidOperationException("対象と壁には独立した階層を指定してください。");
            string origin=src.path,dir=DrawWindow.NewFolder("HiZ");
            string output=dir+"/"+src.name+"_HiZ.unity";
            try
            {
                return DrawWindow.WithCopy(origin,output,dir,clone=>
                {
                    var points=anchors.Select(c=>c.Resolve(clone).transform).ToArray();
                    var reference=points.Length<2?null:new SDVisibilityBaseline(new SDQuality(
                        points.Select((t,i)=>new SDView(t.position,t.rotation,"地点 "+(i+1))),512));
                    string message=Bake(a.Resolve(clone),b.Resolve(clone),points,r,size,dir);
                    DrawWindow.SaveCopy(clone,output,origin);
                    reference?.Verify("複数地点 Hi-Z 再読込");
                    if(reference!=null)message+="\n各地点の両眼で色・HDR・深度一致";
                    return message+"\n"+output;
                });
            }
            finally {EditorUtility.ClearProgressBar();}
        }

        internal static bool Receiver(MeshRenderer r)
        {
            if(!r || !r.enabled || !r.gameObject.activeInHierarchy || r.forceRenderingOff ||
               r.isPartOfStaticBatch || r.additionalVertexStreams || r.enlightenVertexStream ||
               r.shadowCastingMode==UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly ||
               (GameObjectUtility.GetStaticEditorFlags(r.gameObject)&StaticEditorFlags.BatchingStatic)!=0 ||
               !r.TryGetComponent<MeshFilter>(out var filter) || !filter.sharedMesh) return false;
            var m=r.sharedMaterial;
            bool particle=ParticleVolumesWindow.IsConverted(m);
            if((r.HasPropertyBlock() && !particle) || r.sharedMaterials.Length!=1 || !m || !m.shader || !m.shader.isSupported ||
               (!particle && !ShaderCatalog.IsAlpha(m.shader.name) && m.shader.name!=Planner.MovingShader && m.shader.name!=Planner.ShaderName && m.shader.name!=Planner.ExpansionShader) ||
               !AssetDatabase.GetAssetPath(m.shader).StartsWith("Assets/Teleology/Shaders/",StringComparison.Ordinal) ||
               !m.HasProperty("_SDHDepth") || !m.HasProperty("_SDHalf") || !m.HasProperty("_SDCenter") ||
               !float.IsFinite(((Vector3)m.GetVector("_SDCenter")).sqrMagnitude) || ShaderUtil.ShaderHasError(m.shader)) return false;
            Vector3 half=m.GetVector("_SDHalf");
            return float.IsFinite(half.sqrMagnitude) && half.sqrMagnitude>0 && half.x>=0 && half.y>=0 && half.z>=0;
        }

        internal static bool Grid(Material m)=>m.IsKeywordEnabled("SD_HIZ_GRID") || m.IsKeywordEnabled("SD_HIZ_GRID_FIXED");
        internal static bool HasDepth(Material m)=>Grid(m) || m.IsKeywordEnabled("SD_HIZ") || m.IsKeywordEnabled("SD_HIZ_FIXED");

        internal static void UseMode(Material m,bool grid,bool fixedReads)
        {
            m.DisableKeyword("SD_HIZ");
            m.DisableKeyword("SD_HIZ_FIXED");
            m.DisableKeyword("SD_HIZ_GRID");
            m.DisableKeyword("SD_HIZ_GRID_FIXED");
            string keyword=(grid?"SD_HIZ_GRID":"SD_HIZ")+(fixedReads?"_FIXED":"");
            m.EnableKeyword(keyword);
            if(!m.IsKeywordEnabled(keyword))throw new IOException("Hi-Z の設定に失敗しました。");
        }

        static string Bake(GameObject root,GameObject walls,Transform[] anchors,float radius,int size,string dir)
        {
            if(!(radius>=.1f && radius<=4f) || size<32 || size>256 || (size&(size-1))!=0)
                throw new InvalidOperationException("Hi-Z の半径または解像度が不正です。");
            var renderers=root.GetComponentsInChildren<MeshRenderer>(true).Where(Receiver).ToArray();
            if(renderers.Length==0) throw new InvalidOperationException("有効な Resident / Moving / GPU Expansion / 変換済み透明 / Cutout / 変換済み GPU Particle Volumes がありません。");
            int layer=renderers[0].gameObject.layer;
            if(renderers.Any(r=>r.gameObject.layer!=layer))
                throw new InvalidOperationException("描画対象は同一 Layer に絞ってください。");
            var anchor=anchors[0];
            var centers=anchors.Select(t=>t.position).ToArray();
            bool grid=centers.Length>1;
            if(centers.Any(c=>!float.IsFinite(c.magnitude) || c.magnitude>2000))
                throw new InvalidOperationException("視点の基準位置は原点から 2 km 以内にしてください。");
            var right=anchor.right; var up=anchor.up; var forward=anchor.forward;
            HiZMath.Axis Axis(Vector3 d) => new HiZMath.Axis(Vector3.Dot(d,right),Vector3.Dot(d,up),Vector3.Dot(d,forward));
            var log=new StringBuilder();
            var layers=centers.Select(_=>new HiZMath.Pixel[size*size*8]).ToArray();
            int stamped=0;
            var cubes=walls.GetComponentsInChildren<MeshRenderer>(true);
            var lod=SDOccPanels.Lods(root.scene);
            for(int i=0;i<cubes.Length;i++)
            {
                if(i%4==0 && EditorUtility.DisplayCancelableProgressBar("Teleology Hi-Z","固定壁を検査中",(float)i/cubes.Length))
                    throw new OperationCanceledException();
                var cube=cubes[i];
                if(cube.gameObject.layer!=layer) {log.AppendLine("Layer 不一致   "+cube.name);continue;}
                if(lod.Contains(cube)) {log.AppendLine("LOD 除外   "+cube.name); continue;}
                WallData[] panels;
                try {panels=SDOccPanels.Read(cube,lod,true);}
                catch(Exception e) when(e is UnityException || e is ArgumentException || e is InvalidOperationException)
                {log.AppendLine(cube.name+"   "+e.Message);continue;}
                int accepted=0;
                foreach(var panel in panels)
                for(int slot=0;slot<centers.Length;slot++)
                {
                    var offset=panel.Center-centers[slot];
                    Vector3 n=-(Vector3)panel.Normal,u=panel.U,v=panel.V;
                    float plane=Vector3.Dot(offset,n);
                    if(plane-radius<=.05f || plane-radius<=.08f*(offset.magnitude+radius+panel.U.w+panel.V.w) ||
                        panel.U.w<=radius+.015f || panel.V.w<=radius+.015f) continue;
                    if((stamped&31)==0 && EditorUtility.DisplayCancelableProgressBar("Teleology Hi-Z",
                        "実メッシュの面をベイク中",(float)i/cubes.Length))
                        throw new OperationCanceledException();
                    HiZMath.Stamp(layers[slot],size,Axis(n),Axis(u),Axis(v),plane,
                        Vector3.Dot(offset,u),Vector3.Dot(offset,v),panel.U.w,panel.V.w,radius);
                    stamped++;accepted++;
                }
                log.AppendLine(cube.name+"    確認した前面 "+accepted+" / "+(panels.Length*centers.Length));
            }
            int covered=0;
            for(int slot=0;slot<centers.Length;slot++)
            {
                int count=layers[slot].Count(x=>x.Near>0);
                covered+=count;
                log.AppendLine($"地点 {slot+1}   {centers[slot]}   {100.0*count/(size*size*6):F1}%");
            }
            var pixels=HiZMath.Join(layers,size);
            int scale=grid?2:1;
            if(covered==0) throw new InvalidOperationException("保証できる遮蔽範囲がありません。壁・Layer・視点を確認し、半径を小さくしてください。");
            var tex=new Texture2D(size*4*scale,size*2*scale,TextureFormat.RGFloat,true,true)
                {name="HiZ Depth",filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp,anisoLevel=0};
            try
            {
                for(int i=0;i<tex.mipmapCount;i++)
                {
                    tex.SetPixelData(pixels,i);
                    if(i+1<tex.mipmapCount)
                        pixels=HiZMath.Reduce(pixels,Math.Max(1,tex.width>>i),Math.Max(1,tex.height>>i));
                }
                tex.Apply(false,false);
                AssetDatabase.CreateAsset(tex,dir+"/Depth.asset");
                if(!AssetDatabase.Contains(tex)) throw new IOException("深度アセットを保存できません。");
            }
            catch { if(!AssetDatabase.Contains(tex)) UnityEngine.Object.DestroyImmediate(tex);throw;}
            var copies=new Dictionary<Material,Material>();
            foreach(var e in renderers)
            {
                var src=e.sharedMaterial;
                if(!copies.TryGetValue(src,out var mat))
                {
                    mat=new Material(src);
                    mat.SetTexture("_SDHDepth",tex);
                    for(int slot=0;slot<4;slot++)
                    {
                        Vector4 p=Vector4.zero;
                        if(slot<centers.Length){p=centers[slot];p.w=radius;}
                        mat.SetVector(slot==0?"_SDHEye":"_SDHEye"+slot,p);
                    }
                    mat.SetVector("_SDHU",new Vector4(right.x,right.y,right.z,size));
                    mat.SetVector("_SDHV",new Vector4(up.x,up.y,up.z,tex.mipmapCount-(grid?4:3)));
                    mat.SetVector("_SDHN",forward);
                    UseMode(mat,grid,false);
                    AssetDatabase.CreateAsset(mat,dir+"/HiZ_"+copies.Count.ToString("D4")+".mat");
                    if(!AssetDatabase.Contains(mat) || !HasDepth(mat) ||
                       mat.GetTexture("_SDHDepth")!=tex) throw new IOException("材質を保存できません。");
                    copies.Add(src,mat);
                }
                e.sharedMaterial=mat;
                Builder.Record(e);
            }
            string message=$"対象 Renderer {renderers.Length}、採用候補 {stamped} 面 / 壁 Renderer {cubes.Length} 個、深度の有効範囲 {100.0*covered/(size*size*6*centers.Length):F1}%";
            string report=dir+"/Probe.txt";
            File.WriteAllText(report,message+"\n有効範囲は 6 面のベースレベルにある有効セルの比率です。描画削減率ではありません。\n"+
                $"地点 {centers.Length}  深度 {tex.width} × {tex.height}  {tex.GetRawTextureData<byte>().Length} bytes  半径 {radius} m  解像度 {size}  Layer {layer}\n"+log.ToString());
            AssetDatabase.ImportAsset(report);
            return message;
        }
    }
}
#endif
