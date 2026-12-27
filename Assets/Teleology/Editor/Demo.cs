#if UNITY_EDITOR && UNITY_6000_0_OR_NEWER
using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;

namespace Teleology
{
    internal static class Demo
    {
        const int Size=640;
        static readonly Color32 Clear=new Color32(5,9,16,255);
        static Material MaterialAt(string shader,string name,Color color)
        {
            Shader s=Shader.Find(shader);
            if(!s) throw new InvalidOperationException(shader+" が見つかりません。");
            var m=new Material(s){name=name};
            if(m.HasProperty("_Color")) m.SetColor("_Color",color);
            return m;
        }
        static MeshRenderer Place(Transform root,Material mat,int i,int x,int y,Mesh mesh)
        {
            var go=new GameObject("Tile "+i);
            go.transform.SetParent(root,false);
            go.transform.localPosition=new Vector3(x-15.5f,y-15.5f,Mathf.Sin(i*0.12f));
            go.transform.localScale=new Vector3(.56f+.10f*Mathf.Cos(i*.8f),.7f,.18f);
            go.transform.localRotation=Quaternion.Euler((i%5)*7,(i%3)*9,i*11%80);
            go.AddComponent<MeshFilter>().sharedMesh=mesh;
            var r=go.AddComponent<MeshRenderer>();
            r.shadowCastingMode=ShadowCastingMode.Off; r.sharedMaterial=mat;
            GameObjectUtility.SetStaticEditorFlags(go,StaticEditorFlags.BatchingStatic);
            return r;
        }
        internal static Color32[] Capture(Camera c,string file)
        {
            var old=RenderTexture.active; var target=c.targetTexture;
            var rt=RenderTexture.GetTemporary(Size,Size,24,RenderTextureFormat.ARGB32);
            var img=new Texture2D(Size,Size,TextureFormat.RGBA32,false);
            bool previous=ShaderUtil.allowAsyncCompilation;
            try
            {
                ShaderUtil.allowAsyncCompilation=false;
                c.targetTexture=rt; c.Render();
                RenderTexture.active=rt;
                img.ReadPixels(new Rect(0,0,Size,Size),0,0); img.Apply();
                File.WriteAllBytes(file,img.EncodeToPNG());
                return img.GetPixels32();
            }
            finally
            {
                ShaderUtil.allowAsyncCompilation=previous;
                c.targetTexture=target; RenderTexture.active=old;
                RenderTexture.ReleaseTemporary(rt); Object.DestroyImmediate(img);
            }
        }
        internal static void ConfigurePreview(Camera cam)
        {
            cam.enabled=false;cam.allowHDR=false;cam.allowMSAA=false;cam.useOcclusionCulling=false;
            cam.stereoTargetEye=StereoTargetEyeMask.None;
        }

        internal static int Diff(Color32 a,Color32 b) =>
            Math.Max(Math.Max(Math.Abs(a.r-b.r),Math.Abs(a.g-b.g)),Math.Abs(a.b-b.b));

        internal static int Changed(Color32[] a,Color32[] b,int threshold)
        {
            int count=0;
            for(int i=0;i<a.Length;i++) if(Diff(a[i],b[i])>threshold) count++;
            return count;
        }

        internal static void ImportImages(string folder)
        {
            foreach(var file in Directory.GetFiles(folder,"*.png"))
                AssetDatabase.ImportAsset(file.Replace('\\','/'));
        }

