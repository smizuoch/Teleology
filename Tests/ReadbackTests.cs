// Standalone .NET 8 logic test. Compile together with Extras/TeleologyVisibility.cs.txt
// renamed to TeleologyVisibility.cs outside Unity. Do not import these mocks into Assets.
using System;
using System.Reflection;
using UdonSharp;
using UnityEngine;
using VRC.SDK3.Rendering;
using VRC.SDKBase;

namespace UnityEngine
{
    public class TooltipAttribute : Attribute {public TooltipAttribute(string msg){}}
    public class Camera { public enum StereoscopicEye { Left, Right } }
    public struct Vector3
    {
        public float x,y,z;
        public Vector3(float a,float b,float c) {x=a;y=b;z=c;}
        public static Vector3 forward=>new Vector3(0,0,1);
        public float sqrMagnitude => x*x+y*y+z*z;
        public Vector3 normalized { get {float n=MathF.Sqrt(sqrMagnitude);return n>0 ? new Vector3(x/n,y/n,z/n) : default;} }
        public static Vector3 operator -(Vector3 a,Vector3 b) => new Vector3(a.x-b.x,a.y-b.y,a.z-b.z);
        public static float Dot(Vector3 a,Vector3 b) => a.x*b.x+a.y*b.y+a.z*b.z;
    }
    public struct Quaternion
    {
        public float yaw;
        public static Vector3 operator *(Quaternion q,Vector3 v) =>
            new Vector3(MathF.Cos(q.yaw)*v.x+MathF.Sin(q.yaw)*v.z, v.y, -MathF.Sin(q.yaw)*v.x+MathF.Cos(q.yaw)*v.z);
    }
    public struct Vector4 {public float x,y,z,w; public Vector4(float a,float b,float c,float d){x=a;y=b;z=c;w=d;}}
    public static class Time
    {
        static float now;
        public static int calls;
        public static float realtimeSinceStartup { get {calls++;return now;} set {now=value;} }
    }
    public static class Mathf {public static float Abs(float x) => MathF.Abs(x);}
    public enum TextureFormat { RGBA32 }
    public struct LayerMask {public int value{get;set;}}
    public struct Color32 {public byte r,g,b,a;}
    public class Material
    {
        public float token=-1;
        public Vector4 center,dir;
        public void SetFloat(string key,float x)
        {
            if(key!="_SDNonce") throw new Exception(key);
            token=x;
        }
        public void SetVector(string key,Vector4 v)
        {
            if(key=="_SDEye") center=v;
            else if(key=="_SDForward") dir=v;
            else throw new Exception(key);
        }
    }
    public class RenderTexture { public int width,height=1,antiAliasing=1; }
    public class Texture2D {}
}

