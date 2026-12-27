#if UNITY_EDITOR && UNITY_6000_0_OR_NEWER
using System;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object=UnityEngine.Object;

namespace Teleology
{
    internal static class LightVolumeTest
    {
        const int Count=9;
        [MenuItem("Tools/Teleology/Run Light Volumes Test")]
        static void Run()
        {
            try
            {
                var origin=SceneManager.GetActiveScene();
                DrawWindow.Check(false);
                if(EditorUserBuildSettings.activeBuildTarget!=BuildTarget.StandaloneWindows64 ||
                   !SystemInfo.supports3DTextures || !SystemInfo.SupportsTextureFormat(TextureFormat.RGBAFloat))
                    throw new InvalidOperationException("Windows x64 と RGBAFloat 3D テクスチャ対応が必要です。");
                if(!EditorUtility.DisplayDialog("Light Volumes Test",
                    "一時シーンで変換・画像比較を行います。画像と生成物は Assets/TeleologyBuilds に残ります。VRCLV Manager は不要です。",
                    "開始","戻る")) return;
                var message=Execute(origin);
                Debug.Log(message);
                EditorUtility.DisplayDialog("Light Volumes Test",message,"OK");
            }
            catch(Exception e)
            {
                Debug.LogException(e);
                EditorUtility.DisplayDialog("Light Volumes Test",e.Message,"OK");
            }
        }

        internal static Texture3D CreateAtlas()
        {
            var atlas=new Texture3D(6,2,2,TextureFormat.RGBAFloat,false)
                {filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp};
            try { Fill(atlas); return atlas; }
            catch { Object.DestroyImmediate(atlas); throw; }
        }
        static void Fill(Texture3D atlas)
        {
            var pixels=new Vector4[24];
            for(int z=0;z<2;z++) for(int y=0;y<2;y++) for(int x=0;x<2;x++)
            {
                int i=x+6*y+12*z;
                pixels[i]=new Vector4(.30f+.30f*x,.38f+.25f*y,.34f+.24f*z,-.11f);
                pixels[i+2]=new Vector4(.15f,-.04f,.07f,.07f);
                pixels[i+4]=new Vector4(.04f,.15f,-.09f,-.20f);
            }
            atlas.SetPixelData(pixels,0);
            atlas.Apply(false,false);
        }
        internal static MaterialPropertyBlock Inputs(Texture3D atlas,Vector3 offset=default)
        {
            var b=new MaterialPropertyBlock();
            b.SetFloat("_UdonLightVolumeEnabled",1);
            b.SetFloat("_UdonLightVolumeVersion",3);
            b.SetFloat("_UdonLightVolumeCount",1);
            b.SetFloat("_UdonLightVolumeAdditiveCount",0);
            b.SetFloat("_UdonLightVolumeAdditiveMaxOverdraw",0);
            b.SetFloat("_UdonLightVolumeProbesBlend",0);
            b.SetFloat("_UdonLightVolumeSharpBounds",1);
            b.SetFloat("_UdonPointLightVolumeCount",0);
            b.SetFloat("_UdonClusteringEnabled",0);
            b.SetTexture("_UdonLightVolume",atlas);
            var matrix=new Matrix4x4[32];matrix[0]=Matrix4x4.Scale(Vector3.one*.125f)*Matrix4x4.Translate(-offset);
            var bounds=new Vector4[32];bounds[0]=Vector4.one*64;
            var tint=new Vector4[32];tint[0]=new Vector4(1,1,1,0);
            var uv=new Vector4[96];
            uv[0]=new Vector4(.5f/6,.25f,.25f,1f/6);
            uv[1]=new Vector4(2.5f/6,.25f,.25f,.5f);
            uv[2]=new Vector4(4.5f/6,.25f,.25f,.5f);
            b.SetMatrixArray("_UdonLightVolumeInvWorldMatrix",matrix);
            b.SetVectorArray("_UdonLightVolumeInvLocalEdgeSmooth",bounds);
            b.SetVectorArray("_UdonLightVolumeUvwScale",uv);
            b.SetVectorArray("_UdonLightVolumeColor",tint);
            return b;
        }

