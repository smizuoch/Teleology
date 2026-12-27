// .NET 8 test doubles for the Editor-only policy. Compile with ShaderCatalog.cs,
// SDShaderAnalysis.cs + SDShaderRules.cs. Define UNITY_EDITOR, UNITY_6000_0_OR_NEWER,
// SD_SHADER_TEST. Run from ZIP root, passing the scratch directory produced by
// SDShaderVariants.py. Uses that test's actual translated HLSL / SPIR-V outputs.
#if SD_SHADER_TEST
using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using Teleology;
using UnityEngine;
using UnityEditor;
using UnityEngine.Rendering;
using UnityEditor.Rendering;

namespace UnityEngine.Rendering
{
    public enum GraphicsDeviceType { Direct3D11, Vulkan }
    public enum GraphicsTier { Test1, Test2 }
    public enum ShaderPropertyType { Float,Range,Int }
    public static class GraphicsSettings { public static bool currentRenderPipeline; }
    public struct PassIdentifier { public PassIdentifier(uint a,uint b){} }
    public struct ShaderTagId { public string name; public ShaderTagId(string n) {name=n;} }
    public struct LocalKeyword { public string name; }
}
namespace UnityEngine
{
    public class Obj { public static implicit operator bool(Obj o)=>o!=null; }
    public class Shader:Obj
    {
        public string name="AnotherStudio/Unregistered",path="Assets/test.shader";
        public bool isSupported=true;
        public int maximumLOD=500;
        public static int globalMaximumLOD=500;
        public static LocalKeyword[] enabledGlobalKeywords=new LocalKeyword[0];
        public int FindPropertyIndex(string key)=>0;
        public ShaderPropertyType GetPropertyType(int i)=>ShaderPropertyType.Float;
    }
    public class Material:Obj
    {
        public Shader shader=new Shader();
        public bool variant,disabled;
        public int renderQueue=2000,passCount=1;
        public string renderType="Opaque";
        public string[] shaderKeywords=new string[0];
        public string GetTag(string key,bool f,string other)=>key=="RenderType"?renderType:other;
        public HashSet<string> enabled=new HashSet<string>();
        public bool HasProperty(string key)=>enabled.Contains(key);
        public int GetInteger(string key)=>1;
        public float sourceBlend=1;
        public float GetFloat(string key)=>key=="_SrcBlend"?sourceBlend:1;
        public bool GetShaderPassEnabled(string p)=>!disabled;
        public string GetPassName(int i)=>"TEST";
    }
    public struct Hash128
    {
        public string value;
        public bool isValid=>!string.IsNullOrEmpty(value);
        public static string Compute(string text)=>text;
        public override string ToString()=>value;
    }
    public static class Application { public static string unityVersion="test"; }
    public static class SystemInfo { public static GraphicsDeviceType graphicsDeviceType; }
    public static class Graphics { public static GraphicsTier activeTier; }
    public static class QualitySettings { public static int activeColorSpace; }
}
namespace UnityEditor.Rendering
{
    public enum ShaderType {Vertex, Fragment, Geometry, Hull, Domain}
    public enum ShaderCompilerPlatform {D3D}
}
namespace UnityEditor.PackageManager
{
    class PackageInfo { public string resolvedPath="",name=""; public static PackageInfo FindForAssetPath(string path)=>null; }
}
namespace UnityEditor
{
    public enum BuildTarget { StandaloneWindows64 }
    public static class EditorUserBuildSettings { public static BuildTarget activeBuildTarget; }
    public static class EditorUtility { public static bool IsPersistent(Material m)=>true; }
    public static class EditorJsonUtility { public static string ToJson(Material m)=>string.Join(" ",m.shaderKeywords); }
    public class SerializedObject:IDisposable
    {
        readonly Material m;
        public SerializedObject(Material m){this.m=m;}
        public class Property {public bool objectReferenceValue;}
        public Property FindProperty(string key)=>new Property{objectReferenceValue=m.variant};
        public void Dispose(){}
    }
    public static class EditorApplication { public static string applicationContentsPath=>"."; }
    public static class AssetDatabase
    {
        public static string GetAssetPath(Material m)=>"Assets/a.mat";
        public static string GetAssetPath(Shader s)=>s.path;
        public static bool missing;
        public static Hash128 GetAssetDependencyHash(string f)=>new Hash128{value=!missing && File.Exists(f)?File.ReadAllText(f):""};
    }
    public static class ShaderUtil
    {
        public static bool ShaderHasError(Shader s)=>false;
        public static ShaderData GetShaderData(Shader s)=>new ShaderData();
        public static LocalKeyword[] GetPassKeywords(Shader s,in PassIdentifier id,ShaderType stage,ShaderCompilerPlatform cp)=>
            new[]{new LocalKeyword{name="INSTANCING_ON"},new LocalKeyword{name="DIRECTIONAL"}};
    }
    public class ShaderData
    {
        public int ActiveSubshaderIndex=>0;
        public int SubshaderCount=>1;
        public Subshader ActiveSubshader=>new Subshader();
        public static string folder, mode="";
        public static int calls;
        public class Subshader
        {
            public int PassCount=>mode=="double" || mode=="badshadow"?2:1;
            public Pass GetPass(int i)=>new Pass{shadow=mode=="badshadow" && i==0};
        }
        public struct CBuffer { public string Name{get;set;} }
        public class Variant
        {
            public bool Success=>mode!="failed";
            public byte[] ShaderData{get;set;}
            public CBuffer[] ConstantBuffers{get;set;}
            public string PreprocessedCode{get;set;}
        }
        public class Pass
        {
            public bool shadow;
            public string Name=>"TEST";
            public bool IsGrabPass=>mode=="grab";
            public bool HasShaderStage(ShaderType t)=>t==ShaderType.Vertex || t==ShaderType.Fragment || mode=="geometry";
            public ShaderTagId FindTagValue(ShaderTagId key)=>new ShaderTagId(shadow?"ShadowCaster":mode=="special"?"MotionVectors":"ForwardBase");
            string FileKey(ShaderType s,string[] k)=>Path.Combine(folder,s.ToString()+
                (k.Contains("STEREO_INSTANCING_ON")?"1":"0")+(k.Contains("INSTANCING_ON") && mode!="noop"?"1":"0"));
            public Variant CompileVariant(ShaderType s,string[] kw,ShaderCompilerPlatform p,BuildTarget t,GraphicsTier tier)
            {
                ++calls;
                var f=FileKey(s,kw);
                return new Variant{ShaderData=mode=="empty"?Array.Empty<byte>():File.ReadAllBytes(f+".spv"),
                    ConstantBuffers=shadow || mode=="unbound"?null:File.ReadAllLines(f+".buffers").Select(n=>new CBuffer{Name=n}).ToArray()};
            }
            public Variant PreprocessVariant(ShaderType s,string[] kw,ShaderCompilerPlatform p,BuildTarget t,GraphicsTier tier,bool strip)
            {
                string code=File.ReadAllText(FileKey(s,kw)+".txt");
                if(mode=="noeye") code=code.Replace("SV_RenderTargetArrayIndex","notAnEye");
                if(mode=="index") code+="\nuint id : SV_VertexID;";
                if(mode=="uav") code+="\nRWStructuredBuffer<int> x;";
                return new Variant{PreprocessedCode=code};
            }
        }
    }
}
namespace Teleology { internal static class NativeMaterials {public static bool Supports(Material m)=>true;} }

