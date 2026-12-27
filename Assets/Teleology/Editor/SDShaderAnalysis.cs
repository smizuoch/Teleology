#if UNITY_EDITOR && UNITY_6000_0_OR_NEWER
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.Rendering;
using UnityEngine;
using UnityEngine.Rendering;

namespace Teleology
{
    internal static class SDShaderAnalysis
    {
        public const string Version="0.13.0.2";
        internal sealed class Result
        {
            public readonly bool CanInstance,CanRemap,CanLod;
            public readonly string Reason,Fingerprint,Details;
            internal Result(string key,string reason,string details="",bool instance=false,bool remap=false,bool lod=false)
            {
                Fingerprint=key;Reason=reason;Details=details;
                CanInstance=instance;CanRemap=remap;CanLod=lod;
            }
        }

        static readonly Dictionary<string,Result> cache=new Dictionary<string,Result>();
        public static void ClearCache() => cache.Clear();
        static string Digest(string s) => Hash128.Compute(s).ToString();

        static bool Differs(Material m,string k,int expected=0)
        {
            if(!m.HasProperty(k)) return false;
            int i=m.shader.FindPropertyIndex(k);
            if(i<0) return true;
            var type=m.shader.GetPropertyType(i);
            if(type==ShaderPropertyType.Int) return m.GetInteger(k)!=expected;
            return (type!=ShaderPropertyType.Float && type!=ShaderPropertyType.Range) || m.GetFloat(k)!=expected;
        }
        internal static bool SpecialBlend(Material m) =>
            Differs(m,"_DstBlend") || Differs(m,"_M_DstBlend") || Differs(m,"_ZWriteOff") ||
            Differs(m,"_SrcBlend",1) || Differs(m,"_M_SrcBlend",1) ||
            Differs(m,"_ZWrite",1) || Differs(m,"_M_ZWrite",1);
        internal static bool Locked(Material m) => Differs(m,"_ShaderOptimizerEnabled") || Differs(m,"_LockMaterial");
        internal static bool SpecialEffects(Material m)
        {
            if(m.shaderKeywords.Any(ShaderCatalog.Special)) return true;
            foreach(string key in special) if(Differs(m,key)) return true;
            return false;
        }
        static readonly string[] special={
            "_UseAudioLink","_AudioLink","_AudioLinkEnabled","_EnableAudioLink","_UseOutline","_OutlineEnabled",
            "_OutlineWidthMode","_M_OutlineWidthMode","_EnableOutline","_LTCGI","_LTCGIEnabled","_UseLTCGI",
            "_EnableLTCGI","_UseDissolve","_UseFur","_UseVertexAnimation","_EnableVertexManipulation"
        };

        static string Guard(Material m)
        {
            var s=m.shader; string n=s.name;
            if(!s.isSupported || n=="Hidden/InternalErrorShader" || ShaderUtil.ShaderHasError(s)) return "シェーダーが無効です";
            if(ShaderCatalog.Family(n)=="対象外" || n.StartsWith("Hidden/",StringComparison.OrdinalIgnoreCase) ||
               n.StartsWith("Teleology/",StringComparison.OrdinalIgnoreCase) || n.IndexOf("locked",StringComparison.OrdinalIgnoreCase)>=0)
                return "内部・ロック済み・個別対応外";
            if(m.renderQueue<2000 || m.renderQueue>2500 || !string.Equals(m.GetTag("RenderType",false,"Opaque"),"Opaque",StringComparison.OrdinalIgnoreCase))
                return "標準の不透明材質に限定";
            if(!string.Equals(m.GetTag("DisableBatching",false,"False"),"False",StringComparison.OrdinalIgnoreCase))
                return "DisableBatching 指定を保護";
            if(!string.IsNullOrEmpty(m.GetTag("RenderPipeline",false,""))) return "別のレンダーパイプライン指定";
            if(SpecialBlend(m) || Locked(m) || SpecialEffects(m))
                return "特殊な描画設定・キーワードのため維持";
            if(!EditorUtility.IsPersistent(m)) return "一時材質は変更しません";
            using(var so=new SerializedObject(m))
            {
                var parent=so.FindProperty("m_Parent");
                if(parent!=null && parent.objectReferenceValue) return "Material Variant の親参照を保護";
            }
            return null;
        }

