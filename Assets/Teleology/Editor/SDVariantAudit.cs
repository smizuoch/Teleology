#if UNITY_EDITOR && UNITY_6000_0_OR_NEWER
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Rendering;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using PassAPI=Teleology.SDShaderAnalysis.PassAPI;

namespace Teleology
{
    public sealed class SDVariantAudit : IPreprocessShaders
    {
        const string Menu="Tools/Teleology/Shader Variants/";
        const string Folder="Library/Teleology/Variants";
        static readonly PropertyInfo Identifier=typeof(ShaderSnippetData).GetProperty("pass");
        static readonly object Gate=new object();
        static Audit active;

        sealed class Audit
        {
            internal readonly Dictionary<(Shader,PassIdentifier,ShaderType),SDVariantRules> passes=
                new Dictionary<(Shader,PassIdentifier,ShaderType),SDVariantRules>();
            internal readonly List<(SDVariantRules rule,string key,string columns)> expected=
                new List<(SDVariantRules,string,string)>();
            internal string scene,stamp;
            internal int errors,callbacks;
            static string Column(string s)=>(s??"").Replace('\t',' ').Replace('\r',' ').Replace('\n',' ');

            internal void Include(Material m,bool baked)
            {
                Shader shader=m.shader;
                var data=ShaderUtil.GetShaderData(shader);
                int active=data.ActiveSubshaderIndex;
                var sub=data.ActiveSubshader;
                if(active<0 || sub==null || sub.PassCount==0 || !PassAPI.Available)
                    throw new InvalidOperationException("パス情報なし");
                var words=new HashSet<string>(m.shaderKeywords,StringComparer.Ordinal);
                foreach(var k in Shader.enabledGlobalKeywords)words.Add(k.name);
                if(baked)
                {
                    words.Add("LIGHTMAP_ON");
                    if(LightmapSettings.lightmapsMode==LightmapsMode.CombinedDirectional)words.Add("DIRLIGHTMAP_COMBINED");
                }
                if(RenderSettings.fog)words.Add(RenderSettings.fogMode==FogMode.Linear?"FOG_LINEAR":
                    RenderSettings.fogMode==FogMode.Exponential?"FOG_EXP":"FOG_EXP2");
                for(int i=0;i<sub.PassCount;i++)
                {
                    var pass=sub.GetPass(i);
                    if(pass==null)throw new InvalidOperationException("パス情報なし");
                    if(PassAPI.IsGrab(pass) || !string.IsNullOrEmpty(pass.Name) && !m.GetShaderPassEnabled(pass.Name))continue;
                    string mode=PassAPI.Mode(pass);
                    var id=new PassIdentifier((uint)active,(uint)i);
                    foreach(var stage in new[]{ShaderType.Vertex,ShaderType.Fragment,ShaderType.Geometry,ShaderType.Hull,ShaderType.Domain})
                    {
                        if(!PassAPI.Has(pass,stage))continue;
                        var ks=PassAPI.Keywords(shader,active,i,stage);
                        if(!passes.TryGetValue((shader,id,stage),out var rule))
                        {
                            rule=new SDVariantRules(ks);
                            passes.Add((shader,id,stage),rule);
                        }
                        bool canBatch=m.enableInstancing && ks.Contains("INSTANCING_ON");
                        bool stereo=ks.Contains("STEREO_INSTANCING_ON") && !string.Equals(mode,"ShadowCaster",StringComparison.OrdinalIgnoreCase)
                            && !string.Equals(mode,"Meta",StringComparison.OrdinalIgnoreCase);
                        for(int batch=0;batch<=(canBatch?1:0);batch++)
                        for(int eye=0;eye<=(stereo?1:0);eye++)
                        {
                            string key=rule.Add(SDShaderRules.Keywords(words,ks,mode,batch==1,eye==1));
                            string columns=string.Join("\t",Column(shader.name),Column(AssetDatabase.GetAssetPath(shader)),
                                Column(WorldShaders.Key(m)),baked?"baked":"default",active.ToString(),i.ToString(),Column(pass.Name),
                                Column(mode),stage.ToString(),Column(key));
                            expected.Add((rule,key,columns));
                        }
                    }
                }
            }

