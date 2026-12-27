#if UNITY_EDITOR && UNITY_6000_0_OR_NEWER
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Teleology
{
    internal sealed class SDScenarioSuite
    {
        sealed class State:IDisposable
        {
            readonly float camera=Shader.GetGlobalFloat("_VRChatCameraMode"),mirror=Shader.GetGlobalFloat("_VRChatMirrorMode");
            readonly int mask=Shader.GetGlobalInteger("_VRChatCameraMask");
            readonly Vector4 reflected=Shader.GetGlobalVector("_VRChatMirrorCameraPos"),
                position=Shader.GetGlobalVector("_VRChatPhotoCameraPos"),rotation=Shader.GetGlobalVector("_VRChatPhotoCameraRot");
            readonly Texture audio=Shader.GetGlobalTexture("_AudioTexture");
            readonly bool invert=GL.invertCulling;
            readonly Camera cam;
            bool sampled;
            internal State(Camera camera){cam=camera;}
            internal void Sample(HiZProbe.Ref root,AnimationClip clip,float fraction)
            {
                var go=root.Resolve(SceneManager.GetActiveScene());
                if(!go || AnimationMode.InAnimationMode())throw new InvalidOperationException("再生対象がないか、別のアニメーションを編集中です。");
                var animator=go.GetComponent<Animator>();
                if(animator && !animator.runtimeAnimatorController)throw new InvalidOperationException("Controller が未指定の Animator ではサンプルできません。");
                foreach(var b in AnimationUtility.GetCurveBindings(clip))
                    if(!AnimationUtility.GetAnimatedObject(go,b))
                        throw new InvalidOperationException("クリップの対象が見つかりません。"+b.path);
                AnimationMode.StartAnimationMode();sampled=true;
                AnimationMode.BeginSampling();
                try{AnimationMode.SampleAnimationClip(go,clip,clip.length*fraction);}
                finally{AnimationMode.EndSampling();}
            }
            public void Dispose()
            {
                try{if(sampled)AnimationMode.StopAnimationMode();}
                finally
                {
                    GL.invertCulling=invert;
                    Shader.SetGlobalFloat("_VRChatCameraMode",camera);
                    Shader.SetGlobalFloat("_VRChatMirrorMode",mirror);
                    Shader.SetGlobalInteger("_VRChatCameraMask",mask);
                    Shader.SetGlobalVector("_VRChatMirrorCameraPos",reflected);
                    Shader.SetGlobalVector("_VRChatPhotoCameraPos",position);
                    Shader.SetGlobalVector("_VRChatPhotoCameraRot",rotation);
                    Shader.SetGlobalTexture("_AudioTexture",audio);
                    if(cam){cam.ResetWorldToCameraMatrix();cam.ResetProjectionMatrix();cam.ResetCullingMatrix();}
                }
            }
        }
        sealed class Pass
        {
            internal SDQuality Quality;
            internal string Label,Reference;
            internal double[] A,A2;
            internal string Signature()
            {
                using var hash=SHA256.Create();
                var result=new StringBuilder();
                void Add<T>(T[] data) where T:struct
                {
                    if(data==null || data.Length==0)throw new InvalidOperationException("画像なし");
                    result.Append(Convert.ToBase64String(hash.ComputeHash(MemoryMarshal.AsBytes(data.AsSpan()).ToArray())));
                }
                foreach(var frame in Quality.Take(Label).Frames){Add(frame.Color);Add(frame.Depth);}
                if(SDQuality.SupportsHdr)
                    foreach(var frame in Quality.Take(Label+" HDR",true).Frames)
                    {
                        if(!SDPrecision.Same(frame.Linear,frame.Linear,frame.Depth,frame.Depth))
                            throw new InvalidOperationException("HDR 不正値");
                        Add(frame.Linear);Add(frame.Depth);
                    }
                return result.ToString();
            }
        }
        readonly List<Pass> passes=new List<Pass>();
        bool checkTiming;
        internal static SDScenarioSuite Capture(SDAutoPlan p,HiZProbe.Ref root,StringBuilder log)
        {
            var result=new SDScenarioSuite();
            var o=p.O;
            result.checkTiming=o.Timing || o.Evolving || o.RequireGain;
            var main=p.Views[0];
            var roots=p.Scene.GetRootGameObjects();
            void Add(string label,SDView[] views,Action<Camera,SDView,State> setup)
            {
                var qa=new SDQuality(views,o.Resolution);
                qa.Configure=(cam,v)=>{
                    var state=new State(cam);
                    try{setup(cam,v,state);return state;}
                    catch{state.Dispose();throw;}
                };
                var pass=new Pass{Label=label,Quality=qa};
                pass.Reference=pass.Signature();
                if(pass.Reference!=pass.Signature())throw new InvalidOperationException(label+" の基準画像が安定しません。");
                pass.A=qa.Benchmark(label+" A");pass.A2=qa.Benchmark(label+" A2");
                result.passes.Add(pass);
                log.AppendLine($"模擬検査   {label}   {views.Length} 組   {string.Join(", ",views.Select(v=>v.Label+" mask="+v.Mask))}");
            }
            if(o.CheckCameras)
            {
                void CameraPass(string name,SDView v,float aspect,float near,float far,int mode)
                {
                    Add(name,new[]{v},(cam,eye,state)=>{
                        cam.aspect=aspect;cam.nearClipPlane=near;cam.farClipPlane=far;
                        Shader.SetGlobalFloat("_VRChatCameraMode",mode);
                        Shader.SetGlobalInteger("_VRChatCameraMask",v.Mask);
                        if(mode==0)return;
                        Shader.SetGlobalVector("_VRChatPhotoCameraPos",v.Eye);
                        var r=v.Rotation;
                        Shader.SetGlobalVector("_VRChatPhotoCameraRot",new Vector4(r.x,r.y,r.z,r.w));
                    });
                }
                CameraPass("PhotoVR",new SDView(main.Eye,main.Rotation,"撮影",main.Mask,60),16f/9,.03f,5000,1);
                CameraPass("ZoomDesktop",new SDView(main.Eye,main.Rotation,"ズーム",main.Mask,22),16f/9,.03f,5000,2);
                int n=0;
                foreach(var c in roots.SelectMany(g=>g.GetComponentsInChildren<Camera>(true)).Where(c=>c.isActiveAndEnabled))
                {
                    if(c.cullingMask==0 || c.orthographic || c.usePhysicalProperties || n>=2)
                    {log.AppendLine("追加 Camera 投影は未検査   "+c.name);continue;}
                    CameraPass("Camera"+(++n),new SDView(c.transform.position,c.transform.rotation,c.name,c.cullingMask,c.fieldOfView),
                        c.aspect,c.nearClipPlane,c.farClipPlane,0);
                }
            }
            if(o.CheckMirrors)
            {
                int n=0;
                foreach(var b in roots.SelectMany(g=>g.GetComponentsInChildren<MonoBehaviour>(true)).Where(SDSceneAudit.IsMirror))
                {
                    using var so=new SerializedObject(b);
                    var layers=so.FindProperty("m_ReflectLayers")??so.FindProperty("ReflectLayers")??so.FindProperty("reflectLayers");
                    if(layers==null || n>=2 || !b.TryGetComponent<Renderer>(out var renderer))
                    {log.AppendLine("鏡の投影は未検査   "+b.name);continue;}
                    int mask=layers.intValue & ~(1<<4);
                    Vector3 center=renderer.bounds.center,normal=b.transform.forward;
                    if(b.TryGetComponent<MeshFilter>(out var filter) && filter.sharedMesh && filter.sharedMesh.isReadable)
                    {
                        var normals=filter.sharedMesh.normals;
                        if(normals.Length>0)normal=b.transform.worldToLocalMatrix.transpose.MultiplyVector(normals[0]).normalized;
                    }
                    if(normal.sqrMagnitude<.99f)throw new InvalidOperationException("鏡の法線が不正です。");
                    if(Vector3.Dot(main.Eye-center,normal)<0)normal=-normal;
                    var side=Vector3.Cross(Mathf.Abs(normal.y)>.95f?Vector3.forward:Vector3.up,normal).normalized;
                    float d=Mathf.Clamp(renderer.bounds.extents.magnitude,.6f,3f);
                    SDView At(Vector3 offset,string id)=>new SDView(center+offset,Quaternion.LookRotation(-offset,Vector3.Cross(normal,side)),id,mask);
                    var front=At(normal*d,"正面");var edge=At((normal+side)*d,"斜め");var rear=At(-normal*d,"裏");
                    int index=++n;
                    Add("Mirror"+index,new[]{front,edge},(cam,v,state)=>{
                        var r=Matrix4x4.identity;
                        for(int i=0;i<3;i++)
                        {
                            for(int j=0;j<3;j++)r[i,j]-=2*normal[i]*normal[j];
                            r[i,3]=2*normal[i]*Vector3.Dot(normal,center);
                        }
                        var m=cam.worldToCameraMatrix*r;
                        cam.transform.SetPositionAndRotation(r.MultiplyPoint(v.Eye),
                            Quaternion.LookRotation(r.MultiplyVector(v.Rotation*Vector3.forward),r.MultiplyVector(v.Rotation*Vector3.up)));
                        cam.worldToCameraMatrix=m;
                        Vector3 plane=m.MultiplyPoint(center+normal*.002f),axis=m.MultiplyVector(normal).normalized;
                        cam.projectionMatrix=cam.CalculateObliqueMatrix(new Vector4(axis.x,axis.y,axis.z,-Vector3.Dot(axis,plane)));
                        GL.invertCulling=!GL.invertCulling;
                        Shader.SetGlobalFloat("_VRChatMirrorMode",1);
                        Shader.SetGlobalVector("_VRChatMirrorCameraPos",r.MultiplyPoint(v.Label.StartsWith("正面",StringComparison.Ordinal)?front.Eye:edge.Eye));
                    });
                    Add("Behind"+index,new[]{new SDView(rear.Eye,rear.Rotation,"裏から直接",main.Mask)},(c,v,s)=>{});
                }
            }
            if(o.ReplayClip)
            {
                var clip=o.ReplayClip;
                var bindings=AnimationUtility.GetCurveBindings(clip);
                if(!EditorUtility.IsPersistent(clip) || clip.humanMotion || clip.length<=0 || bindings.Length==0 ||
                   AnimationUtility.GetObjectReferenceCurveBindings(clip).Length!=0 || AnimationUtility.GetAnimationEvents(clip).Length!=0 ||
                   bindings.Any(b=>b.type!=typeof(Transform) && b.type!=typeof(Light) &&
                       !(b.type==typeof(GameObject) && b.propertyName=="m_IsActive") &&
                       !(typeof(Renderer).IsAssignableFrom(b.type) && b.propertyName=="m_Enabled")))
                    throw new InvalidOperationException("再生には Transform・Light・表示状態のみを含む、イベントのない通常のクリップを指定してください。");
                foreach(float time in new[]{0f,.5f,1f})
                    Add("Clip"+(int)(time*100),new[]{main},(cam,v,state)=>state.Sample(root,clip,time));
            }
            if(o.AudioStart)Add("AudioA",new[]{main},(c,v,s)=>Shader.SetGlobalTexture("_AudioTexture",o.AudioStart));
            if(o.AudioEnd)Add("AudioB",new[]{main},(c,v,s)=>Shader.SetGlobalTexture("_AudioTexture",o.AudioEnd));
            return result;
        }
        internal bool Verify(StringBuilder log,out Dictionary<string,double> profiles)
        {
            profiles=new Dictionary<string,double>();
            foreach(var p in passes)
            {
                if(p.Reference!=p.Signature() || p.Reference!=p.Signature())
                {log.AppendLine("不採用   模擬検査で色・深度の差   "+p.Label);return false;}
                var score=SDTrialPolicy.Compare(p.A,p.A2,p.Quality.Benchmark(p.Label+" B"),p.Quality.Benchmark(p.Label+" B2"));
                log.AppendLine($"模擬検査   {p.Label}   色・深度一致   提出時間比 {score.Ratio:F3}   最大 {score.WorstRatio:F3}");
                if(!score.Valid || (checkTiming && score.Worse)){log.AppendLine("不採用   模擬検査で時間の悪化または無効値");return false;}
                if(!score.Uncertain)profiles[p.Label]=score.Ratio;
            }
            return true;
        }
    }
}
#endif
