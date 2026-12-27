#if UNITY_EDITOR && UNITY_6000_0_OR_NEWER
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace Teleology
{
    internal enum StereoMode { Separate, Shared, SharedDiffuse, SharedExact }

    internal static class StereoSettings
    {
        internal const string Pair="SD_PAIR", Vertex="SD_PAIR_DIFFUSE", Exact="SD_PAIR_EXACT";
        internal static readonly string[] Names={
            "左右別（0.5 と比較）",
            "両眼で形状を共有",
            "形状と VRCLV 頂点拡散光を共有（近似）",
            "画質優先で VRCLV 拡散光を共有"
        };
        internal static StereoMode Resolve(StereoMode mode,bool diffuse)
        {
            if(mode==StereoMode.SharedExact && !diffuse) return StereoMode.Shared;
            if(mode==StereoMode.SharedDiffuse && (!diffuse || QualitySettings.activeColorSpace!=ColorSpace.Linear))
                return StereoMode.Shared;
            return mode;
        }
        internal static void Apply(Material mat,StereoMode mode)
        {
            mat.DisableKeyword(Pair);
            mat.DisableKeyword(Vertex);
            mat.DisableKeyword(Exact);
            if(mode==StereoMode.Separate) return;
            var active=Resolve(mode,mat.IsKeywordEnabled("SD_LV") && !mat.IsKeywordEnabled("SD_LV_SPECULAR"));
            mat.EnableKeyword(active==StereoMode.SharedExact ? Exact : active==StereoMode.SharedDiffuse ? Vertex : Pair);
        }
        internal static string Advice(StereoMode mode)
        {
            if(mode==StereoMode.Separate) return "比較用に左右の処理を分けます。";
            string info="PC の Single Pass Instanced で有効。視差と片目だけの表示を維持し、投影前の計算を共有します。";
            if(mode==StereoMode.SharedExact)
                info+=" 面全体で同じと確認できる拡散光を共有します。明暗が変わる面では、可能な場合だけボリュームの選択を共有し、各眼の画素ごとに照明を計算します。VRCLV が無効の材質や鏡面反射ありの材質では形状だけ共有します。追加 Udon は 0 です。";
            if(mode==StereoMode.SharedDiffuse)
                info+=" 法線に応じた拡散光を頂点で評価します。大きな面や細い影で見た目が変わります。鏡面・Gamma は通常のピクセル照明を使います。";
            return info+" 共有のための追加処理で GPU の描画時間が増える場合があります。";
        }
    }

    public sealed class StereoSettingsWindow : EditorWindow
    {
        StereoMode mode=StereoMode.SharedExact;
        string status;
        [MenuItem("Tools/Teleology/Stereo Sharing")]
        static void Open()
        {
            var w=GetWindow<StereoSettingsWindow>("Stereo Sharing");
            w.minSize=new Vector2(480,420);
        }
        void OnGUI()
        {
            GUILayout.Label("GPU Expansion   /   Windows DX11",EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("変換済みの TeleologyBuilds のシーンを開きます。元のシーンと材質を残し、生成済みの GPU Expansion のみ別コピーで切り替えます。",MessageType.Info);
            mode=(StereoMode)EditorGUILayout.Popup("両眼描画",(int)mode,StereoSettings.Names);
            EditorGUILayout.HelpBox(StereoSettings.Advice(mode),MessageType.None);
            EditorGUILayout.HelpBox("複製には元の Blueprint ID が残ります。材質を外部から参照・変更している場合は使用しないでください。",MessageType.Warning);
            if(GUILayout.Button("別シーンに複製して切り替え",GUILayout.Height(30)))
            {
                try {status=Convert(mode);}
                catch(Exception e){status=e.Message;Debug.LogException(e);}
            }
            if(!string.IsNullOrEmpty(status)) EditorGUILayout.HelpBox(status,MessageType.Info);
        }
        const string Prefix=DrawWindow.Base+"/";
        static MeshRenderer[] Targets(Scene s) =>
            s.GetRootGameObjects().SelectMany(o=>o.GetComponentsInChildren<MeshRenderer>(true)).Where(r=>{
                var m=r.sharedMaterial;
                if(!m || !m.shader || m.shader.name!=Planner.ExpansionShader ||
                   !AssetDatabase.GetAssetPath(m).StartsWith(Prefix,StringComparison.Ordinal)) return false;
                var f=r.GetComponent<MeshFilter>();
                if(!f || !f.sharedMesh || f.sharedMesh.subMeshCount!=1 ||
                   f.sharedMesh.GetTopology(0)!=MeshTopology.Points || r.sharedMaterials.Length!=1 ||
                   !AssetDatabase.GetAssetPath(f.sharedMesh).StartsWith(Prefix,StringComparison.Ordinal) ||
                   !m.GetTexture("_SDFaces") || (!m.IsKeywordEnabled("SD_LOCAL") && !m.GetTexture("_Rows")) ||
                   r.HasPropertyBlock() || ShaderUtil.ShaderHasError(m.shader) || !m.shader.isSupported)
                    throw new InvalidOperationException("描画データまたはシェーダーを確認してください。 "+r.name);
                return true;
            }).ToArray();
        static string Convert(StereoMode mode)
        {
            var src=SceneManager.GetActiveScene();
            DrawWindow.Check(true);
            if(!src.path.StartsWith(Prefix,StringComparison.Ordinal) || SystemInfo.graphicsDeviceType!=GraphicsDeviceType.Direct3D11 ||
               EditorUserBuildSettings.activeBuildTarget!=BuildTarget.StandaloneWindows64)
                throw new InvalidOperationException("Windows x64 / DX11 の編集モードで TeleologyBuilds 内の保存済みシーンを 1 つ開いてください。");
            int n=Targets(src).Length;
            if(n==0) throw new InvalidOperationException("GPU Expansion がありません。元シーンの Optimizer で GPU Expansion を選択してください。");
            string origin=src.path,dir=DrawWindow.NewFolder("Stereo_"+mode);
            string path=dir+"/Stereo.unity";
            return DrawWindow.WithCopy(origin,path,dir,clone=>
            {
                var targets=Targets(clone);
                if(n!=targets.Length) throw new InvalidOperationException("複製後の対象数が異なります。");
                var copies=new Dictionary<Material,Material>();
                foreach(var r in targets)
                {
                    var srcMat=r.sharedMaterial;
                    if(!copies.TryGetValue(srcMat,out var m))
                    {
                        m=new Material(srcMat){name="Expansion_"+copies.Count.ToString("D5")};
                        StereoSettings.Apply(m,mode);
                        AssetDatabase.CreateAsset(m,dir+"/"+m.name+".mat");
                        if(!AssetDatabase.Contains(m)) throw new IOException("材質を複製できません。");
                        copies.Add(srcMat,m);
                    }
                    r.sharedMaterial=m;
                    Builder.Record(r);
                }
                int exact=copies.Values.Count(m=>m.IsKeywordEnabled(StereoSettings.Exact));
                int vertex=copies.Values.Count(m=>m.IsKeywordEnabled(StereoSettings.Vertex));
                int shape=copies.Values.Count(m=>m.IsKeywordEnabled(StereoSettings.Pair));
                DrawWindow.SaveCopy(clone,path,origin);
                string message=$"{StereoSettings.Names[(int)mode]}   Renderer {n} 個   材質 {copies.Count} 個\n"+
                    $"材質の設定   画質優先 {exact}   頂点近似 {vertex}   形状のみ {shape}   左右別 {copies.Count-exact-vertex-shape}\n{path}";
                File.WriteAllText(dir+"/Stereo.txt",message+"\nSource  "+origin);
                AssetDatabase.ImportAsset(dir+"/Stereo.txt");
                return message;
            });
        }
    }
}
#endif
