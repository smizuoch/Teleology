#if UNITY_EDITOR && UNITY_6000_0_OR_NEWER
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEditor;

namespace Teleology
{
    internal sealed class SDVisibilityBaseline
    {
        readonly SDQuality quality;
        readonly SDQuality.Set image,hdr;

        internal SDVisibilityBaseline(SDQuality quality)
        {
            this.quality=quality;
            image=quality.Take("A");
            hdr=quality.Take("A HDR",true);
        }

        internal void Verify(string label)
        {
            if(!quality.Compare(image,quality.Take(label),0,false).Passed ||
                !SDQuality.SameHdr(hdr,quality.Take(label+" HDR",true)))
                throw new InvalidOperationException(label+" で画像・深度の一致を確認できません。元の設定を維持します。");
        }
    }

    public sealed class SDVisibilityVariants : EditorWindow
    {
        GameObject root;
        Transform cameraAnchor;
        int mode;
        bool experiment;
        string status;
        static readonly string[] Choices={
            "Hi-Z / 4点固定読込","Hi-Z / 早期終了","GPU Expansion / 12面ごとの境界","GPU Expansion / メッシュ全体"
        };
        [MenuItem("Tools/Teleology/GPU Visibility Variants")]
        static void ShowPanel()
        {
            var w=GetWindow<SDVisibilityVariants>("GPU Visibility Variants");
            w.root=Selection.activeGameObject;
            w.experiment=false;
            w.minSize=new Vector2(420,400);
        }

        void OnGUI()
        {
            EditorGUILayout.HelpBox("ベイク後の対象を指定します。同じ親の下で変更できる材質が一つの比較単位です。検査位置の両眼と周囲を複製シーンで比較します。",MessageType.Info);
            EditorGUI.BeginChangeCheck();
            root=(GameObject)EditorGUILayout.ObjectField("対象の親",root,typeof(GameObject),true);
            cameraAnchor=(Transform)EditorGUILayout.ObjectField("検査位置と向き",cameraAnchor,typeof(Transform),true);
            mode=EditorGUILayout.Popup("比較する B",mode,Choices);
            if(EditorGUI.EndChangeCheck()){status=null;experiment=false;}
            EditorGUILayout.HelpBox("A → B → B → A で Editor の描画呼び出し時間を比較。GPU 時間、SPI、VRChat の速さは実機で確認してください。材質により追加バリアントが発生します。元シーンは維持され、複製の Blueprint ID は同じです。",MessageType.Warning);
            experiment=EditorGUILayout.ToggleLeft("実機比較用に時間の改善がなくても B を保存する",experiment);
            if(GUILayout.Button("画像と時間を比較して複製",GUILayout.Height(30)))
            {
                try{status=Compare(root,cameraAnchor,mode,experiment);}
                catch(OperationCanceledException){status="中止しました。";}
                catch(Exception e){status=e.Message;}
                finally{EditorUtility.ClearProgressBar();experiment=false;}
            }
            if(status!=null)EditorGUILayout.HelpBox(status,MessageType.Info);
        }

        static Texture2D Bake(Texture2D faces,int total,int stride)
        {
            const int step=Planner.FacesPerPoint,row=Planner.FacesPerRow;
            if(!faces || !faces.isReadable || faces.format!=TextureFormat.RGBAFloat || faces.mipmapCount!=1 ||
                total<=step || total>step*65536 || faces.width!=Math.Min(total,row)*stride ||
                faces.height!=(total+row-1)/row)
                throw new InvalidOperationException("12 面以下、または面データを確認できない材質が含まれます。");
            int count=(total+step-1)/step;
            int w=2*Math.Min(row,count),h=(count+row-1)/row;
            var raw=faces.GetRawTextureData<Vector4>();
            var data=new Vector4[w*h];
            for(int p=0;p<count;p++)
            {
                int start=p*step,end=Math.Min(total,start+step);
                Vector3 lo=raw[start*stride],hi=lo;
                for(int i=start;i<end;i++)
                for(int k=0;k<3;k++)
                {
                    Vector3 v=raw[i*stride+k];
                    if(!(v.sqrMagnitude<1e12f))throw new InvalidOperationException("面の位置が範囲外です。");
                    lo=Vector3.Min(lo,v);
                    hi=Vector3.Max(hi,v);
                }
                Vector3 c=default,b=default;
                for(int axis=0;axis<3;axis++)
                {
                    SDVisibilityCore.Interval(lo[axis],hi[axis],out float center,out float extent);
                    c[axis]=center;b[axis]=extent;
                }
                data[p*2]=new Vector4(c.x,c.y,c.z,p+1);
                data[p*2+1]=new Vector4(b.x,b.y,b.z,total);
            }
            return Builder.DataTexture(w,h,data);
        }

