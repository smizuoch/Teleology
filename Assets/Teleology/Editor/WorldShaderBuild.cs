#if UNITY_EDITOR && UNITY_6000_0_OR_NEWER
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object=UnityEngine.Object;
using Route=Teleology.WorldShaders.Route;
using Slot=Teleology.WorldShaders.Slot;

namespace Teleology
{
    internal static class WorldShaderBuild
    {
        static Material Alpha(Slot a,WallData wall)
        {
            Material src=a.Material;
            bool cut=a.ShaderName=="Unlit/Transparent Cutout";
            var m=new Material(Shader.Find(cut ? ShaderCatalog.Clip : ShaderCatalog.Alpha)){
                renderQueue=src.renderQueue,enableInstancing=true,doubleSidedGI=src.doubleSidedGI,
                globalIlluminationFlags=src.globalIlluminationFlags
            };
            Builder.CopyMainTexture(src,m);
            if(cut) m.SetFloat("_Cutoff",src.GetFloat("_Cutoff"));
            Builder.SetBounds(m,a.Mesh.bounds);
            wall?.Apply(m,a.R.bounds.center);
            return m;
        }
        internal static bool Equivalent(Material src,Material dst)
        {
            if(src.shader!=dst.shader || src.renderQueue!=dst.renderQueue ||
                src.globalIlluminationFlags!=dst.globalIlluminationFlags || src.doubleSidedGI!=dst.doubleSidedGI ||
                !new HashSet<string>(src.shaderKeywords).SetEquals(dst.shaderKeywords)) return false;
            for(int i=0;i<src.passCount;i++)
            {
                string pass=src.GetPassName(i);
                if(!string.IsNullOrEmpty(pass) && src.GetShaderPassEnabled(pass)!=dst.GetShaderPassEnabled(pass)) return false;
            }
            for(int i=0;i<src.shader.GetPropertyCount();i++)
            {
                string k=src.shader.GetPropertyName(i);
                switch(src.shader.GetPropertyType(i))
                {
                    case UnityEngine.Rendering.ShaderPropertyType.Texture:
                        if(src.GetTexture(k)!=dst.GetTexture(k) || !src.GetTextureScale(k).Equals(dst.GetTextureScale(k)) ||
                            !src.GetTextureOffset(k).Equals(dst.GetTextureOffset(k))) return false;
                        break;
                    case UnityEngine.Rendering.ShaderPropertyType.Vector:
                    case UnityEngine.Rendering.ShaderPropertyType.Color:
                        if(!src.GetVector(k).Equals(dst.GetVector(k))) return false;
                        break;
                    case UnityEngine.Rendering.ShaderPropertyType.Int:
                        if(src.GetInteger(k)!=dst.GetInteger(k)) return false;
                        break;
                    default:
                        if(!src.GetFloat(k).Equals(dst.GetFloat(k))) return false;
                        break;
                }
            }
            return true;
        }
        internal static void Apply(WorldShaders plan,WorldShaders.Options o,string folder)
        {
            var cache=new Dictionary<(Material,Mesh),(Material dst,string file,string id)>();
            foreach(var group in plan.Rows.Where(x=>x.Change).GroupBy(x=>x.R))
            {
                var r=group.Key;
                if(!r || r.HasPropertyBlock()) throw new InvalidOperationException("解析後に描画対象が変更されました。");
                var materials=r.sharedMaterials;
                if(group.Any(a=>a.Index<0 || a.Index>=materials.Length || !a.Material || materials[a.Index]!=a.Material ||
                    a.Material.shader.name!=a.ShaderName))
                    throw new InvalidOperationException("解析後に材質が変更されました。");
                if(r is ParticleSystemRenderer ps)
                {
                    if(!NativeMaterials.Enable(ps)) throw new InvalidOperationException("粒子の設定を維持できません。");
                    Builder.Record(ps);
                    continue;
                }
                if(!r.TryGetComponent<MeshFilter>(out var filter) || !filter.sharedMesh ||
                    group.Any(a=>a.Mesh!=filter.sharedMesh) || !o.Static &&
                    (GameObjectUtility.GetStaticEditorFlags(r.gameObject)&StaticEditorFlags.BatchingStatic)!=0)
                    throw new InvalidOperationException("解析後にメッシュまたはバッチ設定が変更されました。");
                foreach(var a in group)
                {
                    var key=(a.Material,a.Mode==Route.Alpha ? a.Mesh : null);
                    if(!cache.TryGetValue(key,out var entry))
                    {
                        var m=a.Mode==Route.Instance ? NativeMaterials.CloneInstanced(a.Material) : Alpha(a,o.Wall);
                        string file=folder+"/SD_"+cache.Count.ToString("D5")+".mat";
                        AssetDatabase.CreateAsset(m,file);
                        if(!m || AssetDatabase.LoadAssetAtPath<Material>(file)!=m || !m.enableInstancing)
                            throw new IOException("材質を保存できません。");
                        cache.Add(key,entry=(m,AssetDatabase.GetAssetPath(a.Material),WorldShaders.Key(m)));
                    }
                    materials[a.Index]=entry.dst;
                    a.SourceKey=a.Asset;
                    a.SourceFile=entry.file;
                    a.Asset=entry.id;
                }
                r.sharedMaterials=materials;
                Builder.ClearStatic(r.gameObject,StaticEditorFlags.BatchingStatic);
                Builder.Record(r);
            }
        }
        internal static void Verify(WorldShaders before,WorldShaders after,bool changed)
        {
            if(before.Rows.Count!=after.Rows.Count || before.MissingScripts!=after.MissingScripts)
                throw new InvalidOperationException("シーンの描画参照数が変わりました。再解析してください。");
            var verified=new HashSet<(string,string)>();
            var keys=new WorldShaders.AssetKeys();
            var sources=new Dictionary<(string,string),Material>();
            for(int i=0;i<before.Rows.Count;i++)
            {
                var a=before.Rows[i]; var b=after.Rows[i];
                bool same=a.Path==b.Path && a.Kind==b.Kind && a.Asset==b.Asset &&
                    (a.ShaderName==b.ShaderName || (changed && a.Mode==Route.Alpha));
                if(!changed) same&=a.Mode==b.Mode && a.Reason==b.Reason;
                if(changed && a.Mode==Route.Particle) same&=b.R is ParticleSystemRenderer p && NativeMaterials.ValidEnabled(p);
                if(changed && (a.Mode==Route.Alpha || a.Mode==Route.Instance))
                {
                    var src=a.Material; var dst=b.Material;
                    if(!src && !string.IsNullOrEmpty(a.SourceFile))
                    {
                        var source=(a.SourceFile,a.SourceKey);
                        if(!sources.TryGetValue(source,out src))
                            sources[source]=src=AssetDatabase.LoadAllAssetsAtPath(a.SourceFile).OfType<Material>()
                                .FirstOrDefault(x=>keys.Get(x)==a.SourceKey);
                    }
                    same&=src && dst && dst.enableInstancing && src.renderQueue==dst.renderQueue && b.Mode!=Route.Warning;
                    if(same && verified.Add((keys.Get(src),b.Asset)))
                    {
                        if(a.Mode==Route.Instance) same&=Equivalent(src,dst);
                        else
                        {
                            bool cut=a.ShaderName=="Unlit/Transparent Cutout";
                            same&=b.ShaderName==(cut ? ShaderCatalog.Clip : ShaderCatalog.Alpha) &&
                                src.GetTexture("_MainTex")==dst.GetTexture("_MainTex") &&
                                src.GetTextureScale("_MainTex").Equals(dst.GetTextureScale("_MainTex")) &&
                                src.GetTextureOffset("_MainTex").Equals(dst.GetTextureOffset("_MainTex")) &&
                                (!cut || src.GetFloat("_Cutoff")==dst.GetFloat("_Cutoff"));
                        }
                    }
                }
                if(!same) throw new InvalidOperationException("保存前後の描画参照に予期しない差があります。\n"+a.Line);
            }
        }
        static Color32[] Take(Camera view,string file)
        {
            var go=new GameObject("Teleology comparison"){hideFlags=HideFlags.HideAndDontSave};
            try
            {
                var c=go.AddComponent<Camera>();
                c.enabled=false; c.CopyFrom(view); c.enabled=false;
                c.transform.SetPositionAndRotation(view.transform.position,view.transform.rotation);
                c.stereoTargetEye=StereoTargetEyeMask.None;
                c.cameraType=CameraType.Game;
                c.targetTexture=null; c.rect=new Rect(0,0,1,1); c.aspect=1;
                c.clearFlags=CameraClearFlags.Skybox;
                c.ResetWorldToCameraMatrix(); c.ResetProjectionMatrix();
                return Demo.Capture(c,file);
            }
            finally {Object.DestroyImmediate(go);}
        }
        static string Difference(Color32[] a,Color32[] b,string path)
        {
            int count=0,max=0;
            for(int i=0;i<a.Length;i++)
            {
                int d=Demo.Diff(a[i],b[i]);
                if(d>2) count++;
                max=Math.Max(max,d);
                byte heat=(byte)Math.Min(255,d*8);
                a[i]=new Color32(heat,(byte)(heat/2),0,255);
            }
            int size=(int)Math.Sqrt(a.Length);
            var img=new Texture2D(size,size,TextureFormat.RGBA32,false);
            try {img.SetPixels32(a);img.Apply();File.WriteAllBytes(path,img.EncodeToPNG());}
            finally {Object.DestroyImmediate(img);}
            return $"単眼 RGB 比較    差が 2/255 を超えた画素 {count:N0} / {a.Length:N0}    最大差 {max}/255\n"+
                "Before・After・Diff（差を 8 倍に強調）。動画・時間変化・カメラ依存の差も含みます。";
        }
        internal static string Build(WorldShaders expected,WorldShaders.Options o,GameObject scope,bool compare)
        {
            DrawWindow.Check(true);
            Scene source=SceneManager.GetActiveScene();
            var reference=scope ? new HiZProbe.Ref(scope,source) : null;
            var view=compare && SceneView.lastActiveSceneView ? SceneView.lastActiveSceneView.camera : null;
            if(compare && !view) throw new InvalidOperationException("Scene ビューを開いてください。");
            string origin=source.path,folder=DrawWindow.NewFolder("Shaders"),output=folder+"/World.unity";
            return DrawWindow.WithCopy(origin,output,folder,copy=>
            {
                var plan=WorldShaders.Scan(copy,reference?.Resolve(copy),o);
                Verify(expected,plan,false);
                string report=plan.Report(),diff="";
                var before=compare ? Take(view,folder+"/Before.png") : null;
                Apply(plan,o,folder);
                copy=DrawWindow.SaveCopy(copy,output,origin);
                Verify(plan,WorldShaders.Scan(copy,reference?.Resolve(copy),o),true);
                if(compare) diff=Difference(before,Take(view,folder+"/After.png"),folder+"/Diff.png");
                string result="参照を再検査しました。元の Blueprint ID を引き継ぎます。\n"+output+"\n"+diff;
                string file=folder+"/Report.txt";
                File.WriteAllText(file,"Teleology 0.13.0   Unity "+Application.unityVersion+"\nSource   "+origin+"\n"+result+"\n"+report);
                AssetDatabase.ImportAsset(file);
                if(compare) foreach(string n in new[]{"Before","After","Diff"}) AssetDatabase.ImportAsset(folder+"/"+n+".png");
                EditorGUIUtility.PingObject(AssetDatabase.LoadAssetAtPath<TextAsset>(file));
                return result;
            });
        }
    }
}
#endif
