#if UNITY_EDITOR && UNITY_6000_0_OR_NEWER
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using UnityEditor;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;
using Watch=System.Diagnostics.Stopwatch;

namespace Teleology
{
    internal readonly struct SDView
    {
        internal readonly Vector3 Eye;
        internal readonly Quaternion Rotation;
        internal readonly int Mask;
        internal readonly float Fov;
        internal readonly string Label;
        internal SDView(Vector3 eye,Quaternion rotation,string label,int mask=-1,float fov=72)
        {Eye=eye;Rotation=rotation;Mask=mask;Fov=fov;Label=label;}
        internal SDView Offset(float shift) => new SDView(Eye+Rotation*Vector3.right*shift,Rotation,Label+(shift<0?" L":" R"),Mask,Fov);
        internal static SDView Look(Bounds b,Vector3 direction,string label,float distance=0)
        {
            Vector3 eye=b.center+direction.normalized*Mathf.Max(.18f,distance>0?distance:b.extents.magnitude*2.25f);
            return new SDView(eye,Quaternion.LookRotation(b.center-eye,Vector3.up),label);
        }
        internal Plane[] Planes()
        {
            var v=Matrix4x4.Scale(new Vector3(1,1,-1))*Matrix4x4.TRS(Eye,Rotation,Vector3.one).inverse;
            return GeometryUtility.CalculateFrustumPlanes(Matrix4x4.Perspective(Fov,1,.03f,5000)*v);
        }
    }
    internal sealed class SDQuality
    {
        internal sealed class Frame
        {
            internal Color32[] Color;
            internal ushort[] Linear;
            internal float[] Depth;
            internal double Ms;
        }
        internal sealed class Set
        {
            internal Frame[] Frames;
            internal double Median => SDTrialPolicy.Median(Frames.Select(f=>f.Ms).ToArray());
            internal Set Pair(int index)=>new Set{Frames=new[]{Frames[2*index],Frames[2*index+1]}};
        }
        internal sealed class Check
        {
            internal bool Passed=true;
            internal string Worst;
            internal int Max,Edges,Changed;
            internal double Mean;
            internal int Index;
            public override string ToString() => (Passed?"PASS":"REJECT")+"   最大色差 "+Max+
                "/255   平均最大差 "+Mean.ToString("F5")+"   2 段階超 "+Changed+" px   深度差 "+Edges+" px   "+Worst;
        }
        internal readonly List<SDView> Views;
        internal Func<Camera,SDView,IDisposable> Configure;
        readonly int size;
        internal SDQuality(IEnumerable<SDView> views,int resolution)
        {
            if(resolution<=0 || resolution>4096 || resolution>SystemInfo.maxTextureSize)
                throw new InvalidOperationException("検査解像度が使用できません。");
            Views=views.SelectMany(v=>new[]{v.Offset(-.032f),v.Offset(.032f)}).ToList();
            size=resolution;
            if(Views.Count==0) throw new InvalidOperationException("検査視点がありません。");
            foreach(var view in Views)
                if(!float.IsFinite(view.Eye.sqrMagnitude) || !float.IsFinite(view.Fov) || view.Fov<=0 || view.Fov>=180 ||
                    !(Math.Abs(Quaternion.Dot(view.Rotation,view.Rotation)-1)<.001f))
                    throw new InvalidOperationException("検査カメラの位置・回転・画角が不正です。");
        }
        static void Read(RenderTexture rt,Texture2D tex)
        {
            RenderTexture.active=rt;
            var area=new Rect(0,0,rt.width,rt.height);
            if(tex.format==TextureFormat.RGBA32)
            {
                const uint marker=0x45c8ab39;
                var bytes=tex.GetRawTextureData<uint>();
                bytes[0]=bytes[bytes.Length-1]=marker;
                tex.ReadPixels(area,0,0,false);
                bytes=tex.GetRawTextureData<uint>();
                bool first=bytes[0]==marker,last=bytes[bytes.Length-1]==marker;
                if(!first && !last)return;
                bytes[0]=bytes[bytes.Length-1]=~marker;
                tex.ReadPixels(area,0,0,false);
                bytes=tex.GetRawTextureData<uint>();
                if((first && bytes[0]==~marker) || (last && bytes[bytes.Length-1]==~marker))
                    throw new InvalidOperationException("カラー画像を読み戻せません。");
                return;
            }
            // A silent failure must not reuse an earlier eye's floating-point
            // samples. These sentinels are invalid for both comparison paths.
            if(tex.format==TextureFormat.RFloat)
            {
                var pixels=tex.GetRawTextureData<float>();
                pixels[0]=pixels[pixels.Length-1]=float.NaN;
            }
            else if(tex.format==TextureFormat.RGBAHalf)
            {
                var pixels=tex.GetRawTextureData<ushort>();
                pixels[0]=pixels[pixels.Length-1]=0x7e00;
            }
            tex.ReadPixels(area,0,0,false);
        }
        internal static bool SupportsHdr=>SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBHalf)
            && SystemInfo.SupportsTextureFormat(TextureFormat.RGBAHalf);
        internal static bool SameHdr(Set a,Set b)
        {
            if(a?.Frames==null || b?.Frames==null || a.Frames.Length!=b.Frames.Length || a.Frames.Length==0)return false;
            for(int i=0;i<a.Frames.Length;i++)
            {
                var x=a.Frames[i];var y=b.Frames[i];
                if(x==null || y==null || !SDPrecision.Same(x.Linear,y.Linear,x.Depth,y.Depth))return false;
            }
            return true;
        }
        internal Set Take(string label,bool hdr=false)
        {
            var shader=AssetDatabase.LoadAssetAtPath<Shader>("Assets/Teleology/Editor/SDDepth.shader");
            if(!shader || !shader.isSupported || ShaderUtil.ShaderHasError(shader) ||
               !SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RFloat) || !SystemInfo.SupportsTextureFormat(TextureFormat.RFloat))
                throw new InvalidOperationException("検証シェーダーまたは RFloat が未対応です。元の状態を維持します。");
            if(hdr && !SupportsHdr)throw new InvalidOperationException("線形 HDR の検査形式を使用できません。");
            var old=RenderTexture.active;bool async=ShaderUtil.allowAsyncCompilation;
            GameObject go=null;Camera cam=null;Material mat=null;
            RenderTexture image=null,depth=null;Texture2D rgb=null,z=null;
            CommandBuffer cmd=null;bool attached=false;
            try
            {
                ShaderUtil.allowAsyncCompilation=false;
                go=new GameObject("Teleology A-B"){hideFlags=HideFlags.HideAndDontSave};
                cam=go.AddComponent<Camera>();cam.enabled=false;
                mat=new Material(shader){hideFlags=HideFlags.HideAndDontSave};
                rgb=new Texture2D(size,size,hdr?TextureFormat.RGBAHalf:TextureFormat.RGBA32,false,hdr || QualitySettings.activeColorSpace==ColorSpace.Gamma);
                z=new Texture2D(size,size,TextureFormat.RFloat,false,true);
                image=RenderTexture.GetTemporary(new RenderTextureDescriptor(size,size,rgb.graphicsFormat,24));
                depth=RenderTexture.GetTemporary(new RenderTextureDescriptor(size,size,z.graphicsFormat,0));
                if(!image || !depth || !rgb || !z || depth.format!=RenderTextureFormat.RFloat || z.format!=TextureFormat.RFloat ||
                    image.width!=size || image.height!=size || depth.width!=size || depth.height!=size ||
                    image.graphicsFormat!=rgb.graphicsFormat || depth.graphicsFormat!=z.graphicsFormat ||
                    !SystemInfo.IsFormatSupported(image.graphicsFormat,GraphicsFormatUsage.ReadPixels) ||
                    !SystemInfo.IsFormatSupported(depth.graphicsFormat,GraphicsFormatUsage.ReadPixels) ||
                    (hdr && (image.format!=RenderTextureFormat.ARGBHalf || rgb.format!=TextureFormat.RGBAHalf || image.sRGB)) ||
                    (!hdr && (image.format!=RenderTextureFormat.ARGB32 || rgb.format!=TextureFormat.RGBA32)))
                    throw new InvalidOperationException("色または深度の検査形式が要求と一致しません。");
                cmd=new CommandBuffer{name="Teleology validation"};
                var set=new Set{Frames=new Frame[Views.Count]};
                cam.stereoTargetEye=StereoTargetEyeMask.None;
                cam.clearFlags=CameraClearFlags.Skybox;cam.backgroundColor=new Color(.023f,.038f,.067f,1);
                cam.nearClipPlane=.03f;cam.farClipPlane=5000;cam.aspect=1;
                cam.depthTextureMode=DepthTextureMode.Depth;
                cam.renderingPath=RenderingPath.Forward;cam.allowHDR=hdr;cam.allowMSAA=false;
                cam.useOcclusionCulling=false;cam.targetTexture=image;
                cmd.Blit(BuiltinRenderTextureType.None,new RenderTargetIdentifier(depth),mat,0);
                cmd.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
                cam.AddCommandBuffer(CameraEvent.AfterForwardAlpha,cmd);attached=true;
                for(int i=0;i<Views.Count;i++)
                {
                    var view=Views[i];
                    if(EditorUtility.DisplayCancelableProgressBar("Teleology 0.13   "+label,view.Label+"    "+(i+1)+" / "+Views.Count,(float)i/Views.Count))
                        throw new OperationCanceledException();
                    cam.transform.SetPositionAndRotation(view.Eye,view.Rotation);
                    cam.fieldOfView=view.Fov;cam.cullingMask=view.Mask;
                    using var context=Configure?.Invoke(cam,view);
                    if(i==0) {cam.Render();Read(image,rgb);}
                    RenderTexture.active=depth; GL.Clear(false,true,new Color(-1,0,0,0));
                    RenderTexture.active=old;
                    var t=Watch.StartNew();
                    cam.Render(); Read(image,rgb);Read(depth,z);t.Stop();
                    var f=new Frame{Color=hdr?null:rgb.GetPixels32(),Linear=hdr?rgb.GetRawTextureData<ushort>().ToArray():null,
                        Depth=z.GetRawTextureData<float>().ToArray(),Ms=t.Elapsed.TotalMilliseconds};
                    if((hdr?f.Linear.Length!=4*size*size:f.Color.Length!=size*size) || !image.IsCreated() || !depth.IsCreated())
                        throw new InvalidOperationException("検査画像を取得できません。");
                    if(f.Depth.Length!=size*size || !ValidDepth(f.Depth))
                        throw new InvalidOperationException("深度を検証できません。");
                    set.Frames[i]=f;
                }
                return set;
            }
            finally
            {
                RenderTexture.active=old;ShaderUtil.allowAsyncCompilation=async;
                if(cam && attached)cam.RemoveCommandBuffer(CameraEvent.AfterForwardAlpha,cmd);
                cmd?.Release();
                if(cam)cam.targetTexture=null;
                if(go)Object.DestroyImmediate(go);
                if(rgb)Object.DestroyImmediate(rgb);
                if(z)Object.DestroyImmediate(z);
                if(mat)Object.DestroyImmediate(mat);
                if(image)RenderTexture.ReleaseTemporary(image);
                if(depth)RenderTexture.ReleaseTemporary(depth);
            }
        }
        internal double[] Benchmark(string label)
        {
            var ms=new double[Views.Count];
            var samples=new double[5];
            var old=RenderTexture.active;
            bool async=ShaderUtil.allowAsyncCompilation;
            GameObject go=null;
            RenderTexture target=null;
            Camera cam=null;
            try
            {
                ShaderUtil.allowAsyncCompilation=false;
                go=new GameObject("Teleology timing"){hideFlags=HideFlags.HideAndDontSave};
                cam=go.AddComponent<Camera>();cam.enabled=false;
                target=RenderTexture.GetTemporary(size,size,24,RenderTextureFormat.ARGB32);
                cam.targetTexture=target;cam.stereoTargetEye=StereoTargetEyeMask.None;
                cam.clearFlags=CameraClearFlags.Skybox;cam.renderingPath=RenderingPath.Forward;
                cam.nearClipPlane=.03f;cam.farClipPlane=5000;cam.aspect=1;
                cam.allowHDR=false;cam.allowMSAA=false;cam.useOcclusionCulling=false;
                for(int i=0;i<Views.Count;i++)
                {
                    var v=Views[i];
                    if(EditorUtility.DisplayCancelableProgressBar("Teleology 0.13   "+label,v.Label,(float)i/Views.Count))
                        throw new OperationCanceledException();
                    cam.transform.SetPositionAndRotation(v.Eye,v.Rotation);
                    cam.fieldOfView=v.Fov;cam.cullingMask=v.Mask;
                    using var context=Configure?.Invoke(cam,v);
                    cam.Render();
                    for(int j=0;j<samples.Length;j++)
                    {
                        long begin=Watch.GetTimestamp();
                        cam.Render();
                        samples[j]=(Watch.GetTimestamp()-begin)*(1000.0/Watch.Frequency);
                    }
                    ms[i]=SDTrialPolicy.Median(samples);
                    if(!target.IsCreated() || !(ms[i]>0) || !double.IsFinite(ms[i]))
                        throw new InvalidOperationException("描画時間を取得できません。");
                }
                return ms;
            }
            finally
            {
                RenderTexture.active=old;ShaderUtil.allowAsyncCompilation=async;
                if(cam)cam.targetTexture=null;
                if(go)Object.DestroyImmediate(go);
                if(target)RenderTexture.ReleaseTemporary(target);
            }
        }
        static bool ValidDepth(float[] depth)
        {
            foreach(float sample in depth)if(!(sample>=0 && sample<=1))return false;
            return true;
        }
        static int Delta(Color32 a,Color32 b) => Math.Max(Math.Max(Math.Abs(a.r-b.r),Math.Abs(a.g-b.g)),
            Math.Max(Math.Abs(a.b-b.b),Math.Abs(a.a-b.a)));
        internal Check Compare(Set a,Set b,int profile,bool approximate)
        {
            var check=new Check();double maxScore=-1;
            if(a?.Frames?.Length!=Views.Count || b?.Frames?.Length!=Views.Count || Views.Count==0)
                throw new InvalidOperationException("比較する検査視点が一致しません。");
            for(int v=0;v<Views.Count;v++)
            {
                var x=a.Frames[v];var y=b.Frames[v];int max=0,n=0,edges=0;
                if(x?.Color?.Length!=size*size || y?.Color?.Length!=size*size ||
                    x.Depth?.Length!=size*size || y.Depth?.Length!=size*size)
                    throw new InvalidOperationException("色・深度の検査画像が不足しています。");
                var left=MemoryMarshal.Cast<Color32,uint>(x.Color.AsSpan());
                var right=MemoryMarshal.Cast<Color32,uint>(y.Color.AsSpan());
                var z=x.Depth;var w=y.Depth;
                float tolerance=approximate && profile>0 ? 2e-5f : 0;
                long sum=0;
                for(int i=0;i<z.Length;i++)
                {
                    if(left[i]!=right[i])
                    {
                        int d=Delta(x.Color[i],y.Color[i]);
                        if(d>max)max=d;
                        if(d>2)n++;
                        sum+=d;
                    }
                    float aDepth=z[i],bDepth=w[i];
                    if(!(aDepth>=0 && aDepth<=1 && bDepth>=0 && bDepth<=1))
                        throw new InvalidOperationException("深度が不正です。");
                    if(Math.Abs(aDepth-bDepth)>tolerance)edges++;
                }
                double mean=(double)sum/x.Color.Length;
                bool ok=SDAutoSearch.Allow(profile,approximate,max,n,x.Color.Length,edges,mean);
                double score=mean+max/255.0+edges+(ok?0:1e7);
                if(score>maxScore)
                {
                    maxScore=score;check.Index=v;check.Worst=Views[v].Label;check.Changed=n;
                    check.Mean=mean;check.Edges=edges;
                }
                check.Max=Math.Max(check.Max,max);check.Passed&=ok;
            }
            return check;
        }
        internal void Proof(string folder,Set a,Set b,Check check)
        {
            var tex=new Texture2D(size,size,TextureFormat.RGBA32,false);
            try
            {
                void Write(string key,Color32[] pixels)
                {
                    tex.SetPixels32(pixels);tex.Apply();
                    string name=folder+"/"+key+".png";File.WriteAllBytes(name,tex.EncodeToPNG());AssetDatabase.ImportAsset(name);
                }
                int i=check.Index;
                var x=a.Frames[i];var y=b.Frames[i];var diff=new Color32[size*size];
                for(int j=0;j<diff.Length;j++)
                {
                    byte k=(byte)Math.Min(255,8*Delta(x.Color[j],y.Color[j]));
                    diff[j]=new Color32(k,(byte)(k/2),x.Depth[j]!=y.Depth[j]?(byte)200:(byte)0,255);
                }
                Write("Before",x.Color);Write("After",y.Color);Write("Difference",diff);
                Write("OtherEyeBefore",a.Frames[i^1].Color);Write("OtherEyeAfter",b.Frames[i^1].Color);
            }
            finally{Object.DestroyImmediate(tex);}
        }
    }
}
#endif
