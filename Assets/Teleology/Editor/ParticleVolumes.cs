#if UNITY_EDITOR && UNITY_6000_0_OR_NEWER
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object=UnityEngine.Object;

namespace Teleology
{
    internal sealed class ParticleVolumes
    {
        internal const string Original="GPU Particle Volumes/", Output="Teleology/Particles/";
        internal const string Manager="GPUParticleVolumes.ParticleVolumeManager";
        const string Light="SNOW_USE_LIGHTVOLUMES";
        const string SimpleHash="28fd3e1be0736f3aafe156bd551a0ec6d6a327d588a4d7f32b12e7f82c3702f7";
        const string AddHash="00fddc36b05debbf773c8177ed6220400bb713df421c97c93f5ea1389b1ab8ed";
        static readonly string[] Floats={"_DrawDistance","_Size","_SizeRandomize","_Amplitude","_Frequency",
                                         "_EdgeFade","_VisibleAmount","_ClipBrightness","_UseLightVolumes"};
        sealed class Item
        {
            internal MeshRenderer Renderer;
            internal MeshFilter Filter;
            internal Mesh Mesh;
            internal Material Source;
            internal Shader Shader;
        }
        readonly List<Item> items=new List<Item>();
        readonly Dictionary<Mesh,Vector3[]> seeds=new Dictionary<Mesh,Vector3[]>();
        readonly Dictionary<Shader,Shader> shaders=new Dictionary<Shader,Shader>();
        readonly StringBuilder log=new StringBuilder();
        WallData barrier;
        bool stable;
        int skipped,lit;
        internal IEnumerable<MeshRenderer> Renderers=>items.Select(e=>e.Renderer);
        long particles,sourceBytes,outputBytes;
        internal int Count=>items.Count;
        internal string Summary=> $"変換可能 {Count} 件   見送り {skipped} 件   変換対象の受光 ON {lit} 件\n"+
            $"粒子 {particles:N0} 個   入力頂点 {4*particles:N0} → {particles:N0}\n"+
            $"頂点・インデックスの概算（共有分は 1 回） {sourceBytes:N0} → {outputBytes:N0} バイト\n"+log;