namespace UdonSharp
{
    public enum BehaviourSyncMode { None }
    public class UdonBehaviourSyncModeAttribute : Attribute {public UdonBehaviourSyncModeAttribute(BehaviourSyncMode m){}}
    public abstract class UdonSharpBehaviour
    {
        public virtual void PostLateUpdate(){}
        public virtual void OnAsyncGpuReadbackComplete(VRCAsyncGPUReadbackRequest req){}
    }
}
namespace VRC.SDKBase
{
    public static class Utilities
    {
        public static int checks;
        public static bool IsValid(object obj) {checks++;return obj!=null;}
    }
    public static class VRCGraphics
    {
        public static int blits,levels;
        public static void Blit(object input,RenderTexture output,Material effect,int pass)
        {
            int i=levels%4;
            if(input==null || output==null || effect==null || pass!=(i==0?0:1) ||
                output.width!=(64>>i) || (i>0 && ((RenderTexture)input).width!=2*output.width))
                throw new Exception("Pyramid pass dependency");
            levels++;
        }
        public static void Blit(Texture2D tex,RenderTexture rt,Material mat)
        {
            if(tex==null || rt==null || mat==null) throw new Exception("Missing GPU resource");
            blits++;
        }
    }
}
namespace VRC.SDK3.Rendering
{
    public sealed class VRCCameraSettings
    {
        public static VRCCameraSettings ScreenCamera;
        public bool Active=true,StereoEnabled=true;
        public float NearClipPlane=.04f,FarClipPlane=500;
        public Vector3 Position,Forward=new Vector3(0,0,1),Left=new Vector3(-.032f,0,0),Right=new Vector3(.032f,0,0);
        LayerMask stored;
        public int reads,writes,eyeQueries,rotationQueries,distanceQueries;
        public Quaternion leftRotation,rightRotation;
        public float[] distances=new float[32];
        public float[] LayerCullDistances {get {distanceQueries++;return distances;}}
        public LayerMask CullingMask
        {
            get {reads++;return stored;}
            set {writes++;stored=value;}
        }
        public static Vector3 GetEyePosition(Camera.StereoscopicEye eye)
        {
            ScreenCamera.eyeQueries++;
            return eye==Camera.StereoscopicEye.Left ? ScreenCamera.Left : ScreenCamera.Right;
        }
        public static Quaternion GetEyeRotation(Camera.StereoscopicEye eye)
        {
            ScreenCamera.rotationQueries++;
            return eye==Camera.StereoscopicEye.Left ? ScreenCamera.leftRotation : ScreenCamera.rightRotation;
        }
    }
    public struct VRCAsyncGPUReadbackRequest
    {
        public bool hasError;
        public Color32[] data;
        public bool TryGetData(Color32[] dst,int layer)
        {
            if(layer!=0 || data==null || dst.Length!=data.Length) return false;
            data.CopyTo(dst,0);
            return true;
        }
    }
    public static class VRCAsyncGPUReadback
    {
        public static int count;
        public static void Request(RenderTexture t,int mip,TextureFormat fmt,UdonSharpBehaviour receiver)
        {
            if(mip!=0 || fmt!=TextureFormat.RGBA32 || t==null || receiver==null || VRCGraphics.blits!=count+1)
                throw new Exception("Readback contract");
            count++;
        }
    }
}