        static GameObject Group(Material material,Mesh cube)
        {
            var root=new GameObject("SD test");
            for(int i=0;i<Count;i++)
            {
                var tile=new GameObject("Box"+i);
                tile.transform.SetParent(root.transform,false);
                tile.transform.localPosition=new Vector3((i%3-1)*1.55f,(i/3-1)*1.55f,(i%4-1)*.3f);
                tile.transform.localScale=new Vector3(.56f+.09f*(i%4),.92f-.04f*(i%3),.54f);
                tile.transform.localRotation=Quaternion.Euler(10+i*5,-36+i*9,7*i);
                tile.AddComponent<MeshFilter>().sharedMesh=cube;
                var r=tile.AddComponent<MeshRenderer>();
                r.sharedMaterial=material;
                r.shadowCastingMode=ShadowCastingMode.Off;
            }
            root.transform.localScale=new Vector3(1.08f,.87f,1.23f);
            root.transform.rotation=Quaternion.Euler(7,11,-3);
            return root;
        }
        static void Move(Transform t,bool individual)
        {
            if(individual)
            {
                for(int i=0;i<Count;i++)
                {
                    var a=t.Find("Box"+i);
                    a.localPosition+=new Vector3((i%3-1)*.2f,.15f,-.25f);
                    a.localRotation=Quaternion.Euler(-22+i*3,-24+i*10,19);
                    a.localScale=Vector3.Scale(a.localScale,new Vector3(1.2f,.77f,1.1f));
                }
            }
            else
            {
                t.position=new Vector3(.23f,.08f,.54f);
                t.rotation=Quaternion.Euler(-16,-21,9);
                t.localScale=new Vector3(.87f,1.09f,.76f);
            }
        }
        static int Different(Color32[] a,Color32[] b) => Demo.Changed(a,b,6);
        static bool Check(Strategy kind,Camera camera,Mesh mesh,Material original,Material reference,
            Texture3D atlas,string parent,StringBuilder report)
        {
            string guid=AssetDatabase.CreateFolder(parent,kind.ToString());
            string folder=AssetDatabase.GUIDToAssetPath(guid);
            if(string.IsNullOrEmpty(folder)) throw new IOException(parent);
            bool individual=kind==Strategy.Moving || kind==Strategy.ExpansionMoving;
            var opt=new Options{Motion=individual ? Motion.Individual : Motion.Group,
                Mode=individual ? Strategy.Auto : kind==Strategy.Packed ? Strategy.Packed : Strategy.Resident,
                Expand=kind==Strategy.Expansion || kind==Strategy.ExpansionMoving,Minimum=2,Span=32,
                LightVolumes=true,Specular=false,Additive=false,Strength=1,Metallic=0,Bias=0};
            var actual=Group(original,mesh);
            var plan=Planner.Scan(actual,opt);
            if(plan.Total!=Count || plan.Skipped!=0 || plan.Batches.Count!=1 || plan.Batches[0].Kind!=kind)
                throw new InvalidOperationException(kind+" のテスト変換を確認してください。\n"+plan.Summary());
            new Builder(folder).Run(plan,false);
            var expected=Group(reference,mesh);
            SceneManager.MoveGameObjectToScene(expected,camera.scene);
            SceneManager.MoveGameObjectToScene(actual,camera.scene);
            var targets=actual.GetComponentsInChildren<MeshRenderer>().Where(r=>r.enabled).ToArray();
            if(targets.Length!=(individual ? Count : 1)) throw new InvalidOperationException(kind+" の描画数が不正です。");
            if(opt.Expand && targets.Any(r=>!r.sharedMaterial.IsKeywordEnabled(StereoSettings.Exact) ||
                r.sharedMaterial.IsKeywordEnabled(StereoSettings.Vertex) || r.sharedMaterial.IsKeywordEnabled(StereoSettings.Pair)))
                throw new InvalidOperationException(kind+" の VRCLV 画質優先の設定が不正です。");
            var block=Inputs(atlas);
            Color32[] Capture(bool candidate,string name)
            {
                expected.SetActive(!candidate);
                actual.SetActive(candidate);
                if(candidate) foreach(var r in targets) r.SetPropertyBlock(block);
                return Demo.Capture(camera,folder+"/"+name+".png");
            }
            var first=Capture(false,"Reference");
            var initial=Capture(true,"Converted");
            Move(expected.transform,individual);Move(actual.transform,individual);
            var second=Capture(false,"ReferenceMoved");
            var moved=Capture(true,"ConvertedMoved");
            block.SetFloat("_UdonLightVolumeEnabled",0);
            var off=Capture(true,"Disabled");
            int start=Different(first,initial),end=Different(second,moved),motion=Different(first,second);
            int foreground=second.Count(c=>c.r>40 || c.g>40 || c.b>40);
            int white=off.Count(c=>c.r>=249 && c.g>=249 && c.b>=249);
            int changed=Different(off,moved);
            bool pass=foreground>10000 && motion>5000 && changed>foreground*.9 &&
                Math.Abs(white-foreground)<foreground*.01 && Math.Max(start,end)<=foreground*.005;
            report.AppendLine($"{kind}    {(pass ? "PASS" : "要確認")}   {start} / {end}   無効化で変化 {changed}");
            foreach(var r in targets) r.SetPropertyBlock(null);
            Object.DestroyImmediate(expected);
            Object.DestroyImmediate(actual);
            Demo.ImportImages(folder);
            return pass;
        }
        internal static void Preview(Scene origin,Action<Camera,Texture3D> render)
        {
            var oldSelection=Selection.objects;
            var oldRT=RenderTexture.active;
            var scratch=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Additive);
            PreviewRenderUtility preview=null;
            Texture3D atlas=null;
            try
            {
                preview=new PreviewRenderUtility();
                // Unity 6 returns false if the additive scene is already active.
                if(SceneManager.GetActiveScene()!=scratch) SceneManager.SetActiveScene(scratch);
                if(!scratch.IsValid() || !scratch.isLoaded || SceneManager.GetActiveScene()!=scratch)
                    throw new InvalidOperationException("一時シーンを開けません。");
                var cam=preview.camera;
                Demo.ConfigurePreview(cam);
                cam.clearFlags=CameraClearFlags.SolidColor;cam.backgroundColor=Color.black;
                cam.aspect=1;cam.farClipPlane=20;
                atlas=CreateAtlas();
                render(cam,atlas);
            }
            finally
            {
                RenderTexture.active=oldRT;
                preview?.Cleanup();
                if(origin.IsValid() && origin.isLoaded) SceneManager.SetActiveScene(origin);
                if(scratch.IsValid() && scratch.isLoaded) EditorSceneManager.CloseScene(scratch,true);
                if(atlas) Object.DestroyImmediate(atlas);
                Selection.objects=oldSelection;
            }
        }

