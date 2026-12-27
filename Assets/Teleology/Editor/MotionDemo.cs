#if UNITY_EDITOR && UNITY_6000_0_OR_NEWER
using System;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;

namespace Teleology
{
    internal static class MotionDemo
    {
        const string Root="Moving props", Wall="Opaque wall", Eye="Viewer";
        static Material Solid(string dir,string file,Color color)
        {
            var shader=Shader.Find("Unlit/Color");
            if(!shader) throw new InvalidOperationException("Unlit/Color を使用できません。");
            var mat=new Material(shader){color=color};
            AssetDatabase.CreateAsset(mat,dir+"/"+file+".mat");
            return mat;
        }
        static MeshRenderer Box(string name,Transform parent,Material material,Vector3 position,Vector3 scale)
        {
            var go=GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name=name;
            Object.DestroyImmediate(go.GetComponent<BoxCollider>());
            go.transform.SetParent(parent,false);
            go.transform.localPosition=position;
            go.transform.localScale=scale;
            var renderer=go.GetComponent<MeshRenderer>();
            renderer.sharedMaterial=material;
            renderer.shadowCastingMode=ShadowCastingMode.Off;
            GameObjectUtility.SetStaticEditorFlags(go,parent ? 0 : StaticEditorFlags.BatchingStatic);
            return renderer;
        }
        static void Pose(Transform root,Motion motion,bool move)
        {
            var center=root.Find("Center");
            bool group=move && motion==Motion.Group;
            bool single=move && motion==Motion.Individual;
            root.localPosition=group ? new Vector3(3.5f,.35f,3) : new Vector3(0,0,4);
            root.localRotation=Quaternion.Euler(0,group ? 11 : 0,group ? -13 : 5);
            root.localScale=group ? new Vector3(.87f,1.23f,1) : new Vector3(1.05f,.94f,1);
            center.localPosition=single ? new Vector3(3.8f,-1.6f,0) : Vector3.zero;
            center.localRotation=single ? Quaternion.Euler(20,34,0) : Quaternion.identity;
            center.localScale=single ? new Vector3(1.1f,.9f,.6f) : Vector3.one*.8f;
            root.Find("Outside").gameObject.SetActive(!single);
        }