        internal static Result Inspect(Material m)
        {
            string fp="";
            if(!m || !m.shader) return new Result(fp,"材質またはシェーダーがありません");
            try
            {
                Shader s=m.shader;
                string path=AssetDatabase.GetAssetPath(s),name=s.name;
                if(string.IsNullOrEmpty(path)) return new Result(fp,"保存先不明のシェーダーを保持");
                bool builtin=ShaderCatalog.IsBuiltIn(path);
                string reason=Guard(m);
                if(reason!=null) return new Result(fp,reason);
                if(GraphicsSettings.currentRenderPipeline || EditorUserBuildSettings.activeBuildTarget!=BuildTarget.StandaloneWindows64 ||
                    SystemInfo.graphicsDeviceType!=GraphicsDeviceType.Direct3D11)
                    return new Result(fp,"Built-in・Windows x64・DX11 で検査してください");
                string[] keywords=m.shaderKeywords.Concat(Shader.enabledGlobalKeywords.Select(k=>k.name))
                    .Distinct(StringComparer.Ordinal).OrderBy(k=>k,StringComparer.Ordinal).ToArray();
                var root=ShaderUtil.GetShaderData(s);
                int active=root.ActiveSubshaderIndex;
                if(active<0 || active>=root.SubshaderCount) return new Result(fp,"有効な SubShader がありません");
                var hash=builtin ? default : AssetDatabase.GetAssetDependencyHash(path);
                if(!builtin && !hash.isValid) return new Result(fp,"依存ファイルを検証できないため保持");
                string dependency=builtin ? "builtin" : hash.ToString();
                string env=string.Join("|",Version,Application.unityVersion,SystemInfo.graphicsDeviceType,EditorUserBuildSettings.activeBuildTarget,
                    Graphics.activeTier,QualitySettings.activeColorSpace,s.maximumLOD,Shader.globalMaximumLOD,active,
                    name,path,dependency,string.Join(" ",keywords));
                string id=Digest(env);
                fp=Digest(id+"|"+AssetDatabase.GetAssetPath(m)+"|"+EditorJsonUtility.ToJson(m));
                if(builtin)
                {
                    bool lit=name=="Standard" || name=="Standard (Specular setup)";
                    bool flat=name=="Unlit/Color" || name=="Unlit/Texture";
                    if(!lit && !flat) return new Result(fp,"専用の組み込みシェーダーを保持");
                    if(lit && Differs(m,"_Mode")) return new Result(fp,"Standard の Opaque 以外を保持");
                    return new Result(fp,"標準の不透明メッシュ","Unity Built-in / "+name,
                        lit && NativeMaterials.Supports(m),true,true);
                }
                if(Array.IndexOf(ShaderCatalog.Stock,name)>=0 &&
                    !(name=="VRChat/Mobile/Standard Lite" || name=="VRChat/Mobile/MatCap Lit"))
                    return new Result(fp,"専用・同名シェーダーを維持");
                if(!path.EndsWith(".shader",StringComparison.OrdinalIgnoreCase) ||
                    (!path.StartsWith("Assets/",StringComparison.Ordinal) && !path.StartsWith("Packages/",StringComparison.Ordinal)))
                    return new Result(fp,"元の ShaderLab を読めないため保持");
                if(!cache.TryGetValue(id,out Result signature))
                {
                    if(cache.Count>=256) cache.Clear();
                    signature=Analyze(id,s,path,root.ActiveSubshader,active,keywords);
                    cache.Add(id,signature);
                }
                if(!signature.CanRemap && !signature.CanInstance) return new Result(fp,signature.Reason,signature.Details);
                for(int i=0;i<m.passCount;i++)
                {
                    string pass=m.GetPassName(i);
                    if(!string.IsNullOrEmpty(pass) && !m.GetShaderPassEnabled(pass))
                        return new Result(fp,"無効化された描画パスを保持",signature.Details);
                }
                bool inst=signature.CanInstance && NativeMaterials.Supports(m);
                string why=signature.CanInstance && !inst ? "Unity の Instancing 判定が未対応" : signature.Reason;
                return new Result(fp,why,signature.Details,inst,signature.CanRemap,signature.CanLod);
            }
            catch(Exception ex) when(!(ex is OutOfMemoryException) && !(ex is OperationCanceledException))
            {
                return new Result(fp,"描画パスを検証できないため保持",ex.GetBaseException().GetType().Name);
            }
        }

