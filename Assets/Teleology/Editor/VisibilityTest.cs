#if UNITY_EDITOR && UNITY_6000_0_OR_NEWER
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Object=UnityEngine.Object;

namespace Teleology
{
    internal static class VisibilityTest
    {
        [MenuItem("Tools/Teleology/Run GPU Test")]
        static void Run()
        {
            var cleanup=new List<Object>();
            var active=RenderTexture.active;
            bool async=ShaderUtil.allowAsyncCompilation;
            bool srgb=GL.sRGBWrite;
            string report;
            try
            {
                ShaderUtil.allowAsyncCompilation=false;
                GL.sRGBWrite=false;
                Material Make(string name)
                {
                    var shader=Shader.Find(name);
                    if(!shader || !shader.isSupported || ShaderUtil.ShaderHasError(shader))
                        throw new InvalidOperationException(name+" を確認してください。");
                    var m=new Material(shader);cleanup.Add(m);
                    m.SetFloat("_SDGroups",3);m.SetFloat("_SDWalls",1);
                    m.SetVector("_SDEye",new Vector4(0,0,0,.85f));
                    m.SetVector("_SDForward",new Vector4(0,0,1,100));
                    m.SetFloat("_SDNonce",1);return m;
                }
                RenderTexture Target(int w,int h,RenderTextureFormat format)
                {
                    var t=new RenderTexture(w,h,0,format,RenderTextureReadWrite.Linear)
                        {filterMode=FilterMode.Point,antiAliasing=1,wrapMode=TextureWrapMode.Clamp,useMipMap=false};
                    cleanup.Add(t);
                    if(!t.Create()) throw new InvalidOperationException("RenderTexture を作成できません。");
                    return t;
                }
                var boxes=new Texture2D(10,1,TextureFormat.RGBAFloat,false,true){filterMode=FilterMode.Point};
                cleanup.Add(boxes);
                Vector4 half=new Vector4(.3f,.3f,.3f,0);
                var rows=new[]{new Vector4(0,0,9,0),half,new Vector4(0,0,2,0),half,
                    new Vector4(10,0,9,0),half,new Vector4(0,0,4,0),new Vector4(1,0,0,4),
                    new Vector4(0,1,0,4),Vector4.zero};
                var live=Make("Teleology/Live Depth");
                var eval=Make("Teleology/Layer Visibility");
                var result=Target(3,1,RenderTextureFormat.ARGB32);
                var px=new Texture2D(3,1,TextureFormat.RGBA32,false,true);cleanup.Add(px);
                void Verify(bool nonce,bool reject,bool stale=false)
                {
                    Graphics.Blit(boxes,result,eval,0);
                    RenderTexture.active=result;
                    px.ReadPixels(new Rect(0,0,3,1),0,0);px.Apply(false,false);
                    var colors=px.GetPixels32();
                    for(int i=0;i<3;i++)
                    {
                        var p=colors[i];
                        if(stale)
                        {
                            if(p.g!=0 || p.a!=0) throw new InvalidOperationException("古い深度結果が受理されました。");
                            continue;
                        }
                        if(p.g<240 || p.a<240 || (nonce ? p.b<240 : p.b>15) ||
                           ((reject && i==0) ? p.r<240 : p.r>15))
                            throw new InvalidOperationException($"判定出力の差分   {i} / {p}");
                    }
                }
                var probe=new Texture2D(1,1,TextureFormat.RGBAFloat,false,true);
                cleanup.Add(probe);
                var levels=new RenderTexture[4];
                for(int i=0;i<4;i++)
                {
                    int n=64>>i;
                    levels[i]=Target(n,n,RenderTextureFormat.ARGBFloat);
                    eval.SetTexture("_SDL"+i,levels[i]);
                }
                void Wall(float normal,float thickness,bool hidden)
                {
                    rows[9]=new Vector4(0,0,normal,thickness);
                    boxes.SetPixelData(rows,0);
                    boxes.Apply(false,false);
                    eval.DisableKeyword("SD_LIVE");
                    Verify(true,hidden);
                    Texture input=boxes;
                    for(int i=0;i<4;i++)
                    {
                        var t=levels[i];
                        Graphics.Blit(input,t,live,i==0?0:1);
                        RenderTexture.active=t;
                        probe.ReadPixels(new Rect(t.width/2,t.height/2,1,1),0,0);probe.Apply(false,false);
                        var d=probe.GetPixel(0,0);
                        if(!(d.a>.99f && d.b>.99f && (hidden ? d.r>0 && d.r<4 && d.g>4 : d.r==0 && d.g==0)))
                            throw new InvalidOperationException($"深度レベル {i} の出力を確認してください。 {d}");
                        input=t;
                    }
                    eval.EnableKeyword("SD_LIVE");
                    Verify(true,hidden);
                }
                Wall(-1,0,true);
                Wall(1,0,false);
                Wall(1,3.09f,false);
                Wall(1,.05f,true);
                eval.SetFloat("_SDNonce",0);
                eval.SetVector("_SDForward",new Vector4(0,0,-1,100));
                Verify(false,false,true);
                eval.DisableKeyword("SD_LIVE");
                Verify(false,false);
                report="PASS   4 段の深度、片面壁の表裏、厚い壁の近接、視点反転、古い判定の棄却を確認しました。Udon 連携と実機での速度は別途確認してください。";
            }
            catch(Exception e) {report="要確認   "+e.Message;Debug.LogException(e);}
            finally
            {
                RenderTexture.active=active;GL.sRGBWrite=srgb;ShaderUtil.allowAsyncCompilation=async;
                foreach(var item in cleanup) if(item) Object.DestroyImmediate(item);
            }
            Debug.Log(report);
            EditorUtility.DisplayDialog("Teleology  /  GPU",report,"OK");
        }
    }
}
#endif