        static int Delta(Color32[] a,Color32[] b) => Demo.Changed(a,b,8);
        static bool Compare(Motion motion,string dir,StringBuilder report,bool expand)
        {
            var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            var cam=new GameObject(Eye).AddComponent<Camera>();
            cam.transform.position=new Vector3(0,0,-8);
            cam.clearFlags=CameraClearFlags.SolidColor;
            cam.backgroundColor=Color.black;
            cam.fieldOfView=60; cam.aspect=1;
            cam.allowHDR=false; cam.allowMSAA=false; cam.useOcclusionCulling=false;
            RenderSettings.fog=false;
            var wall=Box(Wall,null,Solid(dir,"Wall",Color.red),Vector3.zero,new Vector3(3.4f,2.8f,.12f));
            var root=new GameObject(Root);
            var green=Solid(dir,"Props",Color.green);
            var center=Box("Center",root.transform,green,Vector3.zero,Vector3.one*.8f);
            Box("Edge",root.transform,green,new Vector3(2.45f,0,0),Vector3.one*.8f);
            Box("Outside",root.transform,green,new Vector3(-4,0,0),Vector3.one*.8f);
            Box("In front",root.transform,green,new Vector3(.95f,0,-6),Vector3.one*.6f);
            string source=dir+"/Source.unity";
            Color32[] Shot(string name) => Demo.Capture(cam,dir+"/"+name+".png");
            Pose(root.transform,motion,false);
            var still=Shot("A_Still");
            Pose(root.transform,motion,true);
            var moving=Shot("A_Moved");
            Pose(root.transform,motion,false);
            wall.enabled=false;
            var all=Shot("A_NoWall");
            center.enabled=false;
            var expected=Shot("A_NoWall_WithoutCenter");
            center.enabled=true;
            wall.enabled=true;
            if(!EditorSceneManager.SaveScene(scene,source)) throw new IOException(source);
            var options=new Options{
                Expand=expand,Motion=motion,Mode=motion==Motion.Group ? Strategy.Resident : Strategy.Auto,
                Minimum=2,Span=32,Wall=WallData.From(wall,root)
            };
            var plan=Planner.Scan(root,options);
            if(plan.Skipped!=0 || plan.Total!=4 || plan.Batches.Count==0)
                throw new InvalidOperationException(motion+" のテスト分類を確認してください。\n"+plan.Summary());
            string copy=DrawWindow.BuildCopy(root,options,plan);
            EditorSceneManager.OpenScene(copy,OpenSceneMode.Single);
            root=GameObject.Find(Root);
            wall=GameObject.Find(Wall).GetComponent<MeshRenderer>();
            cam=GameObject.Find(Eye).GetComponent<Camera>();
            cam.aspect=1;
            var active=root.GetComponentsInChildren<MeshRenderer>().Where(r=>r.enabled).ToArray();
            var original=active.Select(r=>r.sharedMaterial).ToArray();
            if(active.Length!=(motion==Motion.Individual ? 4 : 1) ||
                original.Any(m=>!m || !m.IsKeywordEnabled("SD_WALL")))
                throw new InvalidOperationException(motion+" の保存済み描画設定または SD_WALL を確認してください。");
            if(expand && active.Any(r=>r.sharedMaterial.shader.name!=Planner.ExpansionShader || !r.sharedMaterial.IsKeywordEnabled(StereoSettings.Pair) ||
                    r.sharedMaterial.IsKeywordEnabled(StereoSettings.Exact) || r.sharedMaterial.IsKeywordEnabled(StereoSettings.Vertex) ||
                    r.GetComponent<MeshFilter>().sharedMesh.GetTopology(0)!=MeshTopology.Points ||
                    r.sharedMaterial.IsKeywordEnabled("SD_LOCAL")!=(motion==Motion.Individual)))
                throw new InvalidOperationException("保存した GPU Expansion のメッシュまたはキーワードが不正です。");
            var temp=new Material[active.Length];
            int stillDiff,motionDiff,onDiff,offDiff,hidden;
            try
            {
                stillDiff=Delta(still,Shot("B_Still"));
                Pose(root.transform,motion,true);
                motionDiff=Delta(moving,Shot("B_Moved"));
                Pose(root.transform,motion,false);
                wall.enabled=false;
                var withTest=Shot("B_NoWall_CullingOn");
                onDiff=Delta(expected,withTest);
                for(int i=0;i<active.Length;i++)
                {
                    temp[i]=new Material(original[i]);
                    temp[i].DisableKeyword("SD_WALL");
                    active[i].sharedMaterial=temp[i];
                }
                var withoutTest=Shot("B_NoWall_CullingOff");
                offDiff=Delta(all,withoutTest);
                hidden=Delta(withTest,withoutTest);
            }
            finally
            {
                Pose(root.transform,motion,false);
                wall.enabled=true;
                for(int i=0;i<active.Length;i++)
                {
                    active[i].sharedMaterial=original[i];
                    if(temp[i]) Object.DestroyImmediate(temp[i]);
                }
            }
            EditorSceneManager.OpenScene(copy,OpenSceneMode.Single);
            int moved=Delta(still,moving),target=Delta(all,expected);
            bool pass=moved>500 && target>400 && hidden>400 && expected.Count(c=>c.g>200)>500 &&
                Math.Max(Math.Max(stillDiff,motionDiff),Math.Max(onDiff,offDiff))<=80;
            report.AppendLine($"{motion}   {(pass ? "PASS" : "要確認")}   静止 {stillDiff} / 移動 {motionDiff} / 壁判定 ON {onDiff} / OFF {offDiff} 画素差");
            report.AppendLine($"移動による変化 {moved} 画素   遮蔽による変化 {hidden} 画素（期待 {target}）");
            report.AppendLine($"A   {source}\nB   {copy}");
            Demo.ImportImages(dir);
            return pass;
        }

        public static string Run(bool expand=false)
        {
            var report=new StringBuilder();
            string group=DrawWindow.NewFolder("CheckGroup");
            bool a=Compare(Motion.Group,group,report,expand);
            bool b=Compare(Motion.Individual,DrawWindow.NewFolder("CheckIndividual"),report,expand);
            report.Insert(0,(a && b ? "PASS" : "要確認")+(expand ? "  GPU Expansion" : "")+"  /  移動と GPU 壁判定\n");
            string file=group+"/MotionTest.txt";
            File.WriteAllText(file,report.ToString());
            AssetDatabase.ImportAsset(file);
            return report.ToString();
        }
    }
}
#endif