        static string ReadSource(string path)
        {
            if(path.StartsWith("Packages/",StringComparison.Ordinal))
            {
                var package=UnityEditor.PackageManager.PackageInfo.FindForAssetPath(path);
                if(package==null || string.IsNullOrEmpty(package.resolvedPath) ||
                    !path.StartsWith("Packages/"+package.name+"/",StringComparison.Ordinal)) return null;
                path=Path.Combine(package.resolvedPath,path.Substring(("Packages/"+package.name+"/").Length));
            }
            var file=new FileInfo(path);
            if(!file.Exists || file.Length<1 || file.Length>2097152) return null;
            return File.ReadAllText(path);
        }

        // Unity's dependency hash follows custom includes, but GetDependencies
        // omits .cginc files. Read the source of project-local includes too.
        // They may turn into ordinary arithmetic after preprocessing.
        static string WithIncludes(string file,string source)
        {
            if(string.IsNullOrEmpty(source)) return null;
            var visited=new HashSet<string>(StringComparer.OrdinalIgnoreCase){file};
            var pending=new Queue<(string file,string text)>();
            pending.Enqueue((file,source));
            var code=new System.Text.StringBuilder(source);
            while(pending.Count>0)
            {
                var current=pending.Dequeue();
                foreach(var raw in SDShaderRules.Includes(current.text))
                {
                    string name=raw.Replace('\\','/');
                    if(string.IsNullOrWhiteSpace(name) || Path.IsPathRooted(name)) return null;
                    string path=name.StartsWith("Assets/",StringComparison.Ordinal) || name.StartsWith("Packages/",StringComparison.Ordinal)
                        ? name : Path.Combine(Path.GetDirectoryName(current.file),name);
                    path=Path.GetRelativePath(Directory.GetCurrentDirectory(),Path.GetFullPath(path)).Replace('\\','/');
                    if(!path.StartsWith("Assets/",StringComparison.Ordinal) && !path.StartsWith("Packages/",StringComparison.Ordinal)) return null;
                    if(!visited.Add(path))continue;
                    if(visited.Count>128)return null;
                    string text=ReadSource(path);
                    if(text==null)
                    {
                        // Only the stock engine headers can be skipped. Check
                        // local names first, so an override never inherits trust.
                        if(name==Path.GetFileName(name) && !File.Exists(path) &&
                            File.Exists(Path.Combine(EditorApplication.applicationContentsPath,"CGIncludes",name)))continue;
                        return null;
                    }
                    if(code.Length+text.Length+1>2097152)return null;
                    code.Append('\n').Append(text);
                    pending.Enqueue((path,text));
                }
            }
            return code.ToString();
        }