        static string SourceHash(string path)
        {
            if(string.IsNullOrEmpty(path))return "";
            if(path.StartsWith("Packages/",StringComparison.Ordinal) && !File.Exists(path))
            {
                var pkg=UnityEditor.PackageManager.PackageInfo.FindForAssetPath(path);
                if(pkg!=null && path.StartsWith(pkg.assetPath+"/",StringComparison.Ordinal))
                    path=Path.Combine(pkg.resolvedPath,path.Substring(pkg.assetPath.Length+1));
            }
            if(!File.Exists(path)) return "";
            string code=File.ReadAllText(path).Replace("\r\n","\n").Replace('\r','\n').TrimEnd();
            using(var hash=SHA256.Create())
                return BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(code))).Replace("-","").ToLowerInvariant();
        }
        static bool Official(Shader source,List<MonoBehaviour> managers)
        {
            if(!source || !source.isSupported || ShaderUtil.ShaderHasError(source))return false;
            string path=AssetDatabase.GetAssetPath(source);
            string dir=Path.GetDirectoryName(path)?.Replace('\\','/');
            if(string.IsNullOrEmpty(dir))return false;
            if(path.StartsWith("Packages/",StringComparison.Ordinal))
            {
                var p=UnityEditor.PackageManager.PackageInfo.FindForAssetPath(path);
                if(p==null || p.name!="red.sim.particlevolumes" || p.version!="1.1.0")return false;
            }
            else
            {
                string manifest=Path.Combine(dir,"..","package.json");
                if(!File.Exists(manifest))return false;
                var p=JsonUtility.FromJson<Package>(File.ReadAllText(manifest));
                if(p==null || p.name!="red.sim.particlevolumes" || p.version!="1.1.0")return false;
            }
            if(managers!=null && managers.Any(m=>SourceHash(AssetDatabase.GetAssetPath(MonoScript.FromMonoBehaviour(m)))!=
                    "df5aa27f8931cef56674381b6139fd54ab03e0c57dfed5f02b6000c4e6ca1664"))return false;
            const string target="Assets/Teleology/Shaders/VRCLV/";
            string cg=SourceHash(dir+"/LightVolumes.cginc");
            string config=SourceHash(dir+"/LightVolumesBuildConfig.cginc");
            return cg=="6dc7b9c602faee3c80776df67e8f5c176c008af7dfd2a2214102439e4308c199" &&
                config=="ca6f431ad6281e18a22341a773b197bea0a14c1ad05c682223d11e7fbe82c0ae" &&
                cg==SourceHash(target+"LightVolumes.cginc") && config==SourceHash(target+"LightVolumesBuildConfig.cginc");
        }
        [Serializable] sealed class Package { public string name="",version=""; }
        Shader Destination(Shader source)
        {
            if(shaders.TryGetValue(source,out var existing)) return existing;
            bool add=source.name==Original+"Simple Additive";
            if(!add && source.name!=Original+"Simple")
                throw new InvalidOperationException("独自または追加パックのシェーダーは維持します。");
            if(SourceHash(AssetDatabase.GetAssetPath(source))!=(add ? AddHash : SimpleHash))
                throw new InvalidOperationException("1.1.0 の公式 Simple 系と内容が異なるため変更しません。");
            string path="Assets/Teleology/Shaders/Particle"+(add ? "Additive" : "Simple")+".shader";
            var target=AssetDatabase.LoadAssetAtPath<Shader>(path);
            if(!target || target.name!=Output+(add ? "Simple Additive" : "Simple") ||
                !target.isSupported || ShaderUtil.ShaderHasError(target))
                throw new InvalidOperationException(path+" を利用できません。Console を確認してください。");
            shaders.Add(source,target);
            return target;
        }

        internal static bool HasSwap(MeshRenderer renderer,Transform follow=null,bool replacingShader=false)
        {
            bool Changes(Transform root,IEnumerable<AnimationClip> clips)
            {
                string path=AnimationUtility.CalculateTransformPath(renderer.transform,root);
                string group=follow ? AnimationUtility.CalculateTransformPath(follow,root) : null;
                foreach(var clip in clips.Where(c=>c).Distinct())
                {
                    foreach(var b in AnimationUtility.GetObjectReferenceCurveBindings(clip))
                        if(b.path==path && ((b.type==typeof(MeshFilter) && b.propertyName=="m_Mesh") ||
                            (typeof(Renderer).IsAssignableFrom(b.type) &&
                             b.propertyName.StartsWith("m_Materials",StringComparison.Ordinal)))) return true;
                    if(!replacingShader) continue;
                    foreach(var b in AnimationUtility.GetCurveBindings(clip))
                    {
                        if(b.path==path && typeof(Renderer).IsAssignableFrom(b.type) &&
                           (follow || b.propertyName!="m_Enabled")) return true;
                        if(follow && b.path.Length>group.Length && (path==b.path || path.StartsWith(b.path+"/",StringComparison.Ordinal)) &&
                           (b.type==typeof(Transform) || b.type==typeof(GameObject))) return true;
                    }
                }
                return false;
            }
            foreach(var anim in renderer.GetComponentsInParent<Animator>(true))
                if(anim.runtimeAnimatorController && Changes(anim.transform,anim.runtimeAnimatorController.animationClips)) return true;
            foreach(var anim in renderer.GetComponentsInParent<Animation>(true))
                if(Changes(anim.transform,AnimationUtility.GetAnimationClips(anim.gameObject))) return true;
            return false;
        }
        static Dictionary<MeshRenderer,List<MonoBehaviour>> Managers(Scene scene)
        {
            var dict=new Dictionary<MeshRenderer,List<MonoBehaviour>>();
            foreach(var go in scene.GetRootGameObjects())
            foreach(var b in go.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if(!b || b.GetType().FullName!=Manager) continue;
                using(var so=new SerializedObject(b))
                {
                    var prop=so.FindProperty("MeshRenderer");
                    var target=prop?.objectReferenceValue as MeshRenderer;
                    if(!target) continue;
                    if(!dict.TryGetValue(target,out var list)) dict.Add(target,list=new List<MonoBehaviour>());
                    list.Add(b);
                }
            }
            return dict;
        }
        static string InspectManager(MeshRenderer renderer,List<MonoBehaviour> managers)
        {
            if(managers==null)
            {
                if(renderer.HasPropertyBlock()) throw new InvalidOperationException("管理元が不明な PropertyBlock です。");
                if(renderer.GetComponents<MonoBehaviour>().Any(c=>!c || c.GetType().FullName==Manager))
                    throw new InvalidOperationException("Manager の MeshRenderer 参照または欠損スクリプトを確認してください。");
                return "Manager なし（表示マスクなし）";
            }
            if(managers.Count!=1) throw new InvalidOperationException("同じ Renderer に複数の Manager が設定されています。");
            using(var so=new SerializedObject(managers[0]))
            {
                var a=so.FindProperty("ParticleVolumesIncluders");
                var b=so.FindProperty("ParticleVolumesExcluders");
                var auto=so.FindProperty("AutoUpdateVolumes");
                if(a==null || b==null || auto==null || !a.isArray || !b.isArray)
                    throw new InvalidOperationException("Manager の形式を確認できません。");
                int Slots(SerializedProperty p)
                {
                    int n=0;
                    for(int i=0;i<p.arraySize;i++)
                        if(p.GetArrayElementAtIndex(i).objectReferenceValue) n++;
                    return n;
                }
                int inc=Slots(a),exc=Slots(b);
                if(inc+exc>128) throw new InvalidOperationException($"表示と除外の登録が計 {inc+exc} 枠。128 枠以内にしてください。");
                return $"表示 {inc}  除外 {exc}  自動更新 "+(auto.boolValue ? "ON" : "OFF")+
                       (managers[0].enabled ? "" : "  Manager 無効");
            }
        }
        void Inspect(MeshRenderer r,List<MonoBehaviour> managers,MeshRenderer wall)
        {
            var m=r.sharedMaterial;
            if(r.sharedMaterials.Length!=1 || !m || !m.shader)
                throw new InvalidOperationException("単一材質の Renderer が必要です。");
            if(ParticleVolumesWindow.IsConverted(m)) throw new InvalidOperationException("変換済みです。");
            if(!m.shader.isSupported || ShaderUtil.ShaderHasError(m.shader) || !m.GetShaderPassEnabled("Always"))
                throw new InvalidOperationException("元のシェーダーまたは描画パスが無効です。");
            var shader=Destination(m.shader);
            if(!m.HasProperty("_Color") || !m.HasProperty("_MainTex") || Floats.Any(k=>!m.HasProperty(k)))
                throw new InvalidOperationException("必要な材質プロパティがありません。");
            if(Floats.Any(k=>!float.IsFinite(m.GetFloat(k))) || m.GetFloat("_DrawDistance")<=0)
                throw new InvalidOperationException("描画距離または粒子のパラメーターが不正です。");
            for(var t=r.transform;t;t=t.parent)
                if(t.CompareTag("EditorOnly")) throw new InvalidOperationException("EditorOnly です。");
            if(r.additionalVertexStreams || r.enlightenVertexStream || r.isPartOfStaticBatch || r.GetComponent<SkinnedMeshRenderer>())
                throw new InvalidOperationException("追加ストリームまたは結合済みです。");
            if(HasSwap(r)) throw new InvalidOperationException("メッシュまたは材質を差し替えるアニメーションがあります。");
            var f=r.GetComponent<MeshFilter>();
            if(!f || !f.sharedMesh) throw new InvalidOperationException("Mesh Filter を確認してください。");
            string info=InspectManager(r,managers);
            if(wall)
            {
                if(barrier==null) barrier=WallData.From(wall,r.gameObject);
                else WallData.CheckTarget(wall,r.gameObject);
                if(r.gameObject.layer!=wall.gameObject.layer)
                    throw new InvalidOperationException("描画対象と壁の Layer が違います。");
            }
            var src=f.sharedMesh;
            if(!seeds.TryGetValue(src,out var p))
            {
                p=ParticleMesh.Read(src);
                seeds.Add(src,p);
                sourceBytes+=p.LongLength*(4*12+6*(src.indexFormat==IndexFormat.UInt32 ? 4 : 2));
                outputBytes+=p.LongLength*((stable?16:12)+(p.Length>65535 ? 4 : 2));
            }
            items.Add(new Item{Renderer=r,Filter=f,Mesh=src,Source=m,Shader=shader});
            particles+=p.LongLength;
            if(m.IsKeywordEnabled(Light)) ++lit;
            log.AppendLine($"○ {r.name}   {p.Length:N0} 個   {m.shader.name.Substring(Original.Length)}   {info}");
        }
        internal static ParticleVolumes Scan(Scene scene,GameObject root,MeshRenderer wall,bool stable=false,bool auto=false,Material exclude=null)
        {
            if(root && (root.scene!=scene || EditorUtility.IsPersistent(root)))
                throw new InvalidOperationException("対象の親を Hierarchy から選んでください。");
            var managers=Managers(scene);
            var plan=new ParticleVolumes{stable=stable};
            WorldShaders protection=null;
            foreach(var go in root ? new[]{root} : scene.GetRootGameObjects())
            foreach(var r in go.GetComponentsInChildren<MeshRenderer>(true))
            {
                bool managed=managers.TryGetValue(r,out var list);
                if(!managed && !ParticleVolumesWindow.IsParticle(r.sharedMaterial)) continue;
                try
                {
                    if(auto)
                    {
                        var m=r.sharedMaterial;
                        protection??=WorldShaders.ParticleProtection(scene,managers.Values.SelectMany(x=>x));
                        if(protection.Controlled(r) || !r.enabled || !r.gameObject.activeInHierarchy || r.forceRenderingOff || !m || m==exclude ||
                           !EditorUtility.IsPersistent(m) || !Official(m.shader,list) || HasSwap(r,null,true))
                            throw new InvalidOperationException("自動比較の対象外。表示、制御、公式 1.1.0 と依存ファイルを確認してください。");
                    }
                    plan.Inspect(r,list,wall);
                }
                catch(Exception e) when(e is InvalidOperationException || e is IOException ||
                                        e is UnauthorizedAccessException || e is ArgumentException)
                {
                    plan.skipped++;
                    plan.log.AppendLine($"－ {r.name}    {e.Message}");
                }
            }
            if(plan.Count==0 && plan.skipped==0)
                plan.log.AppendLine("対象がありません。公式の Dust または Glowing Particles を配置し、対象範囲を確認してください。");
            return plan;
        }

        static T Save<T>(T asset,string path) where T:Object
        {
            try
            {
                AssetDatabase.CreateAsset(asset,path);
                if(!AssetDatabase.Contains(asset)) throw new IOException("アセットを保存できません。 "+path);
                return asset;
            }
            catch
            {
                if(asset && !AssetDatabase.Contains(asset)) Object.DestroyImmediate(asset);
                throw;
            }
        }
        internal void Apply(string dir)
        {
            var meshes=new Dictionary<Mesh,Mesh>();
            var mats=new Dictionary<Material,Material>();
            foreach(var e in items)
            {
                if(!e.Renderer || !e.Filter || e.Filter.sharedMesh!=e.Mesh || e.Renderer.sharedMaterials.Length!=1 ||
                   e.Renderer.sharedMaterial!=e.Source || e.Renderer.additionalVertexStreams || e.Renderer.enlightenVertexStream)
                    throw new InvalidOperationException("粒子の参照が変更されました。再解析してください。");
                if(!meshes.TryGetValue(e.Mesh,out var mesh))
                {
                    mesh=Save(ParticleMesh.Build(e.Mesh,seeds[e.Mesh],stable),dir+"/ParticleMesh_"+meshes.Count.ToString("D4")+".asset");
                    meshes.Add(e.Mesh,mesh);
                }
                if(!mats.TryGetValue(e.Source,out var mat))
                {
                    var src=e.Source;
                    mat=new Material(e.Shader);
                    mat.CopyPropertiesFromMaterial(src);
                    mat.name="Particles_"+mats.Count.ToString("D4");
                    mat.renderQueue=src.renderQueue;
                    mat.enableInstancing=src.enableInstancing;
                    if(src.IsKeywordEnabled(Light)) mat.EnableKeyword(Light);
                    else mat.DisableKeyword(Light);
                    if(stable) mat.EnableKeyword("SD_PARTICLE_IDS"); else mat.DisableKeyword("SD_PARTICLE_IDS");
                    mat.DisableKeyword("SD_HIZ_FIXED"); mat.DisableKeyword("SD_HIZ_GRID"); mat.DisableKeyword("SD_HIZ_GRID_FIXED");
                    mat.DisableKeyword("SD_WALL"); mat.DisableKeyword("SD_MANY"); mat.DisableKeyword("SD_HIZ");
                    mat.SetVector("_SDHalf",new Vector4(1,1,1,0));
                    barrier?.Apply(mat,e.Renderer.transform.position);
                    Save(mat,dir+"/"+mat.name+".mat");
                    if(mat.shader!=e.Shader || mat.IsKeywordEnabled("SD_PARTICLE_IDS")!=stable || mat.IsKeywordEnabled(Light)!=src.IsKeywordEnabled(Light) ||
                       mat.renderQueue!=src.renderQueue || mat.GetTexture("_MainTex")!=src.GetTexture("_MainTex") ||
                       !mat.GetTextureScale("_MainTex").Equals(src.GetTextureScale("_MainTex")) ||
                       !mat.GetTextureOffset("_MainTex").Equals(src.GetTextureOffset("_MainTex")) ||
                       !mat.GetColor("_Color").Equals(src.GetColor("_Color")) ||
                       Floats.Any(k=>mat.GetFloat(k)!=src.GetFloat(k)))
                        throw new InvalidOperationException("材質の変換結果が一致しません。 "+src.name);
                    mats.Add(src,mat);
                }
                Builder.ClearStatic(e.Renderer.gameObject,StaticEditorFlags.BatchingStatic);
                e.Filter.sharedMesh=mesh;
                e.Renderer.sharedMaterial=mat;
                Builder.Record(e.Filter); Builder.Record(e.Renderer);
            }
            foreach(var e in items)
                if(e.Renderer.sharedMaterial!=mats[e.Source] || e.Filter.sharedMesh!=meshes[e.Mesh] ||
                   e.Filter.sharedMesh.GetTopology(0)!=MeshTopology.Points ||
                   e.Filter.sharedMesh.vertexCount!=seeds[e.Mesh].Length)
                    throw new InvalidOperationException("変換後の参照または頂点数が不正です。 "+e.Renderer.name);
        }
    }
}
#endif
