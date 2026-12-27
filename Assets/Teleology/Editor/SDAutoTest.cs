#if UNITY_EDITOR && UNITY_6000_0_OR_NEWER
using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace Teleology
{
    internal static class SDAutoTest
    {
        static Mesh Make(bool wide,string folder)
        {
            var m=new Mesh{name=wide?"Single":"Repeated",indexFormat=wide?IndexFormat.UInt32:IndexFormat.UInt16};
            Vector3 a=new Vector3(-.48f,-.48f,0),b=new Vector3(-.48f,.48f,0),
                    c=new Vector3(.48f,.48f,0),d=new Vector3(.48f,-.48f,0);
            m.vertices=new[]{a,b,c,a,c,d};
            m.uv=m.vertices.Select(v=>new Vector2(.5f+v.x,.5f+v.y)).ToArray();
            m.triangles=new[]{0,1,2,3,4,5};
            m.RecalculateBounds();
            AssetDatabase.CreateAsset(m,folder+"/"+m.name+".asset");
            return m;
        }
        // Tiny quads can be pretransformed by dynamic batching. Keep the same
        // silhouette and UVs but require a per-object matrix for the probe shader.
        static Mesh ProbeGrid(string folder)
        {
            const int cells=18, width=cells+1;
            var positions=new Vector3[width*width];
            var coords=new Vector2[positions.Length];
            var indices=new int[cells*cells*6];
            for(int y=0;y<=cells;y++)
            for(int x=0;x<=cells;x++)
            {
                int v=y*width+x;
                positions[v]=new Vector3((x/(float)cells-.5f)*.96f,(y/(float)cells-.5f)*.96f,0);
                coords[v]=new Vector2(.5f+positions[v].x,.5f+positions[v].y);
                if(x==cells || y==cells)continue;
                int i=6*(y*cells+x);
                indices[i]=v;indices[i+1]=v+width;indices[i+2]=v+width+1;
                indices[i+3]=v;indices[i+4]=v+width+1;indices[i+5]=v+1;
            }
            var grid=new Mesh{name="MatrixProbe",vertices=positions,uv=coords,triangles=indices};
            grid.RecalculateBounds();
            AssetDatabase.CreateAsset(grid,folder+"/MatrixProbe.asset");
            return grid;
        }
        static void Place(string name,Mesh m,Material mat,float x,float y)
        {
            var go=new GameObject(name);
            go.transform.position=new Vector3(x,y,0);
            go.AddComponent<MeshFilter>().sharedMesh=m;
            var r=go.AddComponent<MeshRenderer>();
            r.sharedMaterial=mat;r.shadowCastingMode=ShadowCastingMode.Off;
        }
        static string Test(bool evolve)
        {
            var folder=DrawWindow.NewFolder("AutoTest");
            var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            var shaderPath=folder+"/Probe.shader";
            var text=File.ReadAllText("Assets/Teleology/Editor/SDShaderExample.shader.txt")
                .Replace("TestFixture/SeagrassCeramic","TestFixture/SeagrassCeramic"+AssetDatabase.AssetPathToGUID(folder));
            File.WriteAllText(shaderPath,text);
            AssetDatabase.ImportAsset(shaderPath,ImportAssetOptions.ForceSynchronousImport);
            var shader=AssetDatabase.LoadAssetAtPath<Shader>(shaderPath);
            if(!shader || ShaderUtil.ShaderHasError(shader))throw new InvalidOperationException("テスト用シェーダーを読み込めません。");
            var material=new Material(shader){enableInstancing=false};
            var solid=new Material(Shader.Find("Unlit/Color")){color=new Color(.21f,.73f,.93f)};
            AssetDatabase.CreateAsset(material,folder+"/Unknown.mat");AssetDatabase.CreateAsset(solid,folder+"/Solid.mat");
            var repeated=Make(false,folder);
            var probe=ProbeGrid(folder);
            for(int i=0;i<4;i++)Place("Custom"+i,probe,material,(i-1.5f)*1.12f,.6f);
            Place("Solo",Make(true,folder),solid,0,-.65f);
            var tileMaterial=new Material(solid){color=new Color(.85f,.28f,.48f)};
            AssetDatabase.CreateAsset(tileMaterial,folder+"/Tile.mat");
            for(int i=0;i<4;i++)Place("Tile"+i,repeated,tileMaterial,(i-1.5f)*1.125f,-1.875f);
            var anchor=new GameObject("Focus").transform;anchor.position=new Vector3(0,0,-4);
            var source=folder+"/Source.unity";
            if(!EditorSceneManager.SaveScene(scene,source))throw new IOException("試験用のシーンを保存できません。");
            var settings=new SDSettings{Focus=anchor,Cluster=true,Evolve=evolve,Remember=false,Timing=evolve,Measured=false,Evaluations=5,Combinations=1,ViewLimit=4,Resolution=256};
            var job=new SDAutoBuild(settings);
            var preview=job.Analyze();
            bool eligible=preview.World.Rows.Count(SDAutoPlan.New)==4;
            string info=preview.Info.TryGetValue(material,out var test)?test.Reason+"   "+test.Details:"未判定";
            var summary=job.Run(preview,false);
            var active=SceneManager.GetActiveScene();
            var single=GameObject.Find("Solo").GetComponent<MeshFilter>().sharedMesh;
            bool exact=active.path!=source && single.vertexCount==4 && single.indexFormat==IndexFormat.UInt16 &&
                single.triangles.Length==6;
            bool batched=Enumerable.Range(0,4).All(i=>
            {
                var m=GameObject.Find("Custom"+i).GetComponent<MeshRenderer>().sharedMaterial;
                return m.enableInstancing && AssetDatabase.GetAssetPath(m.shader)==shaderPath;
            });
            bool packed=preview.Groups>0 && Enumerable.Range(0,4).Any(i=>!GameObject.Find("Tile"+i).GetComponent<MeshRenderer>().enabled)
                && active.GetRootGameObjects().Any(x=>x.name=="Teleology | Fixed" && x.GetComponentInChildren<MeshRenderer>());
            var original=AssetDatabase.LoadAssetAtPath<Mesh>(folder+"/Single.asset");
            bool unchanged=original.indexFormat==IndexFormat.UInt32 && original.vertexCount==6 &&
                !AssetDatabase.LoadAssetAtPath<Material>(folder+"/Unknown.mat").enableInstancing;
            string message="統合の採用 "+(packed?"PASS":"保持または要確認")+"   単体メッシュ "+(exact?"PASS":"要確認")+"   元データ "+(unchanged?"PASS":"要確認")+
                "\n未知のシェーダー "+(eligible && batched?"PASS":"保持または要確認")+"   "+info+"\n"+summary;
            if(evolve)
            {
                string file=Path.Combine(Path.GetDirectoryName(active.path),"Evolution.tsv");
                var rows=File.Exists(file)?File.ReadAllLines(file):Array.Empty<string>();
                int selected=rows.Count(x=>x.EndsWith("\tselected",StringComparison.Ordinal));
                bool ok=active.path!=source && unchanged && rows.Length>=3 && rows.Length<=6 &&
                    rows[0].EndsWith("\tresult",StringComparison.Ordinal) && selected<=1 &&
                    rows.Skip(1).All(x=>x.Split('\t').Length==21) &&
                    (selected==1 || (!exact && !packed && !batched));
                message=message.Replace("保持または要確認","保持または未確認").Replace("単体メッシュ 要確認","単体メッシュ 保持または未確認");
                message="進化探索 "+(ok?"PASS":"要確認")+"   検査 "+Math.Max(0,rows.Length-1)+" 案   "+
                    (selected==0?"変更を保留":"選択あり")+"\n"+message;
                if(!ok)Debug.LogWarning(message);
            }
            SDAutoBuild.Write(folder+"/Test.txt",message);
            if(!unchanged || (!evolve && (!packed || !exact || !eligible || !batched)))Debug.LogWarning("Teleology Auto Test   "+message);
            else Debug.Log("Teleology Auto Test   "+message);
            return message;
        }
        [MenuItem("Tools/Teleology/Run Auto Test")]
        static void Run()=>RunTest(false);
        [MenuItem("Tools/Teleology/Run Evolution Test")]
        static void Evolution()=>RunTest(true);
        static void RunTest(bool evolve)
        {
            string source=null;
            try
            {
                DrawWindow.Check(true);
                if(!EditorUtility.DisplayDialog("Teleology Auto Test","専用の試験シーンを作成し、単体と未登録の材質を検査します。終了後は今のシーンに戻ります。","実行","戻る"))return;
                source=SceneManager.GetActiveScene().path;
                string result=Test(evolve);
                EditorUtility.ClearProgressBar();EditorUtility.DisplayDialog("Auto Test",result,"OK");
            }
            catch(OperationCanceledException){Debug.Log("Teleology Auto Test を中止しました。");}
            catch(Exception ex){Debug.LogException(ex);EditorUtility.DisplayDialog("Teleology",ex.Message,"OK");}
            finally
            {
                EditorUtility.ClearProgressBar();
                if(source!=null)EditorSceneManager.OpenScene(source,OpenSceneMode.Single);
            }
        }
    }
}
#endif