        public static string Run()
        {
            string dir=DrawWindow.NewFolder("Check");
            var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            var camera=new GameObject("TestCamera").AddComponent<Camera>();
            camera.transform.position=new Vector3(0,0,-26);
            camera.clearFlags=CameraClearFlags.SolidColor; camera.backgroundColor=Clear;
            camera.orthographic=true; camera.orthographicSize=17;
            camera.allowHDR=false; camera.allowMSAA=false; camera.useOcclusionCulling=false;
            RenderSettings.fog=false;
            var root=new GameObject("Fixed demo");
            var cube=GameObject.CreatePrimitive(PrimitiveType.Cube);
            Mesh mesh=cube.GetComponent<MeshFilter>().sharedMesh;
            Object.DestroyImmediate(cube);
            var colors=new Material[5];
            for(int i=0;i<colors.Length;i++)
            {
                colors[i]=MaterialAt("Unlit/Color","Color"+i,Color.HSVToRGB(.42f+i*.047f,.78f,1));
                AssetDatabase.CreateAsset(colors[i],dir+"/Color"+i+".mat");
            }
            var tex=new Texture2D(2,2,TextureFormat.RGBA32,false){filterMode=FilterMode.Point};
            tex.SetPixels(new[]{Color.yellow,Color.red,Color.cyan,Color.white});tex.Apply();
            AssetDatabase.CreateAsset(tex,dir+"/Checker.asset");
            var mapped=MaterialAt("Unlit/Texture","Mapped",Color.white);
            mapped.mainTexture=tex; mapped.mainTextureScale=new Vector2(1.5f,1);
            mapped.mainTextureOffset=new Vector2(.1f,.2f);
            AssetDatabase.CreateAsset(mapped,dir+"/Mapped.mat");
            var stripe=MaterialAt("Unlit/Texture","Stripe",Color.white);
            stripe.mainTexture=tex; stripe.mainTextureScale=new Vector2(3,1);
            AssetDatabase.CreateAsset(stripe,dir+"/Stripe.mat");
            var lit=MaterialAt("Standard","Native",Color.white);
            lit.enableInstancing=false;
            AssetDatabase.CreateAsset(lit,dir+"/Standard.mat");
            for(int i=0;i<1024;i++)
            {
                int y=i/32;
                Material mat=y<24 ? colors[i%5] : y<30 ? mapped : y==30 ? stripe : lit;
                Place(root.transform,mat,i,i%32,y,mesh);
            }
            var control=Place(root.transform,lit,1024,0,0,mesh);
            control.gameObject.name="Disabled control"; control.enabled=false;
            var animated=Place(root.transform,colors[0],1025,0,0,mesh);
            animated.gameObject.name="Animated control";
            animated.gameObject.AddComponent<Animator>();
            animated.transform.position=new Vector3(0,0,2000);
            var options=new Options{Cap=64,Minimum=4,Span=36};
            var original=dir+"/Sample.unity";
            if(!EditorSceneManager.SaveScene(scene,original)) throw new IOException(original);
            var plan=Planner.Scan(root,options);
            if(plan.Taken!=992 || plan.Native!=32 || plan.Skipped!=2 ||
                !plan.Batches.Any(b=>b.Kind==Strategy.Resident) || !plan.Batches.Any(b=>b.Kind==Strategy.Packed))
                throw new InvalidOperationException("テスト分類に失敗。\n"+plan.Summary());
            var a=Capture(camera,dir+"/Before.png");
            var output=DrawWindow.BuildCopy(root,options,plan);
            EditorSceneManager.OpenScene(output,OpenSceneMode.Single);
            var check=GameObject.Find("Fixed demo");
            var originalRows=check.GetComponentsInChildren<MeshRenderer>(true);
            lit=AssetDatabase.LoadAssetAtPath<Material>(dir+"/Standard.mat");
            if(!lit || originalRows.Count(r=>r.enabled && r.sharedMaterial.shader.name=="Standard")!=32 ||
                originalRows.Count(r=>r.enabled)!=33 || check.transform.Find("Disabled control").GetComponent<MeshRenderer>().enabled ||
                !check.transform.Find("Animated control").GetComponent<MeshRenderer>().enabled ||
                lit.enableInstancing || !originalRows.Where(r=>r.sharedMaterial.shader.name=="Standard" && r.enabled).All(r=>r.sharedMaterial.enableInstancing))
                throw new InvalidOperationException("元の材質、Native または除外設定を確認してください。");
            var proxy=GameObject.Find("Teleology | Fixed");
            if(!proxy || proxy.GetComponentsInChildren<MeshRenderer>().Length!=plan.Proxies)
                throw new InvalidOperationException("保存後の描画グループ数が一致しません。");
            Color32[] b=Capture(GameObject.Find("TestCamera").GetComponent<Camera>(),dir+"/After.png");
            int changed=0,visible=0,pink=0;
            for(int i=0;i<a.Length;i++)
            {
                if(Diff(a[i],a[0])>12) visible++;
                if(Diff(a[i],b[i])>8) changed++;
                if(b[i].r>245 && b[i].b>245 && b[i].g<15) pink++;
            }
            bool pass=visible>a.Length/6 && changed<=visible*.005 && pink==0;
            string report=$"{(pass ? "PASS" : "要確認")}   {Size} × {Size}\n背景と異なる画素 {visible:N0}   差分 > 8/255 が {changed:N0} 画素   ピンク {pink:N0}\n"+
                $"A   {original}\nB   {output}\n画像と結果   {dir}\n"+plan.Summary();
            File.WriteAllText(dir+"/ImageTest.txt",report);
            foreach(string name in new[]{"Before.png","After.png","ImageTest.txt"}) AssetDatabase.ImportAsset(dir+"/"+name);
            return report;
        }
    }
}
#endif
