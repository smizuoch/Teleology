#if UNITY_EDITOR && UNITY_6000_0_OR_NEWER
using System;
using System.Linq;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Teleology
{
    internal sealed class SDCoverage
    {
        const int Size=256;
        readonly Dictionary<MeshRenderer,int[]> counts=new Dictionary<MeshRenderer,int[]>();
        internal ulong Signature(MeshRenderer r,ulong fallback) =>
            counts.TryGetValue(r,out var samples)?SDVisibilityCore.Signature(samples,fallback):fallback;
        internal void Adjust(MeshRenderer r,double[] pixels,double weight)
        {
            if(!counts.TryGetValue(r,out var hit))return;
            for(int i=0;i<hit.Length && 2*i<pixels.Length;i++)
            {
                if(hit[i]<4)continue;
                double measured=weight*hit[i]*1080.0*1080/(Size*Size);
                pixels[2*i]=Math.Max(pixels[2*i]*.5,measured);
            }
        }

        internal static SDCoverage Sample(IEnumerable<MeshRenderer> candidates,IEnumerable<SDView> cameras,StringBuilder log)
        {
            var views=cameras.Take(8).ToArray();
            var meshes=candidates.Where(r=>r).Distinct().Take(32769).ToArray();
            if(views.Length==0 || meshes.Length<2)return null;
            if(meshes.Length>32768 || !SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RFloat) ||
               !SystemInfo.SupportsTextureFormat(TextureFormat.RFloat))
            {
                log.AppendLine("ID画像を省略。対象数または RFloat が範囲外のため通常の配置を比較します。");
                return null;
            }
            var previous=RenderTexture.active;
            var async=ShaderUtil.allowAsyncCompilation;
            Texture2D image=null;RenderTexture rt=null;Material mat=null;
            try
            {
                ShaderUtil.allowAsyncCompilation=false;
                var shader=AssetDatabase.LoadAssetAtPath<Shader>("Assets/Teleology/Editor/SDCoverage.shader");
                if(!shader || !shader.isSupported || ShaderUtil.ShaderHasError(shader))throw new InvalidOperationException("ID シェーダーを使用できません。");
                var result=new SDCoverage();
                var hits=new int[meshes.Length][];
                var geometry=new Mesh[meshes.Length];
                for(int i=0;i<meshes.Length;i++)
                {
                    var r=meshes[i];
                    geometry[i]=r.GetComponent<MeshFilter>().sharedMesh;
                    hits[i]=result.counts[r]=new int[views.Length];
                }
                mat=new Material(shader){hideFlags=HideFlags.HideAndDontSave};
                rt=RenderTexture.GetTemporary(Size,Size,24,RenderTextureFormat.RFloat,RenderTextureReadWrite.Linear,1);
                if(!rt || !rt.IsCreated() || rt.depth<16 || rt.format!=RenderTextureFormat.RFloat)
                    throw new InvalidOperationException("深度付きのIDバッファを確保できません。");
                image=new Texture2D(Size,Size,TextureFormat.RFloat,false,true){hideFlags=HideFlags.HideAndDontSave};
                var props=new MaterialPropertyBlock();
                using var cmd=new CommandBuffer{name="Teleology Coverage"};
                for(int v=0;v<views.Length;v++)
                {
                    if(EditorUtility.DisplayCancelableProgressBar("Teleology","配置候補のID画像を計測中",(float)v/views.Length))
                        throw new OperationCanceledException();
                    var view=views[v];var planes=view.Planes();
                    var matrix=GL.GetGPUProjectionMatrix(Matrix4x4.Perspective(view.Fov,1,.03f,5000),true)*
                        Matrix4x4.Scale(new Vector3(1,1,-1))*Matrix4x4.TRS(view.Eye,view.Rotation,Vector3.one).inverse;
                    cmd.Clear();
                    cmd.SetRenderTarget(rt);
                    cmd.ClearRenderTarget(true,true,Color.clear);
                    for(int i=0;i<meshes.Length;i++)
                    {
                        var r=meshes[i];
                        if((view.Mask&(1<<r.gameObject.layer))==0 || !GeometryUtility.TestPlanesAABB(planes,r.bounds))continue;
                        props.SetFloat("_SDCoverageId",i+1);
                        props.SetMatrix("_SDCoverageMVP",matrix*r.localToWorldMatrix);
                        cmd.DrawMesh(geometry[i],Matrix4x4.identity,mat,0,0,props);
                    }
                    Graphics.ExecuteCommandBuffer(cmd);
                    RenderTexture.active=rt;
                    var raw=image.GetRawTextureData<float>();
                    raw[0]=float.NaN;
                    image.ReadPixels(new Rect(0,0,Size,Size),0,0,false);
                    foreach(float f in image.GetRawTextureData<float>())
                    {
                        if(!(f>=0 && f<=meshes.Length && f==(int)f))throw new InvalidOperationException("ID 読み戻しが不正です。");
                        if(f>0)hits[(int)f-1][v]++;
                    }
                }
                int found=hits.Count(h=>h.Max()>=4);
                log.AppendLine($"ID画像 {Size}² × {views.Length} 視点  4画素以上 {found}/{meshes.Length} 件。配置候補の不透明物同士だけを計測。確認視点と実行時の可視判定には使用しません。");
                return found>0?result:null;
            }
            catch(OperationCanceledException){throw;}
            catch(Exception ex)
            {
                log.AppendLine("ID画像を見送り、通常の配置を比較します。"+ex.Message);
                return null;
            }
            finally
            {
                RenderTexture.active=previous;
                ShaderUtil.allowAsyncCompilation=async;
                if(image)UnityEngine.Object.DestroyImmediate(image);
                if(rt)RenderTexture.ReleaseTemporary(rt);
                if(mat)UnityEngine.Object.DestroyImmediate(mat);
                EditorUtility.ClearProgressBar();
            }
        }
    }
}
#endif