        internal static class PassAPI
        {
            static readonly Type P=typeof(ShaderData.Pass);
            static readonly MethodInfo Stage=P.GetMethod("HasShaderStage",new[]{typeof(ShaderType)});
            static readonly PropertyInfo Grab=P.GetProperty("IsGrabPass");
            static readonly MethodInfo Find=P.GetMethod("FindTagValue",new[]{typeof(ShaderTagId)});
            static readonly MethodInfo Compile=P.GetMethod("CompileVariant",new[]{typeof(ShaderType),typeof(string[]),typeof(ShaderCompilerPlatform),typeof(BuildTarget),typeof(GraphicsTier)});
            static readonly MethodInfo Expand=P.GetMethod("PreprocessVariant",new[]{typeof(ShaderType),typeof(string[]),typeof(ShaderCompilerPlatform),typeof(BuildTarget),typeof(GraphicsTier),typeof(bool)});
            static readonly MethodInfo PassKeys=typeof(ShaderUtil).GetMethod("GetPassKeywords",new[]{typeof(Shader),typeof(PassIdentifier).MakeByRefType(),typeof(ShaderType),typeof(ShaderCompilerPlatform)});
            internal static bool Available => Stage!=null && Grab!=null && Find!=null && Compile!=null && Expand!=null && PassKeys!=null;
            internal static bool Has(ShaderData.Pass p,ShaderType stage) => (bool)Stage.Invoke(p,new object[]{stage});
            internal static bool IsGrab(ShaderData.Pass p) => (bool)Grab.GetValue(p);
            internal static string Mode(ShaderData.Pass p) => ((ShaderTagId)Find.Invoke(p,new object[]{new ShaderTagId("LightMode")})).name??"";
            internal static HashSet<string> Keywords(Shader s,int active,int pass,ShaderType stage)
            {
                var args=new object[]{s,new PassIdentifier((uint)active,(uint)pass),stage,ShaderCompilerPlatform.D3D};
                var ks=(LocalKeyword[])PassKeys.Invoke(null,args);
                return new HashSet<string>(ks.Select(k=>k.name),StringComparer.Ordinal);
            }
            static T Read<T>(object value,string key) => (T)value.GetType().GetProperty(key).GetValue(value);
            internal static bool Check(ShaderData.Pass pass,ShaderType stage,string[] keywords,out byte[] code,out string text,out bool instanceBuffer)
            {
                object[] args={stage,keywords,ShaderCompilerPlatform.D3D,BuildTarget.StandaloneWindows64,Graphics.activeTier};
                object info=Compile.Invoke(pass,args);
                code=null;text=null;instanceBuffer=false;
                if(!Read<bool>(info,"Success")) return false;
                code=Read<byte[]>(info,"ShaderData");
                if(code==null || code.Length==0) return false;
                Array bindings=Read<Array>(info,"ConstantBuffers");
                if(bindings!=null) foreach(object binding in bindings)
                {
                    string b=Read<string>(binding,"Name")??"";
                    if(b.StartsWith("UnityInstancing_",StringComparison.Ordinal) &&
                        (stage==ShaderType.Fragment || b=="UnityInstancing_PerDraw0")) instanceBuffer=true;
                }
                object expanded=Expand.Invoke(pass,new object[]{stage,keywords,ShaderCompilerPlatform.D3D,BuildTarget.StandaloneWindows64,Graphics.activeTier,true});
                if(!Read<bool>(expanded,"Success")) return false;
                text=Read<string>(expanded,"PreprocessedCode");
                return !string.IsNullOrWhiteSpace(text) && text.Length<=4194304;
            }
        }

