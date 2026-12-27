#if UNITY_EDITOR && UNITY_6000_0_OR_NEWER
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Unity.Collections;
using UnityEditor;
using UnityEngine.Rendering;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Teleology
{
    internal sealed class SDOcclusion
    {
        sealed class Group
        {
            internal MeshRenderer[] Items;
            internal Material Source;
            internal WallData[] Choices;
            internal Bounds CertifiedBox;
            internal float Fraction;
            internal bool Baked=>Fraction>0;
        }

        readonly List<Group> groups=new List<Group>();
        readonly Scene scene;
        readonly Vector3? eye;
        readonly float radius;
        internal int Panels {get;private set;}
        internal int Certified {get;private set;}
        internal int Targets {get;private set;}
        int compared,selected;
        internal string Summary => $"不透明面からの矩形候補 {Panels:N0} 枚    対象 {Targets:N0} 個    投影範囲または 64 線分で確認した範囲内 {Certified:N0} 個\n"+
            (eye.HasValue?$"視点 {eye.Value}    視点範囲 ±{radius:F2} m    ":"基準カメラなし、実行時の壁判定のみ    ")+
            $"材質の複製 {groups.Count:N0} 件    推定費用で選択 {selected}/{compared} 面    同一 Layer のみ    追加 Udon 0";
        SDOcclusion(Scene scene,Vector3? eye,float radius)
        {this.scene=scene; this.eye=eye; this.radius=radius;}

        static Dictionary<int,WallData[]> Walls(Scene scene,HashSet<Renderer> lods) =>
            SDOccPanels.All(scene,lods).GroupBy(w=>w.Layer)
                .ToDictionary(x=>x.Key,x=>x.OrderByDescending(w=>w.Area).Take(1024).ToArray());
        static WallData[] Rank(WallData[] panels,Bounds bounds) =>
            panels.Where(w=>Vector3.Dot(bounds.center-w.Center,(Vector3)w.Normal)<
                       Vector3.Dot(Abs(w.Normal),bounds.extents)-.02f)
                .OrderByDescending(w=>w.Area/(1+(w.Center-bounds.center).sqrMagnitude))
                .Take(64).ToArray();
        static Bounds Padded(Bounds box) {box.Expand(.04f);return box;}
        static Bounds Envelope(MeshRenderer r,Bounds local)
        {
            var m=r.localToWorldMatrix;
            Vector3 extents=Abs(m.GetColumn(0))*local.extents.x+
                Abs(m.GetColumn(1))*local.extents.y+Abs(m.GetColumn(2))*local.extents.z;
            var result=new Bounds(m.MultiplyPoint3x4(local.center),extents*2);
            result.Encapsulate(r.bounds);
            return result;
        }
        static Bounds Envelope(MeshRenderer r)
        {
            var m=r.sharedMaterial;
            if(m.shader.name!=Planner.MovingShader) return r.bounds;
            return Envelope(r,new Bounds(m.GetVector("_SDCenter"),(Vector3)m.GetVector("_SDHalf")*2));
        }
        static bool LocalBounds(Mesh mesh,out Bounds box)
        {
            box=default;
            if(mesh.vertexCount<3 || mesh.vertexCount>500000 || mesh.GetIndexCount(0)==0 ||
               mesh.GetVertexAttributeDimension(VertexAttribute.Position)!=3 ||
               mesh.GetVertexAttributeFormat(VertexAttribute.Position)!=VertexAttributeFormat.Float32)
                return false;
            try
            {
                using var view=MeshUtility.AcquireReadOnlyMeshData(mesh);
                using var points=new NativeArray<Vector3>(mesh.vertexCount,Allocator.Temp);
                view[0].GetVertices(points);
                box=new Bounds(points[0],Vector3.zero);
                foreach(var v in points)
                {
                    if(!SDOccPanels.D(v).Valid) return false;
                    box.Encapsulate(v);
                }
                if(!(box.extents.sqrMagnitude>0)) return false;
                box.Expand(.001f);
                return true;
            }
            catch(Exception ex) when(ex is UnityException || ex is ArgumentException || ex is InvalidOperationException)
            {return false;}
        }
        static void Assign(MeshRenderer r,Material m)
        {
            r.sharedMaterial=m;
            Builder.Record(r);
        }
        internal static int Convert(Scene scene,GameObject scope,IEnumerable<MeshRenderer> candidates,
            Vector3 eye,float radius,string folder)
        {
            if(scene!=SceneManager.GetActiveScene() || !scene.IsValid() || !scene.isLoaded ||
                (scope && scope.scene!=scene) || !AssetDatabase.IsValidFolder(folder) ||
                !scene.path.StartsWith(folder+"/",StringComparison.Ordinal))
                throw new InvalidOperationException("遮蔽判定用の複製シーンを確認してください。");
            if(!SDOccPanels.D(eye).Valid || !float.IsFinite(radius) || !SystemInfo.supportsInstancing ||
               SystemInfo.graphicsShaderLevel<35) return 0;
            var shader=AssetDatabase.LoadAssetAtPath<Shader>("Assets/Teleology/Shaders/Moving.shader");
            if(!shader || shader.name!=Planner.MovingShader || !shader.isSupported || ShaderUtil.ShaderHasError(shader)) return 0;
            var entries=candidates.Where(r=>r && r.gameObject.scene==scene &&
                (!scope || r.transform.IsChildOf(scope.transform))).Distinct().ToArray();
            if(entries.Length==0) return 0;
            radius=Mathf.Clamp(radius,.05f,4);
            var lods=SDOccPanels.Lods(scene);
            var byLayer=Walls(scene,lods);
            if(byLayer.Count==0) return 0;
            var guard=WorldShaders.Protection(scene);
            var sets=entries.Where(r=>byLayer.ContainsKey(r.gameObject.layer) && !lods.Contains(r) &&
                guard.GeometryGuard(r,null,out _)==null && SDAutoPlan.Unlit(r) && SDOccPanels.SafeMaterial(r.sharedMaterial) &&
                r.sharedMaterial.shaderKeywords.Length==0 &&
                (GameObjectUtility.GetStaticEditorFlags(r.gameObject)&StaticEditorFlags.BatchingStatic)==0)
                .GroupBy(r=>(source:r.sharedMaterial,mesh:r.GetComponent<MeshFilter>().sharedMesh,layer:r.gameObject.layer));
            int changed=0,serial=0;
            var e=SDOccPanels.D(eye);
            var boxes=new Dictionary<Mesh,Bounds>();
            WallData Blocking(WallData[] panels,Bounds box)
            {
                var padded=Padded(box);
                var center=SDOccPanels.D(padded.center);var half=SDOccPanels.D(padded.extents);
                foreach(var wall in Rank(panels,box))
                    if(SDOccMath.Certify(wall.Face.Value,e,radius,center,half,out _))return wall;
                return null;
            }
            foreach(var set in sets)
            {
                var src=set.Key.source;
                var mesh=set.Key.mesh;
                bool solid=src.shader.name=="Unlit/Color";
                if(!solid && (!mesh.HasVertexAttribute(VertexAttribute.TexCoord0) ||
                   mesh.GetVertexAttributeDimension(VertexAttribute.TexCoord0)<2)) continue;
                if(!boxes.TryGetValue(mesh,out var local))
                {
                    if(!LocalBounds(mesh,out local))continue;
                    boxes.Add(mesh,local);
                }
                var panels=byLayer[set.Key.layer];
                var bins=set.Select(r=>(r,box:Envelope(r,local)))
                    .GroupBy(x=>Blocking(panels,x.box));
                foreach(var bin in bins)
                {
                    if(bin.Key==null) continue;
                    var initial=bin.First().box;var union=initial;
                    foreach(var item in bin) union.Encapsulate(item.box);
                    if(!union.Equals(initial) && Blocking(panels,union)==null) continue;
                    var mat=new Material(shader){renderQueue=src.renderQueue,enableInstancing=true,
                        doubleSidedGI=src.doubleSidedGI,globalIlluminationFlags=src.globalIlluminationFlags};
                    if(solid)
                    {
                        mat.EnableKeyword("SD_SOLID");
                        mat.SetColor("_Color",src.GetColor("_Color"));
                    }
                    else Builder.CopyMainTexture(src,mat);
                    mat.SetFloat("_SDStockFog",1);
                    Builder.SetBounds(mat,local);
                    var path=AssetDatabase.GenerateUniqueAssetPath(folder+"/WallSource_"+(serial++).ToString("D5")+".mat");
                    AssetDatabase.CreateAsset(mat,path);
                    if(!mat || AssetDatabase.LoadAssetAtPath<Material>(path)!=mat ||
                        mat.IsKeywordEnabled("SD_SOLID")!=solid || !mat.enableInstancing || mat.GetFloat("_SDStockFog")!=1)
                        throw new IOException("遮蔽判定用の不透明材質を保存できません。");
                    foreach(var row in bin) {Assign(row.r,mat);changed++;}
                }
            }
            return changed;
        }

        WallData[] Choose(Group group,WallData[] ranked,Bounds[] boxes,Vector3[] viewpoints)
        {
            int take=group.Baked?3:4;
            if(viewpoints.Length==0)return ranked.Take(take).ToArray();
            int samples=Math.Min(boxes.Length,48),n=samples*viewpoints.Length;
            var hits=new bool[ranked.Length,n];
            var work=new double[n];var cost=new double[n];var blocked=new bool[n];
            for(int i=0;i<samples;i++)
            {
                int index=(int)((long)i*boxes.Length/samples);
                var r=group.Items[index];
                var box=Padded(boxes[index]);
                var center=SDOccPanels.D(box.center);var half=SDOccPanels.D(box.extents);
                var mesh=r.GetComponent<MeshFilter>().sharedMesh;
                double vertices=mesh.vertexCount;
                bool expansion=group.Source.shader.name==Planner.ExpansionShader;
                for(int v=0;v<viewpoints.Length;v++)
                {
                    int j=i*viewpoints.Length+v;
                    var point=viewpoints[v];
                    if(group.Baked && point==eye.Value && group.CertifiedBox.Contains(box.min) && group.CertifiedBox.Contains(box.max))
                    {
                        blocked[j]=true;
                        continue;
                    }
                    double area=box.extents.sqrMagnitude/Math.Max(.01,(point-box.center).sqrMagnitude);
                    work[j]=vertices*(expansion?8:.3)+Math.Min(area,1)*1080*1080/128;
                    cost[j]=.12*vertices+1;
                    var origin=SDOccPanels.D(point);
                    for(int k=0;k<ranked.Length;k++)
                        hits[k,j]=SDOccMath.Certify(ranked[k].Face.Value,origin,.05,center,half,out _);
                }
            }
            var choice=SDVisibilityCore.Select(hits,work,cost,blocked,take);
            compared+=ranked.Length;selected+=choice.Length;
            return choice.Select(i=>ranked[i]).ToArray();
        }

        internal static SDOcclusion Scan(Scene scene,GameObject scope,Vector3? viewpoint,float radius,Material exclude=null,
            IEnumerable<SDView> probes=null)
        {
            if(!scene.IsValid() || !scene.isLoaded || (scope && scope.scene!=scene))
                throw new InvalidOperationException("シーンと対象の範囲が一致しません。");
            if(!float.IsFinite(radius)) throw new ArgumentException("視点範囲の値が不正です。");
            var roots=scene.GetRootGameObjects();
            if(!viewpoint.HasValue)
            {
                var cam=roots.SelectMany(g=>g.GetComponentsInChildren<Camera>(false))
                    .Where(c=>c.enabled && !c.orthographic && c.cameraType==CameraType.Game && !c.targetTexture)
                    .OrderByDescending(c=>c.CompareTag("MainCamera")).FirstOrDefault();
                if(cam) viewpoint=cam.transform.position;
            }
            if(viewpoint.HasValue && !SDOccPanels.D(viewpoint.Value).Valid) viewpoint=null;
            var result=new SDOcclusion(scene,viewpoint,Mathf.Clamp(radius,.05f,4));
            var lods=SDOccPanels.Lods(scene);
            var walls=Walls(scene,lods);
            var views=(probes??Enumerable.Empty<SDView>()).Take(8).ToArray();
            result.Panels=walls.Sum(g=>g.Value.Length);
            if(result.Panels==0) return result;
            var sets=(scope ? new[]{scope} : roots).SelectMany(g=>g.GetComponentsInChildren<MeshRenderer>(false))
                .Where(r=>!lods.Contains(r) && r.sharedMaterial!=exclude && HiZProbe.Receiver(r) &&
                    !r.sharedMaterial.IsKeywordEnabled("SD_WALL") && r.sharedMaterial.HasProperty("_SDOrigin3") &&
                    !r.GetComponentInParent<LODGroup>() &&
                    SDOccPanels.D(r.bounds.center).Valid && SDOccPanels.D(r.bounds.extents).Valid)
                .GroupBy(r=>(r.sharedMaterial,r.gameObject.layer));
            foreach(var set in sets)
            {
                if(!walls.TryGetValue(set.Key.layer,out var panels)) continue;
                var items=set.ToArray();
                var boxes=items.Select(Envelope).ToArray();
                var bounds=boxes[0];
                for(int i=1;i<boxes.Length;i++) bounds.Encapsulate(boxes[i]);
                var ranked=Rank(panels,bounds);
                if(ranked.Length==0) continue;
                var group=new Group{Items=items,Source=set.Key.sharedMaterial};
                if(viewpoint.HasValue)
                {
                    var e=SDOccPanels.D(viewpoint.Value);
                    bool Test(WallData w,Bounds box,out float fraction)
                    {
                        return SDOccMath.Certify(w.Face.Value,e,result.radius,SDOccPanels.D(box.center),
                            SDOccPanels.D(box.extents),out fraction);
                    }
                    var box=Padded(bounds);
                    foreach(var w in ranked)
                    {
                        if(!Test(w,box,out float t)) continue;
                        group.Fraction=t; group.CertifiedBox=box;
                        result.Certified+=items.Length;
                        break;
                    }
                    if(!group.Baked && items.Length>1)
                    {
                        int best=0;
                        foreach(var w in ranked.Take(12))
                        {
                            int count=0; Bounds merged=default;
                            float fraction=0;
                            foreach(var item in boxes)
                            {
                                var candidate=Padded(item);
                                if(count!=0) candidate.Encapsulate(merged);
                                if(!Test(w,candidate,out float t)) continue;
                                fraction=t;merged=candidate;count++;
                            }
                            if(count>best)
                            {
                                best=count;group.Fraction=fraction;group.CertifiedBox=merged;
                            }
                        }
                        result.Certified+=best;
                    }
                }
                var samples=views.Where(v=>(v.Mask&(1<<set.Key.layer))!=0).Select(v=>v.Eye)
                    .Where(p=>SDOccPanels.D(p).Valid).Distinct().ToList();
                if(viewpoint.HasValue && !samples.Contains(viewpoint.Value))samples.Insert(0,viewpoint.Value);
                group.Choices=result.Choose(group,ranked,boxes,samples.ToArray());
                if(!group.Baked && group.Choices.Length==0)continue;
                result.Targets+=items.Length;
                result.groups.Add(group);
            }
            return result;
        }
        static Vector3 Abs(Vector4 a)=>new Vector3(Mathf.Abs(a.x),Mathf.Abs(a.y),Mathf.Abs(a.z));
        static Vector4 Pack(Vector3 v,float w)=>new Vector4(v.x,v.y,v.z,w);
        internal string Apply(string folder)
        {
            if(scene!=SceneManager.GetActiveScene() || !AssetDatabase.IsValidFolder(folder) ||
                !scene.path.StartsWith(folder+"/",StringComparison.Ordinal))
                throw new InvalidOperationException("解析した複製シーンの出力先を指定してください。");
            var report=new StringBuilder(Summary);
            report.AppendLine().AppendLine("K   ベイクされた視点範囲と対象の境界を両眼別に検査。A   代表視点で既に隠れる対象を除き、頂点と画素の推定削減が追加検査費を上回る壁を優先。実行時は各眼で再検査。");
            int serial=0;
            foreach(var g in groups)
            {
                if(!g.Source || g.Items.Any(r=>!r || r.gameObject.scene!=scene || r.sharedMaterial!=g.Source))
                    throw new InvalidOperationException("解析後に壁判定の対象が変更されました。");
                var m=new Material(g.Source);
                int i=0;
                if(g.Baked)
                    WallData.Write(m,i++,Pack(eye.Value,-1),Pack(g.CertifiedBox.center,radius),
                        Pack(g.CertifiedBox.extents,g.Fraction),Vector4.zero);
                foreach(var w in g.Choices) WallData.Write(m,i++,Pack(w.Center,1),w.Normal,w.U,w.V);
                WallData.Enable(m,i);
                string path=AssetDatabase.GenerateUniqueAssetPath(folder+"/Wall_"+(serial++).ToString("D5")+".mat");
                AssetDatabase.CreateAsset(m,path);
                if(!m || AssetDatabase.LoadAssetAtPath<Material>(path)!=m || !m.IsKeywordEnabled("SD_WALL") ||
                    !m.shader.isSupported || ShaderUtil.ShaderHasError(m.shader)) throw new IOException("壁判定材質の保存に失敗しました。");
                foreach(var r in g.Items) Assign(r,m);
                report.AppendLine($"{(g.Baked?"K+A":"A")}   {g.Items.Length} 個   {g.Choices.Length} 面   {g.Source.name}    {path}");
            }
            if(groups.Count>0)
            {
                string file=AssetDatabase.GenerateUniqueAssetPath(folder+"/Occlusion.txt");
                File.WriteAllText(file,report.ToString());
                AssetDatabase.ImportAsset(file);
            }
            return Summary;
        }
    }
}
#endif