        static string Execute(Scene origin)
        {
            var solid=Shader.Find("Unlit/Color");
            var analytic=Shader.Find("Hidden/Teleology/LightVolumeReference");
            var mesh=Resources.GetBuiltinResource<Mesh>("Cube.fbx");
            if(!mesh || !solid || !analytic || !analytic.isSupported || ShaderUtil.ShaderHasError(analytic))
                throw new InvalidOperationException("基準用シェーダーと標準 Cube を確認してください。");
            var report=new StringBuilder();
            var path=DrawWindow.NewFolder("CheckLightVolumes");
            bool expansion=SystemInfo.graphicsDeviceType==GraphicsDeviceType.Direct3D11 &&
                SystemInfo.supportsGeometryShaders && SystemInfo.graphicsShaderLevel>=50;
            bool pass=true;
            Material source=null,reference=null;
            try
            {
                Preview(origin,(cam,atlas)=>
                {
                    cam.transform.SetPositionAndRotation(new Vector3(0,0,-8),Quaternion.identity);
                    cam.orthographic=true;cam.orthographicSize=3.25f;cam.nearClipPlane=.1f;
                    source=new Material(solid){color=Color.white};
                    reference=new Material(analytic);
                    foreach(var kind in new[]{Strategy.Resident,Strategy.Moving,Strategy.Packed,Strategy.Expansion,Strategy.ExpansionMoving})
                    {
                        if(!expansion && (kind==Strategy.Expansion || kind==Strategy.ExpansionMoving)) continue;
                        pass&=Check(kind,cam,mesh,source,reference,atlas,path,report);
                    }
                });
            }
            finally
            {
                if(reference) Object.DestroyImmediate(reference);
                if(source) Object.DestroyImmediate(source);
            }
            report.Insert(0,"VRCLV v3 合成入力   "+(pass ? "PASS" : "要確認")+"\n差分画素数   移動前 / 移動後\n");
            if(!expansion) report.AppendLine("Expansion 2 方式は未検査です（Direct3D 11、SM 5.0 が必要）。");
            if(!pass) report.AppendLine("未使用のテスト用プロジェクトでも確認し、VRCLV の機能除外設定とシェーダー入力を確認してください。");
            report.AppendLine(path);
            File.WriteAllText(path+"/Result.txt",report.ToString());
            AssetDatabase.ImportAsset(path+"/Result.txt");
            return report.ToString();
        }
    }
}
#endif