        static bool InsideProbe(Vector3 eye,Material m)
        {
            for(int slot=0;slot<(HiZProbe.Grid(m)?4:1);slot++)
            {
                var p=m.GetVector(slot==0?"_SDHEye":"_SDHEye"+slot);
                if(p.w>0 && (eye-(Vector3)p).sqrMagnitude<p.w*p.w)return true;
            }
            return false;
        }

        static string Compare(GameObject target,Transform anchor,int mode,bool experiment)
        {
            DrawWindow.Check(true);
            if(EditorUserBuildSettings.activeBuildTarget!=BuildTarget.StandaloneWindows64 || !SDQuality.SupportsHdr)
                throw new InvalidOperationException("Windows x64 と HDR 検証対応が必要です。");
            var scene=SceneManager.GetActiveScene();
            var scope=new HiZProbe.Ref(target,scene);
            var view=new HiZProbe.Ref(anchor?anchor.gameObject:null,scene);
            string origin=scene.path,dir=DrawWindow.NewFolder("Visibility");
            string output=dir+"/"+scene.name+"_Visibility.unity";
            return DrawWindow.WithCopy(origin,output,dir,clone=>
            {
                bool packet=mode>=2,enable=mode==2;
                bool Candidate(MeshRenderer r)
                {
                    if(!HiZProbe.Receiver(r))return false;
                    var m=r.sharedMaterial;
                    if(packet)return m.shader.name==Planner.ExpansionShader && m.HasProperty("_SDPackets") &&
                        m.GetFloat("_SDFaceCount")>Planner.FacesPerPoint && m.IsKeywordEnabled("SD_PACKET_BOUNDS")!=enable;
                    return HiZProbe.HasDepth(m) && (m.IsKeywordEnabled("SD_HIZ_FIXED") ||
                        m.IsKeywordEnabled("SD_HIZ_GRID_FIXED"))!=(mode==0);
                }
                var items=scope.Resolve(clone).GetComponentsInChildren<MeshRenderer>(false).Where(Candidate).ToArray();
                if(items.Length==0)throw new InvalidOperationException("この変更が可能な材質がありません。");
                var source=items.Select(r=>r.sharedMaterial).ToArray();
                var box=items[0].bounds;
                foreach(var r in items)box.Encapsulate(r.bounds);
                var eye=view.Resolve(clone).transform;
                var primary=new SDView(eye.position,eye.rotation,"指定位置");
                var planes=primary.Planes();
                if(!items.Any(r=>GeometryUtility.TestPlanesAABB(planes,r.bounds)))
                    throw new InvalidOperationException("検査位置から対象が視野に入るようにしてください。");
                var quality=new SDQuality(new[]{primary,SDView.Look(box,Vector3.back,"正面"),
                    SDView.Look(box,new Vector3(1,.4f,1),"斜め"),SDView.Look(box,Vector3.left,"側面")},512);
                if(!packet && !source.Distinct().Any(m=>quality.Views.Any(v=>InsideProbe(v.Eye,m))))
                    throw new InvalidOperationException("検査位置を対象の Hi-Z 基準位置の近くに指定してください。");
                var copies=new Dictionary<Material,Material>();
                var bounds=new Dictionary<(Texture2D,int,int),Texture2D>();
                long bytes=0;
                foreach(var src in source.Distinct())
                {
                    var m=new Material(src);
                    try
                    {
                        if(!packet)HiZProbe.UseMode(m,HiZProbe.Grid(src),mode==0);
                        else if(!enable)
                        {
                            m.DisableKeyword("SD_PACKET_BOUNDS");
                            m.SetTexture("_SDPackets",null);
                        }
                        else
                        {
                            var faces=src.GetTexture("_SDFaces") as Texture2D;
                            float value=src.GetFloat("_SDFaceCount");
                            int count=(int)value;
                            if(value!=count)throw new InvalidOperationException("面数が不正です。");
                            int stride=src.IsKeywordEnabled("SD_LV") || src.IsKeywordEnabled("SD_LV_SPECULAR")?6:4;
                            var key=(faces,count,stride);
                            if(!bounds.TryGetValue(key,out var tex))
                            {
                                tex=Bake(faces,count,stride);
                                try
                                {
                                    AssetDatabase.CreateAsset(tex,dir+"/Packets_"+bounds.Count+".asset");
                                    if(!AssetDatabase.Contains(tex))throw new IOException("パケット境界を保存できません。");
                                    bounds.Add(key,tex);
                                    bytes+=tex.width*tex.height*16L;
                                }
                                finally{if(!AssetDatabase.Contains(tex))DestroyImmediate(tex);}
                            }
                            m.SetTexture("_SDPackets",tex);
                            m.EnableKeyword("SD_PACKET_BOUNDS");
                            if(!m.IsKeywordEnabled("SD_PACKET_BOUNDS") || m.GetTexture("_SDPackets")!=tex)
                                throw new IOException("パケット境界の設定に失敗しました。");
                        }
                        AssetDatabase.CreateAsset(m,dir+"/Variant_"+copies.Count+".mat");
                        if(!AssetDatabase.Contains(m))throw new IOException("比較用の材質を保存できません。");
                        copies.Add(src,m);
                    }
                    finally{if(!AssetDatabase.Contains(m))DestroyImmediate(m);}
                }
                void Switch(bool next)
                {
                    for(int i=0;i<items.Length;i++)
                    {
                        if(!items[i] || items[i].sharedMaterial!=(next?source[i]:copies[source[i]]))
                            throw new InvalidOperationException("比較中に対象が変更されました。");
                        items[i].sharedMaterial=next?copies[source[i]]:source[i];
                    }
                }

                var paths=copies.Values.Select(m=>AssetDatabase.GetAssetPath(m)).ToArray();
                var reference=new SDVisibilityBaseline(quality);
                void Check(string label)
                {
                    reference.Verify(label);
                    foreach(string path in paths)
                    {
                        var m=AssetDatabase.LoadAssetAtPath<Material>(path);
                        if(!m || !m.shader || !m.shader.isSupported || ShaderUtil.ShaderHasError(m.shader) ||
                            (packet ? m.IsKeywordEnabled("SD_PACKET_BOUNDS")!=enable || (enable && !m.GetTexture("_SDPackets"))
                                : !HiZProbe.HasDepth(m) || (m.IsKeywordEnabled("SD_HIZ_FIXED") ||
                                    m.IsKeywordEnabled("SD_HIZ_GRID_FIXED"))!=(mode==0)))
                            throw new InvalidOperationException(label+" で材質を検証できません。");
                    }
                }
                var a=quality.Benchmark("A");
                Switch(true);
                Check("B");
                var b=quality.Benchmark("B");
                var repeat=quality.Benchmark("B 再測定");
                Switch(false);
                var control=quality.Benchmark("A 再測定");
                Check("A 再検査");
                var score=SDTrialPolicy.Compare(a,control,b,repeat);
                string report=$"{Choices[mode]}   {items.Length} 件 / 材質 {copies.Count} 個  追加境界 {bytes} bytes\n"+
                    $"Editor 描画呼び出し B/A {score.Ratio:F3}  ばらつき幅 {score.Noise:F3}  最悪視点 {score.WorstRatio:F3}\n"+
                    $"色・HDR・深度一致   {quality.Views.Count} 視点  512²   実機性能は別途確認\n"+
                    $"Hi-Z キーワード選択肢 2 → 5、Expansion は境界切替も含め 2 → 10（除去前）";
                if(!score.Improved && !experiment)throw new InvalidOperationException("改善が不確か、または悪化のため A を維持しました。\n"+report);
                Switch(true);
                foreach(var r in items)Builder.Record(r);
                DrawWindow.SaveCopy(clone,output,origin);
                Check("再読込");
                string file=dir+"/Visibility.txt";
                report=(score.Improved?"Editor 計測で改善":"実機テスト用 B")+"\n"+report+"\n"+output;
                File.WriteAllText(file,report+"\n"+SystemInfo.graphicsDeviceName+"  "+SystemInfo.graphicsDeviceVersion+"\n"+
                    string.Join("\n",quality.Views.Select((v,i)=>$"{v.Label}   {a[i]}   {b[i]}   {repeat[i]}   {control[i]}")));
                AssetDatabase.ImportAsset(file);
                return report;
            });
        }
    }
}
#endif
