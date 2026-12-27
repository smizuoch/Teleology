#if SD_TIMING_TEST
using System;
using System.Reflection;
using System.Collections.Generic;
using System.Text.Json;
using Teleology;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEditor;
using Unity.Profiling;
namespace UnityEngine.Rendering
{
    public class GraphicsSettings { public static bool currentRenderPipeline=false; }
}
namespace UnityEngine.SceneManagement
{
    public struct Scene
    {
        public string path,name;
        public bool isDirty;
        public bool IsValid()=>true;
        public bool isLoaded=>true;
        public int handle=>10;
    }
    public static class SceneManager
    {
        public static int sceneCount=1;
        public static Scene scene=new Scene{path="Assets/Scene.unity",name="Scene"};
        public static Scene GetActiveScene()=>scene;
    }
}
namespace Unity.Profiling
{
    public struct ProfilerRecorder
    {
        public static int live;
        public bool Valid;
        public void Dispose(){live--;Valid=false;}
        public static ProfilerRecorder StartNew(int category,string name){live++;return new ProfilerRecorder{Valid=true};}
    }
    public class ProfilerCategory {public const int Internal=0;}
}
namespace UnityEngine
{
    public class Application { public const string unityVersion="TEST"; }
    public class Graphics { public static int activeTier=1; }
    public class Time { public static int frameCount;public static float unscaledDeltaTime=.01f; }
    public class Screen { public static int width=960,height=540; }
    public class QualitySettings
    {
        public static int GetQualityLevel()=>1;
        public static int antiAliasing,vSyncCount,shadowResolution,shadows,activeColorSpace,lodBias,maximumLODLevel;
    }
    public class SystemInfo { public static string graphicsDeviceName="test",graphicsDeviceType="test",graphicsDeviceVersion="test"; }
    public class Hash128 { public static string Compute(string text)=>text; }
    public class JsonUtility
    {
        static JsonSerializerOptions options=new JsonSerializerOptions{IncludeFields=true};
        public static T FromJson<T>(string text)=>JsonSerializer.Deserialize<T>(text,options);
        public static string ToJson(object obj)=>JsonSerializer.Serialize(obj,options);
    }
    public struct FrameTiming
    {
        public double widthScale,heightScale,cpuFrameTime,cpuMainThreadFrameTime,cpuRenderThreadFrameTime,gpuFrameTime,cpuMainThreadPresentWaitTime;
        public ulong frameStartTimestamp;
    }
    public class FrameTimingManager
    {
        public static int mode,reads;
        public static void CaptureFrameTimings(){reads++;if(mode==3)throw new NotSupportedException();}
        public static uint GetLatestTimings(uint count,FrameTiming[] rows)
        {
            rows[0]=new FrameTiming{cpuFrameTime=10,cpuMainThreadFrameTime=4,cpuRenderThreadFrameTime=mode==1?9:3,
                gpuFrameTime=mode==1?3:mode==2?0:9,frameStartTimestamp=(ulong)Time.frameCount,
                widthScale=mode==4?.5:1,heightScale=1};
            return 1;
        }
    }
    public struct Vector2 { public Vector2(float x,float y){} }
    public class GUILayout
    {
        public static void Label(string text,params object[] list){}
        public static bool Button(string text)=>false;
        public static object Width(int value)=>null;
    }
}
namespace UnityEditor
{
    public class EditorUserBuildSettings {public static int activeBuildTarget=1;}
    public class AssetDatabase
    {
        public static string hash="revision";
        public static string AssetPathToGUID(string p)=>p;
        public static string GetAssetDependencyHash(string path)=>hash;
    }
    public class SessionState
    {
        public static readonly Dictionary<string,string> states=new Dictionary<string,string>();
        public static void SetString(string k,string v)=>states[k]=v;
        public static string GetString(string k,string def)=>states.TryGetValue(k,out var v)?v:def;
        public static void EraseString(string k)=>states.Remove(k);
    }
    public class EditorWindow
    {
        public static T GetWindow<T>(string name) where T:new()=>new T();
        public Vector2 minSize;
        public void Repaint(){}
    }
    public class MenuItem:Attribute { public MenuItem(string name){} }
    public enum MessageType { Info,Warning }
    public enum PlayModeStateChange { ExitingPlayMode }
    public class EditorApplication
    {
        public static bool isPlaying=true,isPaused;
        public static Action update;public static Action<PlayModeStateChange> playModeStateChanged;
    }
    public class UnityStats { public static int batches=40,drawCalls=45,setPassCalls=2,triangles=1200; }
    public class EditorGUI
    {
        public struct DisabledScope:IDisposable { public DisabledScope(bool disabled){} public void Dispose(){} }
    }
    public class EditorStyles { public static object wordWrappedLabel,boldLabel; }
    public class EditorGUILayout
    {
        public static Vector2 BeginScrollView(Vector2 v)=>v;
        public static void EndScrollView(){} public static void BeginHorizontal(){} public static void EndHorizontal(){}
        public static void LabelField(string text,params object[] options){} public static void Space(){}
        public static void HelpBox(string v,MessageType type){}
    }
}
static class SDTimingWindowTests
{
    static int n;
    static readonly TimingWindow Window=new TimingWindow();
    static void Call(string method,params object[] arg)=>typeof(TimingWindow)
        .GetMethod(method,BindingFlags.NonPublic|BindingFlags.Instance).Invoke(Window,arg);
    static void Frames(int count,int mode=0)
    {
        FrameTimingManager.mode=mode;
        for(int i=0;i<count;i++)
        {
            Time.frameCount++;EditorApplication.update?.Invoke();
            EditorApplication.update?.Invoke();
        }
    }
    static SDFrameProfile Read()=>SDFrameProfile.Read(SceneManager.scene);
    static void Check(bool b,string why){n++;if(!b)throw new Exception(why);}
    static void Inactive()=>Check(EditorApplication.update==null && ProfilerRecorder.live==0,"no sampler outside measurement");
    static void Main()
    {
        Call("OnEnable");Inactive();Check(!Read().Valid,"no prior measurement");
        Call("StartSample","A");Frames(299);Check(!Read().Valid,"warmup");
        Frames(1);Inactive();
        Check(Read().Valid && Read().Pixel>1,"A GPU pressure");
        Check(FrameTimingManager.reads==300,"no duplicate editor event");
        Call("StartSample","B");Frames(300,1);Inactive();
        Check(Read().Pixel>1,"B must not overwrite A");
        string a=SessionState.GetString("Teleology.FrameSample.v3.A",""),b=SessionState.GetString("Teleology.FrameSample.v3.B","");
        Check(a.Length>20 && b.Length>20 && a!=b,"A and B saved separately");
        Call("StartSample","A");Frames(294);Time.unscaledDeltaTime=.020f;Frames(6);Time.unscaledDeltaTime=.010f;
        var quantiles=JsonDocument.Parse(SessionState.GetString("Teleology.FrameSample.v3.A","")).RootElement;
        Check(quantiles.GetProperty("p95").GetSingle()==10 && quantiles.GetProperty("p99").GetSingle()==20,"p95 and p99");
        Check(quantiles.GetProperty("over90").GetSingle()==2.5f,"deadline misses");
        SessionState.SetString("Teleology.FrameSample.v3.A",a);
        QualitySettings.vSyncCount++;Check(!Read().Valid,"quality mismatch");QualitySettings.vSyncCount--;
        SceneManager.scene.path+="2";Check(!Read().Valid,"scene mismatch");SceneManager.scene.path="Assets/Scene.unity";
        SceneManager.scene.isDirty=true;Check(!Read().Valid,"dirty");SceneManager.scene.isDirty=false;
        Screen.width++;Check(!Read().Valid,"resolution");Screen.width--;
        AssetDatabase.hash="other";Check(!Read().Valid,"asset revision");AssetDatabase.hash="revision";
        Check(Read().Valid,"same profile");
        Call("StartSample","連続");Frames(300,1);Check(!Read().Valid,"continuous hold");
        Frames(240,1);Check(Read().Submission>1,"continuous render confirmed");
        Frames(240);Check(Read().Submission>1,"transient hold");
        Frames(240);Check(Read().Pixel>1,"switch GPU confirmed");
        Frames(240,2);Check(!Read().Valid,"clear bias on missing GPU");Inactive();
        Check(a==SessionState.GetString("Teleology.FrameSample.v3.A","") && b==SessionState.GetString("Teleology.FrameSample.v3.B",""),"continuous preserves A/B");
        Call("StartSample","A");Frames(300,3);Inactive();Check(!Read().Valid,"missing API");
        Call("StartSample","A");Frames(300,4);Inactive();Check(!Read().Valid,"scaled view");
        Call("StartSample","A");Frames(1);Screen.height++;Frames(1);Inactive();Screen.height--;
        Call("StartSample","A");EditorApplication.isPaused=true;Frames(1);Inactive();EditorApplication.isPaused=false;
        Call("StartSample","A");EditorApplication.playModeStateChanged(PlayModeStateChange.ExitingPlayMode);Inactive();
        Call("StartSample","A");Call("OnDisable");Inactive();
        Check(EditorApplication.playModeStateChanged==null,"shutdown");
        Console.WriteLine($"PASS {n} lifecycle and session checks using mock Editor/Unity APIs. No Unity or VRChat execution.");
    }
}
#endif