class SDShaderTests
{
    static int passed;
    static void Check(bool ok,string id) {if(!ok) throw new Exception("failed "+id);passed++;}
    static void Main(string[] args)
    {
        string original=File.ReadAllText("Assets/Teleology/Editor/SDShaderExample.shader.txt");
        Check(!ShaderCatalog.NativeBase("TestFixture/SeagrassCeramic"),"not catalogued");
        ShaderData.folder=Path.GetFullPath(args[0]);
        string previous=Directory.GetCurrentDirectory(), temp=Path.Combine(ShaderData.folder,Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(temp,"Assets"));
        try
        {
            Directory.SetCurrentDirectory(temp);
            Directory.CreateDirectory("CGIncludes");
            File.WriteAllText("CGIncludes/UnityCG.cginc","// engine");
            var m=new Material(); var s=m.shader;
            File.WriteAllText(s.path,original);
            var a=SDShaderAnalysis.Inspect(m);
            Check(a.CanInstance && a.CanLod && a.CanRemap,"safe "+a.Reason+" "+a.Details);
            Check(ShaderData.calls==8,"all stages");
            var b=SDShaderAnalysis.Inspect(m);
            Check(b.Fingerprint==a.Fingerprint && ShaderData.calls==8,"cache hit");
            m.shaderKeywords=new[]{"_NORMALMAP"};
            Check(SDShaderAnalysis.Inspect(m).Fingerprint!=a.Fingerprint && ShaderData.calls==16,"keywords invalidate");
            m.shaderKeywords=Array.Empty<string>();
            File.WriteAllText(s.path,original+"\n// SV_VertexID name in a comment");
            Check(SDShaderAnalysis.Inspect(m).CanRemap && ShaderData.calls==24,"dependency invalidation");
            File.WriteAllText(s.path,original+"\nuint id: SV_VertexID;");
            var id=SDShaderAnalysis.Inspect(m);
            Check(!id.CanInstance && !id.CanRemap && !id.CanLod,"vertex ID");
            s.name="Mochie/Standard";
            Check(!SDShaderAnalysis.Inspect(m).CanInstance,"known name with vertex-ID change");
            File.WriteAllText(s.path,original);
            Check(SDShaderAnalysis.Inspect(m).CanInstance,"known name with inspectable pass");
            AssetDatabase.missing=true;
            Check(!SDShaderAnalysis.Inspect(m).CanInstance,"no dependency information");
            AssetDatabase.missing=false;
            File.WriteAllText(s.path,original+"\nfloat x=unity_InstanceID;");
            Check(!SDShaderAnalysis.Inspect(m).CanInstance,"known name with instance branch");
            File.WriteAllText(s.path,original+"\nGrabPass {}");
            Check(!SDShaderAnalysis.Inspect(m).CanInstance,"known name with extra pass");
            s.name="AnotherStudio/Unregistered";
            File.WriteAllText(s.path,original);
            foreach(string mode in new[]{"failed","empty","double","grab","geometry","special","noeye","uav",
                                         "noop","unbound","index","badshadow"})
            {
                SDShaderAnalysis.ClearCache();ShaderData.mode=mode;
                var x=SDShaderAnalysis.Inspect(m);
                if(mode=="index")Check(!x.CanInstance && !x.CanRemap && !x.CanLod,"id in dependency");
                else if(mode=="noop" || mode=="unbound" || mode=="badshadow")Check(!x.CanInstance && x.CanRemap,mode);
                else Check(!x.CanInstance && !x.CanRemap && !x.CanLod,mode);
            }
            ShaderData.mode="";SDShaderAnalysis.ClearCache();
            m.disabled=true;Check(!SDShaderAnalysis.Inspect(m).CanInstance,"disabled pass");
            m.disabled=false;m.variant=true;Check(!SDShaderAnalysis.Inspect(m).CanRemap,"variant");
            m.variant=false;m.renderQueue=3000;Check(!SDShaderAnalysis.Inspect(m).CanRemap,"late queue");
            m.renderQueue=2000;m.renderType="Transparent";Check(!SDShaderAnalysis.Inspect(m).CanInstance,"transparent");
            m.renderType="Opaque";s.name="Hidden/Locked/Foo";Check(!SDShaderAnalysis.Inspect(m).CanRemap,"locked");
            s.name="Wild/LTCGI";Check(!SDShaderAnalysis.Inspect(m).CanRemap,"LTCGI");
            s.name="Wild/Unaffiliated";SystemInfo.graphicsDeviceType=GraphicsDeviceType.Vulkan;
            Check(!SDShaderAnalysis.Inspect(m).CanInstance,"wrong device");
            SystemInfo.graphicsDeviceType=GraphicsDeviceType.Direct3D11;
            foreach(var k in new[]{"_ShaderOptimizerEnabled","_DstBlend","_AudioLinkEnabled","_UseOutline"})
            {m.enabled.Add(k);Check(!SDShaderAnalysis.Inspect(m).CanRemap,k);m.enabled.Clear();}
            m.enabled.Add("_SrcBlend");
            m.sourceBlend=5;
            Check(SDShaderAnalysis.SpecialBlend(m),"nonstandard source blend");
            m.sourceBlend=1;
            Check(!SDShaderAnalysis.SpecialBlend(m),"opaque source blend");
            m.enabled.Clear();
            foreach(var code in new[]{"GrabPass {}","Stencil { }","UsePass \"foo\"","Blend SrcAlpha OneMinusSrcAlpha",
                "ZWrite Off","ZTest Always","ColorMask RGB","#pragma geometry gs","#pragma hull hull","#pragma domain ds",
                "#pragma instancing_options procedural:setup","SV_PrimitiveID","SV_Depth","RWTexture2D","_Time.y",
                "_CameraDepthTexture","AudioLinkData","_VRChatCameraMode","_UseDissolve","_WindSpeed",
                "Blend One Zero, One One","Pass { Cull Back Offset -1, -1 }"})
            {
                var f=SDShaderRules.Source(original+"\n"+code);
                Check(f.Exclusion!=null,code);
            }
            var raw=SDShaderRules.Source(original+"\nfloat a=unity_InstanceID;");
            Check(raw.RawInstanceID,"instance usage");
            Check(SDShaderRules.Source(original+"\n#if defined(INSTANCING_ON)").RawInstanceID,"custom branching");
            Check(SDShaderRules.Source(original+"\n#pragma instancing_options assumeuniformscaling").RawInstanceID,"scale assumption");
            Check(!SDShaderRules.Source(original.Replace("UNITY_SETUP_INSTANCE_ID(input);","")).Stereo,"missing custom SPI setup");
            Check(!SDShaderRules.Source(original+"\ninput.position.xyz+=delta;").DirectPosition,"displacement");
            Check(!SDShaderRules.Source(original+"\nclip(c);").DirectPosition,"alpha test");
            var custom=original.Replace("input.position","model.position").Replace("Input input","Input model");
            Check(!SDShaderRules.Source(custom+"\nmodel.position.xyz+=delta;").DirectPosition,"custom input name");
            Check(!SDShaderRules.Source(original+"\no.pos.xy += center;").DirectPosition,"post projection");
            Check(!SDShaderRules.Source(original.Replace("input.position);","input.position)+offset;")).DirectPosition,"projection expression");
            Check(SDShaderRules.Source(original+"\nBlend One Zero, One Zero").Exclusion==null,"equivalent separate blend");
            foreach(var effect in new[]{"RWBuffer<float4> dst;","InterlockedAdd(v,1);","uint s:SV_SampleIndex;"})
                Check(SDShaderRules.HasSideEffects(effect),"side effect in include "+effect);
            Check(SDShaderRules.Source(original+"\n// _Time\n/*GrabPass*/ Blend Off\nZWrite On").Exclusion==null,"comments");
            Check(SDShaderRules.Keywords(Array.Empty<string>(),new HashSet<string>{"SHADOWS_DEPTH"},"SHADOWCASTER",false,false)
                .Contains("SHADOWS_DEPTH"),"upper case shadow caster");
            string main=original.Replace("struct Input {","#include \"extra.cginc\"\n struct Input {");
            File.WriteAllText(s.path,main);
            File.WriteAllText("Assets/extra.cginc","#include \"nested.cginc\"\n");
            foreach(string dependency in new[]{"#define F(v) (v.instanceID)","#define F(v) _Time.y","uint custom:SV_VertexID;","// ok"})
            {
                File.WriteAllText("Assets/nested.cginc",dependency);
                SDShaderAnalysis.ClearCache();
                var x=SDShaderAnalysis.Inspect(m);
                Check(dependency=="// ok" ? x.CanInstance && x.CanRemap :
                    !x.CanInstance && !x.CanRemap && !x.CanLod, "nested include "+dependency);
            }
            File.WriteAllText(s.path,main.Replace("extra.cginc","missing.cginc"));
            Check(!SDShaderAnalysis.Inspect(m).CanInstance,"unresolved include");
            File.WriteAllText(s.path,original);
            var keys=SDShaderRules.Keywords(new[]{"INSTANCING_ON","UNUSED","NORMAL","NORMAL"},new HashSet<string>{"DIRECTIONAL","NORMAL","INSTANCING_ON"},"ForwardBase",false,true);
            Check(string.Join("|",keys)=="DIRECTIONAL|NORMAL|STEREO_INSTANCING_ON","keyword filtering");
            s.path="";s.name="Standard";Check(!SDShaderAnalysis.Inspect(m).CanRemap,"missing path");
            s.path="Resources/unity_builtin_extra";s.name="Unlit/Color";
            var flat=SDShaderAnalysis.Inspect(m);Check(flat.CanLod && flat.CanRemap && !flat.CanInstance,"flat");
            s.name="Standard";Check(SDShaderAnalysis.Inspect(m).CanInstance,"stock");
            s.name="UI/Default";Check(!SDShaderAnalysis.Inspect(m).CanRemap,"UI");
            Console.WriteLine("PASS "+passed+" shader checks including positive reflection fixture, refusal and cache invalidation.");
        }
        finally {Directory.SetCurrentDirectory(previous);Directory.Delete(temp,true);}
    }
}
#endif