internal static class ReadbackTests
{
    const int A=1<<22,B=1<<30,Wall=1<<9,Other=unchecked((int)0x80000810),Initial=A|B|Wall|Other;
    static int assertions,scenarios;
    static TeleologyVisibility sd;
    static VRCCameraSettings Cam => VRCCameraSettings.ScreenCamera;
    static int Mask { get=>Cam.CullingMask.value;set=>Cam.CullingMask=new LayerMask{value=value}; }
    static void Assert(bool ok,string message)
    {
        assertions++;
        if(!ok) throw new Exception($"Case {scenarios} / check {assertions}: {message}");
    }
    static void Event(string name) => typeof(TeleologyVisibility).GetMethod(name,BindingFlags.NonPublic|BindingFlags.Instance).Invoke(sd,null);
    static void Tick(float t) {Time.realtimeSinceStartup=t;sd.PostLateUpdate();}
    static void Begin(bool enabled=true,int[] ids=null,int wallLayer=9)
    {
        scenarios++;
        VRCGraphics.blits=0;VRCGraphics.levels=0;VRCAsyncGPUReadback.count=0;
        VRCCameraSettings.ScreenCamera=new VRCCameraSettings();
        Mask=Initial;
        Time.realtimeSinceStartup=0;
        sd=new TeleologyVisibility {geometry=new Texture2D(),evaluator=new Material(),mask=new RenderTexture{width=2},
            layers=ids??new[]{22,30},wallLayer=wallLayer,enableExperimental=enabled};
#if READBACK_BASELINE
        Event("Start");
#endif
    }
    static VRCAsyncGPUReadbackRequest Result(int hidden=A)
    {
        byte nonce=(byte)(sd.evaluator.token==1f?255:0);
        Color32 Pixel(int bit) => new Color32{r=(byte)((hidden&bit)!=0?255:0),g=255,b=nonce,a=255};
        return new VRCAsyncGPUReadbackRequest{data=new[]{Pixel(A),Pixel(B)}};
    }
    static void Complete(VRCAsyncGPUReadbackRequest req) => sd.OnAsyncGpuReadbackComplete(req);
    static void Hide()
    {
        Begin();Tick(0);Complete(Result());Tick(.01f);
        Assert(Mask==(Initial&~A) && sd.hiddenLayerBits==A,"valid result applied");
    }
    static void Guard(Action change)
    {
        Hide();change();Tick(.02f);
        Assert((Mask&A)!=0 && sd.hiddenLayerBits==0,"failed to restore hidden layer");
    }
    static void Corrupt(int kind)
    {
        Hide();Travel(1f);Tick(.10f);
        var r=Result(B);
        switch(kind)
        {
            case 0:r.data[1].b=255;break; // stale nonce on one channel
            case 1:r.data[0].g=0;break;
            case 2:r.data[1].a=240;break;
            case 3:r.data[0].r=128;break;
            case 4:r.hasError=true;break;
            case 5:r.data=null;break;
            case 6:r.data=new Color32[1];break;
        }
        Complete(r);Tick(.11f);Tick(1);
        Assert(sd.faulted && Mask==Initial && sd.rejectedRequests==1 && VRCAsyncGPUReadback.count==2,"bad frame must fail open");
    }
    static void Travel(float x)
    {
        Cam.Position=new Vector3(x,0,0);
        Cam.Left=new Vector3(x-.032f,0,0);Cam.Right=new Vector3(x+.032f,0,0);
    }
    static void Depth()
    {
        sd.useLiveDepth=true;
        sd.pyramid=new Material();
        sd.depth64=new RenderTexture{width=64};sd.depth32=new RenderTexture{width=32};
        sd.depth16=new RenderTexture{width=16};sd.depth8=new RenderTexture{width=8};
    }
    static void Stationary(string name,bool enabled,bool stereo,int proof)
    {
        Begin(enabled);Depth();
        var cam=Cam;cam.StereoEnabled=stereo;
        Utilities.checks=Time.calls=cam.reads=cam.writes=cam.eyeQueries=0;
        for(int i=0;i<900;i++)
        {
            int before=VRCAsyncGPUReadback.count;
            Tick(i/90f);
            if(before!=VRCAsyncGPUReadback.count) Complete(Result(proof));
        }
        int reads=cam.reads,writes=cam.writes,eyes=cam.eyeQueries;
        int requests=VRCAsyncGPUReadback.count,blits=VRCGraphics.blits+VRCGraphics.levels;
        Console.WriteLine($"{name},{requests},{blits},{reads},{writes},{eyes},{Utilities.checks},{Time.calls},{cam.rotationQueries},{cam.distanceQueries}");
        Assert(Mask==(enabled ? Initial&~proof : Initial),"stationary mask");
        Assert(blits==requests*5 && sd.completedRequests==requests,"one callback per five blits");
#if READBACK_BASELINE
        Assert(requests==(enabled ? 113 : 0),"baseline dispatch cadence");
#else
        Assert(requests==(enabled ? 1 : 0),"no repeated readback for static pose");
        Assert(writes==(enabled && proof!=0 ? 1 : 0),"mask only on a change");
        if(!enabled) Assert(Utilities.checks==0 && Time.calls==0 && reads==0 && eyes==0,"no idle SDK traffic");
        if(!stereo) Assert(eyes==0,"desktop needs no eye sampling");
        if(proof==0) Assert(reads==1 && eyes==2 && Utilities.checks<125,"empty proof performs only pose polls");
        if(enabled && proof!=0) Assert(reads==900 && eyes==(stereo ? 1800 : 0),"per-frame guards retained");
        Assert(cam.rotationQueries==(enabled && stereo && proof!=0 ? 1798 : 0),"only an active VR proof reads eye rotations");
        Assert(cam.distanceQueries==writes,"only applying a mask requests layer cull distances");
#endif
    }
    static void Main()
    {
        Console.WriteLine("mode,readbacks,blits,mask_reads,mask_writes,eye_queries,validity_checks,time_reads,eye_rotations,layer_distances");
        Stationary("off",false,true,A);
        Stationary("vr_hidden",true,true,A);
        Stationary("desktop_hidden",true,false,A);
        Stationary("vr_clear",true,true,0);
#if !READBACK_BASELINE
        Begin(false);Tick(0);
        Assert(VRCAsyncGPUReadback.count==0 && Mask==Initial,"opt-in disabled");
        sd.enableExperimental=true;Tick(.01f);
        Assert(VRCAsyncGPUReadback.count==1 && sd.evaluator.token==1 && sd.evaluator.center.w==.85f &&
               sd.evaluator.dir.z==1 && sd.evaluator.dir.w==500,"shader input protocol");
        Complete(Result());
        Assert(Mask==Initial && sd.completedRequests==1,"callback deferred");
        Tick(.02f);
        Assert(Mask==(Initial&~A),"deferred write");
        Complete(Result(B));Tick(.03f);
        Assert(Mask==(Initial&~A) && sd.completedRequests==1,"unsolicited callback ignored");
        Mask^=(1<<11)|(1<<12);int unrelated=Mask&~(A|B);
        Travel(1f);Tick(.1f);
        Assert(VRCAsyncGPUReadback.count==2 && sd.evaluator.token==0,"next nonce");
        Complete(Result(B));Tick(.12f);
        Assert(Mask==(unrelated|A) && sd.hiddenLayerBits==B,"change layer without touching unrelated bits");
        Event("OnDisable");
        Assert(Mask==(unrelated|A|B) && sd.hiddenLayerBits==0,"disable restores only changed bits");

        Begin();Mask&=~B;Tick(0);Complete(Result(A|B));Tick(.01f);
        Assert(sd.hiddenLayerBits==A,"do not claim initially off bits");
        sd.enableExperimental=false;Tick(.05f);
        Assert(Mask==(Initial&~B),"disabled baseline retained");
        foreach(var bad in new[]{new[]{21,22},new[]{22,31},new[]{22,22},new int[0],new int[10]})
        {
            Begin(true,bad);Tick(0);
            Assert(sd.faulted && VRCGraphics.blits==0,"invalid layer list");
        }
        Begin(true,null,30);Tick(0);Assert(sd.faulted && VRCGraphics.blits==0,"wall-target overlap");
        Begin();Mask&=~Wall;Tick(0);Assert(VRCGraphics.blits==0,"missing wall");
        Begin();VRCCameraSettings.ScreenCamera=null;Tick(0);Assert(VRCGraphics.blits==0,"missing camera");
        Guard(()=>Cam.Left=new Vector3(.751f,0,0));
        Guard(()=>Cam.Right=new Vector3(.751f,0,0));
        Guard(()=>Cam.leftRotation=new Quaternion{yaw=.11f});
        Guard(()=>Cam.rightRotation=new Quaternion{yaw=-.11f});
        Guard(()=>Cam.rightRotation=new Quaternion{yaw=float.NaN});
        Begin();Tick(0);Complete(Result());Cam.leftRotation=new Quaternion{yaw=.2f};Tick(.01f);
        Assert(Mask==Initial && sd.hiddenLayerBits==0,"asymmetric view cannot use the center proof");
        Tick(.11f);Tick(.21f);Assert(VRCGraphics.blits==1,"an unsupported fixed pose does not resubmit");
        Begin();Tick(0);Complete(Result());Cam.distances[9]=1f;Tick(.01f);
        Assert(Mask==Initial && Cam.distanceQueries==1,"wall can be culled closer than the far plane");
        Tick(.11f);Assert(VRCGraphics.blits==1,"restricted layer remains visible while stationary");
        Cam.distances[9]=Cam.FarClipPlane;Travel(1);Tick(.21f);Complete(Result());Tick(.22f);
        Assert(Mask==(Initial&~A) && Cam.distanceQueries==2,"full-distance wall can occlude again");
        Begin();Tick(0);Complete(Result());Cam.distances=new float[1];Tick(.01f);
        Assert(Mask==Initial,"incomplete layer culling data");
        Begin();Tick(0);Complete(Result());sd.wallLayer=32;Tick(.01f);
        Assert(Mask==Initial,"wall index change is not trusted");
        Guard(()=>Cam.Position=new Vector3(.751f,0,0));
        Guard(()=>Cam.Forward=new Vector3(.12f,0,1));
        Guard(()=>Cam.NearClipPlane=.2f);
        Guard(()=>Cam.FarClipPlane=900f);
        Guard(()=>Cam.Active=false);
        Guard(()=>Mask&=~Wall);
        Guard(()=>sd.mask.antiAliasing=2);
        Guard(()=>sd.mask.width=7);
        Guard(()=>sd.geometry=null);
        Guard(()=>sd.enableExperimental=false);
        Hide();Cam.Forward=new Vector3(.07f,0,1);Cam.Left=new Vector3(.74f,0,0);Tick(.03f);
        Assert(sd.hiddenLayerBits==A,"within proof radius and heading");
        Begin();Tick(0);Complete(Result());Cam.Right=new Vector3(1,0,0);Tick(.01f);
        Assert(Mask==Initial,"recheck on frame after callback");
        Begin();Tick(0);Cam.Forward=new Vector3(1,0,0);Tick(.01f);Cam.Forward=new Vector3(0,0,1);
        Complete(Result());Tick(.03f);
        Assert(Mask==Initial && sd.rejectedRequests==1,"invalid pending pose cannot recover old result");
        Hide();Travel(1f);Tick(.1f);Tick(.12f);Tick(.24f);Tick(.29f);
        Assert(VRCAsyncGPUReadback.count==2 && sd.hiddenLayerBits==0,"single pending slot, stale pose released");
        Tick(.41f);
        Assert(Mask==Initial,"expired in-flight request");
        int timeCalls=Time.calls,checks=Utilities.checks;
        Tick(.42f);
        Assert(Time.calls==timeCalls && Utilities.checks==checks,"quarantined slot has no polling");
        Tick(.9f);Tick(2);
        Assert(VRCAsyncGPUReadback.count==2,"no slot reuse after timeout");
        Complete(Result());Tick(2.02f);
        Assert(sd.rejectedRequests==1 && Mask==Initial && VRCAsyncGPUReadback.count==3,"late completion rejected");
        Complete(Result(B));Tick(2.03f);
        Assert(Mask==(Initial&~B),"fresh proof after delayed callback");
        Begin();Tick(0);Event("OnDisable");Complete(Result());Tick(.04f);
        Assert(Mask==Initial && sd.rejectedRequests==1,"disabled while in flight");
        Begin();Tick(0);Time.realtimeSinceStartup=.31f;Complete(Result());
        Assert(Mask==Initial && sd.rejectedRequests==1,"callback older than watchdog");
        for(int i=0;i<7;i++) Corrupt(i);
        Begin();sd.useLiveDepth=true;Tick(0);
        Assert(VRCGraphics.blits==0 && Mask==Initial,"missing pyramid fail open");
        Depth();
        Tick(.10f);Complete(Result());Tick(.11f);
        Assert(VRCGraphics.levels==4 && sd.pyramid.token==sd.evaluator.token &&
               sd.pyramid.dir.w==500 && sd.hiddenLayerBits==A,"four passes before mask");
        sd.depth8=null;Tick(.12f);Assert(Mask==Initial,"pyramid invalid restores");
        Hide();for(int i=1;i<=70;i++){Travel(i*.01f);Tick(.01f+i*.01f);}
        Assert(sd.hiddenLayerBits==A && VRCAsyncGPUReadback.count==1,"slow movement within original anchor");
        Travel(.72f);Tick(.73f);
        Assert(Mask==Initial && VRCAsyncGPUReadback.count==2,"eye leaves original ball before center");
        Complete(Result(B));Tick(.74f);
        Assert(Mask==(Initial&~B),"fresh proof uses new position");
        Hide();
        for(int i=1;i<=9;i++){Cam.Forward=new Vector3(i*.01f,0,1);Tick(i*.03f);}
        Assert(sd.hiddenLayerBits==A && VRCAsyncGPUReadback.count==1,"heading anchored");
        Cam.Forward=new Vector3(.11f,0,1);Tick(.28f);
        Assert(sd.hiddenLayerBits==0 && VRCAsyncGPUReadback.count==2,"turn invalidates proof");
        Hide();Tick(.32f);
        Assert(Mask==Initial,"suspension watchdog");
        Hide();Tick(.005f);Assert(Mask==Initial,"backwards time expires cached proof");
        Hide();Tick(float.NaN);Assert(Mask==Initial,"invalid clock fails open");
        Begin();Tick(0);Complete(Result(0));Tick(.01f);Travel(.21f);Tick(.1f);
        Assert(Mask==Initial && VRCAsyncGPUReadback.count==2,"clear proof resampled after motion");
        Complete(Result(A|B));Tick(.11f);Assert(Mask==(Initial&~(A|B)),"new mask claims both layers");
        Cam.Active=false;Tick(.12f);Assert(Mask==Initial,"all owned bits released");
        Hide();var saved=Cam;VRCCameraSettings.ScreenCamera=null;Tick(.02f);
        sd.enableExperimental=false;VRCCameraSettings.ScreenCamera=saved;Tick(.03f);
        Assert(Mask==Initial && sd.hiddenLayerBits==0,"camera unavailable during release, restoration retried");
        Hide();Cam.StereoEnabled=false;Cam.Right=new Vector3(3,0,0);Tick(.02f);
        Assert(sd.hiddenLayerBits==A,"desktop uses center only");
        Cam.StereoEnabled=true;Tick(.03f);Assert(Mask==Initial,"stereo resumes eye guard");
        Begin();Cam.Forward=default;Tick(0);Assert(VRCGraphics.blits==0,"zero forward");
        Begin();Cam.Position=new Vector3(float.NaN,0,0);Tick(0);Assert(VRCGraphics.blits==0,"invalid pose");
        Begin();Cam.StereoEnabled=false;Cam.Position=new Vector3(float.NaN,0,0);Tick(0);
        Assert(VRCGraphics.blits==0,"invalid desktop pose");
        Begin();Travel(4097);Tick(0);
        Assert(VRCGraphics.blits==0 && !sd.faulted,"avoid dispatch outside shader coordinate range");
        Travel(0);Tick(.1f);Complete(Result());Tick(.11f);
        Assert(Mask==(Initial&~A),"resume after returning to the valid range");
        Begin();Depth();Cam.StereoEnabled=false;Cam.Position=new Vector3(0,-4096,0);Tick(0);
        Assert(VRCGraphics.blits==0 && VRCGraphics.levels==0,"live depth boundary is exclusive");
        Cam.Position=default;Cam.FarClipPlane=.08f;Tick(.1f);
        Assert(VRCGraphics.blits==0 && VRCGraphics.levels==0,"live depth rejects short clip distances");
        Begin();Cam.FarClipPlane=float.PositiveInfinity;Tick(0);
        Assert(VRCGraphics.blits==0,"infinite far clip");
        Begin();Tick(float.PositiveInfinity);Tick(.1f);
        Assert(VRCGraphics.blits==1 && sd.evaluator.token==1,"invalid startup clock cannot poison dispatch");
        Complete(Result());Tick(.11f);Assert(Mask==(Initial&~A),"valid request after invalid startup time");
        Begin();Tick(0);Complete(Result(0));Cam.Active=false;Tick(.1f);
        Assert(Mask==Initial && VRCGraphics.blits==1,"sleeping after empty proof cannot hide");
        Cam.Active=true;Tick(.2f);Complete(Result(A));Tick(.21f);
        Assert(Mask==(Initial&~A),"camera reactivation after empty proof requests fresh proof");
        Begin();Tick(0);Complete(Result(0));Cam.Forward=new Vector3(.05f,0,1);Tick(.1f);
        Assert(Mask==Initial && VRCGraphics.blits==2,"clear proof retests on heading change");
        Hide();Mask|=A;Tick(.02f);Assert(Mask==(Initial&~A),"owned bit reconciled after camera reset");
        Event("OnDisable");Tick(.1f);Assert(Mask==Initial && VRCAsyncGPUReadback.count==2,"reenable needs fresh proof");
        Begin();Tick(0);Time.realtimeSinceStartup=float.NaN;Complete(Result());
        Assert(sd.rejectedRequests==1 && Mask==Initial,"invalid callback clock");
#endif
        Console.WriteLine($"PASS ReadbackTests: {scenarios} scenarios, {assertions} checks (mock camera and GPU callbacks)");
    }
}