        static Result Analyze(string id,Shader shader,string file,ShaderData.Subshader sub,int active,string[] keywords)
        {
            if(!PassAPI.Available) return new Result(id,"Unity 6 の描画パス検査 API を確認できません");
            if(sub==null || sub.PassCount<1 || sub.PassCount>8) return new Result(id,"描画パス数が検査範囲外");
            var source=ReadSource(file);
            var traits=SDShaderRules.Source(source);
            if(traits.Exclusion!=null) return new Result(id,traits.Exclusion);
            var combined=WithIncludes(file,source);
            if(combined==null) return new Result(id,"include の依存を検証できないため保持");
            if(combined.Length!=source.Length)
            {
                // Dependencies can veto, never grant new opt-in evidence.
                var all=SDShaderRules.Source(combined);
                traits.Exclusion=all.Exclusion;
                traits.IndexDependent|=all.IndexDependent;
                traits.RawInstanceID|=all.RawInstanceID;
                traits.DirectPosition&=all.DirectPosition;
            }
            if(traits.Exclusion!=null) return new Result(id,traits.Exclusion);
            var labels=new List<string>();
            int bases=0,compiled=0;
            bool instance=false,indexed=traits.IndexDependent,unsafePass=false;
            string block="通常の描画パスに Instancing の宣言なし";
            for(int i=0;i<sub.PassCount;i++)
            {
                var pass=sub.GetPass(i);
                if(pass==null || PassAPI.IsGrab(pass)) return new Result(id,"GrabPass またはパス情報なし");
                string light=PassAPI.Mode(pass), mode=SDShaderRules.Mode(light);
                labels.Add((string.IsNullOrEmpty(light) ? "Always" : light)+"/"+pass.Name);
                if(mode=="Other" || !PassAPI.Has(pass,ShaderType.Vertex) || !PassAPI.Has(pass,ShaderType.Fragment) ||
                    PassAPI.Has(pass,ShaderType.Geometry) || PassAPI.Has(pass,ShaderType.Hull) || PassAPI.Has(pass,ShaderType.Domain))
                    return new Result(id,"特殊な描画パス・ステージを維持",string.Join(", ",labels));
                bool main=mode=="Base";
                bool camera=main || string.Equals(light,"ForwardAdd",StringComparison.OrdinalIgnoreCase);
                if(main && ++bases>1) return new Result(id,"複数の基本パスを保護",string.Join(", ",labels));
                var vk=PassAPI.Keywords(shader,active,i,ShaderType.Vertex);
                var fk=PassAPI.Keywords(shader,active,i,ShaderType.Fragment);
                bool testInst=!traits.RawInstanceID && ((main && traits.Declared) || vk.Contains("INSTANCING_ON"));
                if(main && traits.RawInstanceID) block="Instance ID の独自参照を保護";
                if(main) instance=testInst;
                foreach(var stage in new[]{ShaderType.Vertex,ShaderType.Fragment})
                {
                    bool vert=stage==ShaderType.Vertex;
                    var ks=vert ? vk : fk;
                    for(int eye=0;eye<(camera ? 2 : 1);eye++)
                    {
                        byte[] baseline=null;
                        for(int batch=0;batch<(testInst ? 2 : 1);batch++)
                        {
                            bool inst=batch==1;
                            string[] settings=SDShaderRules.Keywords(keywords,ks,light,inst,eye!=0);
                            if(!PassAPI.Check(pass,stage,settings,out byte[] data,out string expanded,out bool bound))
                                return new Result(id,"バリアントが空またはコンパイル不可",string.Join(", ",labels)+" / "+stage+" / "+string.Join(" ",settings));
                            compiled++;
                            if(SDShaderRules.HasSideEffects(expanded)) return new Result(id,"深度・プリミティブ・書き込みの特殊処理を保護");
                            indexed|=SDShaderRules.HasIndex(expanded);
                            if(vert && eye!=0 && (!traits.Stereo || !SDShaderRules.StereoOutput(expanded)))
                                return new Result(id,"SPI の左右出力を確認できません",string.Join(", ",labels));
                            if(!inst) baseline=data;
                            else if(vert && (baseline.SequenceEqual(data) || !SDShaderRules.InstanceTransform(expanded,bound)))
                            {unsafePass=true;block="頂点の個別行列参照を確認できません";}
                            else if(!vert && bound && (!traits.Transfer || !SDShaderRules.FragmentSetup(expanded)))
                            {unsafePass=true;block="ピクセル側の Instance ID 初期化を確認できません";}
                        }
                    }
                }
            }
            string detail="DX11 SubShader "+active+" / "+string.Join(", ",labels)+" / "+compiled+" stage checks";
            if(bases!=1) return new Result(id,"基本描画パスなし",detail);
            instance &= !unsafePass && !indexed && !traits.RawInstanceID;
            if(indexed)block="頂点 ID 依存で描画を維持";
            bool remap=!indexed && !traits.RawInstanceID;
            bool lod=remap && traits.DirectPosition && sub.PassCount==1;
            if(!remap) detail+=" / 頂点・インスタンス ID 依存でメッシュ維持";
            if(!lod && remap) detail+=" / LOD は保留";
            return new Result(id,instance ? "単眼・SPI と個別行列参照を確認。描画比較が必要" : block,detail,instance,remap,lod);
        }
    }
}
#endif