            internal void Report(bool finished,bool stale=false)
            {
                Directory.CreateDirectory(Folder);
                var text=new StringBuilder("status\tshader\tasset\tmaterial\tcontext\tsubshader\tpass\tname\tlightMode\tstage\tD3D_keywords\n");
                foreach(var row in expected.OrderBy(e=>e.columns,StringComparer.Ordinal))
                {
                    string status=row.rule==null?"UNKNOWN":!finished?"REQUESTED":stale?"SCENE_CHANGED":
                        errors!=0?"CALLBACK_ERROR":row.rule.Status(row.key);
                    text.Append(status).Append('\t').AppendLine(row.columns);
                }
                var path=Folder+(finished?"/comparison.tsv":"/expected.tsv");
                File.WriteAllText(path,text.ToString(),new UTF8Encoding(true));
                Debug.Log($"Teleology   {path}   {scene}   {expected.Count} 行 / D3D 監査対象コールバック {callbacks} / 例外 {errors}。コンパイル前の観測のみ。SDK Build & Test での実表示も確認してください。");
            }
            internal void Unknown(Material m)
            {
                expected.Add((null,null,string.Join("\t",m && m.shader?Column(m.shader.name):"-","-",
                    m?Column(WorldShaders.Key(m)):"-","-","-","-","-","-","-","-")));
            }
        }

        [MenuItem(Menu+"Start audit",true)]
        static bool Ready()=>active==null;
        [MenuItem(Menu+"Start audit")]
        static void StartAudit()
        {
            var scene=SceneManager.GetActiveScene();
            if(!scene.isLoaded || scene.isDirty || string.IsNullOrEmpty(scene.path) || SceneManager.sceneCount!=1 ||
                EditorUserBuildSettings.activeBuildTarget!=BuildTarget.StandaloneWindows64 || Identifier==null)
            {
                Debug.LogWarning("Windows x64 の Unity 6 で、検査する保存済みシーンを 1 つだけ開いてください。");
                return;
            }
            var audit=new Audit{scene=scene.path,stamp=AssetDatabase.GetAssetDependencyHash(scene.path).ToString()};
            var world=WorldShaders.Scan(scene,null,new WorldShaders.Options{Native=false,Particles=false});
            foreach(var group in world.Rows.GroupBy(x=>(x.Material,baked:x.R && x.R.lightmapIndex>=0 && x.R.lightmapIndex<65534)))
            {
                var m=group.Key.Material;
                if(!m || !m.shader) { audit.Unknown(m); continue; }
                try{audit.Include(m,group.Key.baked);}
                catch(Exception ex)
                {
                    audit.Unknown(m);
                    Debug.LogWarning("Teleology パス検査保留   "+m.name+"   "+ex.Message);
                }
            }
            audit.Report(false);
            lock(Gate)active=audit;
        }

        [MenuItem(Menu+"End audit",true)]
        static bool Running()=>active!=null;
        [MenuItem(Menu+"End audit")]
        static void EndAudit()
        {
            Audit audit;
            lock(Gate){audit=active;active=null;}
            if(audit==null)return;
            var scene=SceneManager.GetActiveScene();
            bool stale=scene.isDirty || scene.path!=audit.scene || EditorUserBuildSettings.activeBuildTarget!=BuildTarget.StandaloneWindows64 ||
                audit.stamp!=AssetDatabase.GetAssetDependencyHash(audit.scene).ToString();
            audit.Report(true,stale);
            EditorUtility.RevealInFinder(Folder+"/comparison.tsv");
        }

        public int callbackOrder=>int.MaxValue;
        public void OnProcessShader(Shader shader,ShaderSnippetData snippet,IList<ShaderCompilerData> data)
        {
            lock(Gate)
            {
                var audit=active;
                if(audit==null)return;
                try
                {
                    var pass=(PassIdentifier)Identifier.GetValue(snippet);
                    if(!audit.passes.TryGetValue((shader,pass,snippet.shaderType),out var rule))return;
                    audit.callbacks++;
                    rule.Begin();
                    foreach(var entry in data)
                    {
                        if(entry.shaderCompilerPlatform!=ShaderCompilerPlatform.D3D)continue;
                        rule.Observe(entry.shaderKeywordSet.GetShaderKeywords().Select(k=>k.name),entry.graphicsTier.ToString());
                    }
                }
                catch(Exception){audit.errors++;}
            }
        }
    }
}
#endif
