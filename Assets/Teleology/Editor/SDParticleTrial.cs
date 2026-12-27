#if UNITY_EDITOR && UNITY_6000_0_OR_NEWER
using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace Teleology
{
    internal static class SDParticleTrial
    {
        internal static bool Present(Scene scene,GameObject root,Material exclude)
        {
            if(!SystemInfo.supportsGeometryShaders || !SDQuality.SupportsHdr)return false;
            try{return ParticleVolumes.Scan(scene,root,null,false,true,exclude).Count>0;}
            catch(Exception e) when(!(e is OperationCanceledException || e is OutOfMemoryException))
            {
                Debug.LogWarning("Teleology GPV 検査保留   "+e.Message);
                return false;
            }
        }

        static string Capture(SDQuality qa,string label)
        {
            var output=new StringBuilder();
            using(var hash=SHA256.Create())
            {
                void Add<T>(T[] data) where T:struct
                {
                    var bytes=MemoryMarshal.AsBytes(data.AsSpan()).ToArray();
                    output.Append(Convert.ToBase64String(hash.ComputeHash(bytes)));
                }
                foreach(bool hdr in new[]{false,true})
                {
                    var sample=qa.Take("GPV "+label,hdr);
                    if(hdr ? !SDQuality.SameHdr(sample,sample) : !qa.Compare(sample,sample,0,false).Passed)
                        throw new InvalidOperationException("GPV 検査画像に不正な値があります。");
                    foreach(var frame in sample.Frames)
                    {
                        if(hdr)Add(frame.Linear);
                        else Add(frame.Color);
                        Add(frame.Depth);
                    }
                }
            }
            return output.ToString();
        }

        static string[] Probe(MeshRenderer[] rows,int resolution)
        {
            var initial=new MaterialPropertyBlock[rows.Length];
            var images=new string[rows.Length];
            int initialized=0;
            try
            {
                for(int i=0;i<rows.Length;i++)
                {
                    var r=rows[i];
                    initial[i]=new MaterialPropertyBlock();
                    r.GetPropertyBlock(initial[i]);
                    var frozen=new MaterialPropertyBlock();
                    r.GetPropertyBlock(frozen);
                    frozen.SetFloat("_Frequency",0);
                    r.SetPropertyBlock(frozen);
                    initialized++;
                }
                for(int i=0;i<rows.Length;i++)
                {
                    var r=rows[i];
                    var view=new SDView(r.transform.position,Quaternion.identity,r.name);
                    var qa=new SDQuality(new[]{view},resolution);
                    var current=new MaterialPropertyBlock();
                    r.GetPropertyBlock(current);
                    var mask=new MaterialPropertyBlock();
                    mask.SetFloat("_Frequency",0);
                    var matrices=new Matrix4x4[128];
                    var distance=r.sharedMaterial.GetFloat("_DrawDistance");
                    matrices[0]=Matrix4x4.TRS(view.Eye,Quaternion.identity,Vector3.one*(8*distance+1)).inverse;
                    mask.SetMatrixArray("_invWorldMatrix",matrices);
                    mask.SetInteger("_volumesCount",1);
                    string baseline=Capture(qa,"元のマスク");
                    mask.SetInteger("_volumesIncludersCount",1);
                    r.SetPropertyBlock(mask);
                    string shown=Capture(qa,"包含に更新");
                    mask.SetInteger("_volumesIncludersCount",0);
                    r.SetPropertyBlock(mask);
                    string hidden=Capture(qa,"除外に更新");
                    if(shown==hidden)throw new InvalidOperationException("粒子の表示差なし   "+r.name);
                    r.SetPropertyBlock(current);
                    if(baseline!=Capture(qa,"マスクを復元"))throw new InvalidOperationException("画面の変動を検出   "+r.name);
                    images[i]=baseline+shown+hidden;
                }
                return images;
            }
            finally
            {
                for(int i=0;i<initialized;i++)if(rows[i])rows[i].SetPropertyBlock(initial[i].isEmpty ? null : initial[i]);
            }
        }

        internal static bool Run(Scene scene,GameObject root,Material exclude,bool stable,int resolution,
            string folder,string path,string accepted,StringBuilder log,out string result)
        {
            result=null;
            if(!SystemInfo.supportsGeometryShaders || !SDQuality.SupportsHdr)return false;
            var plan=ParticleVolumes.Scan(scene,root,null,stable,true,exclude);
            log.AppendLine(plan.Summary);
            if(plan.Count==0)return false;
            var rows=plan.Renderers.ToArray();
            var refs=rows.Select(r=>new HiZProbe.Ref(r.gameObject,scene)).ToArray();
            var sizes=rows.Select(r=>r.GetComponent<MeshFilter>().sharedMesh.vertexCount/4).ToArray();
            var original=Probe(rows,resolution);
            var qa=new SDQuality(rows.Select(r=>r.transform.position).Distinct().Take(6)
                .Select(v=>new SDView(v,Quaternion.identity,"GPV")),resolution);
            var a=qa.Benchmark("GPV 提出時間 A");
            var a2=qa.Benchmark("GPV 提出時間 A2");
            plan.Apply(folder);
            scene=DrawWindow.SaveCopy(scene,path,accepted);
            var saved=refs.Select(x=>x.Resolve(scene).GetComponent<MeshRenderer>()).ToArray();
            for(int i=0;i<saved.Length;i++)
            {
                var mesh=saved[i].GetComponent<MeshFilter>().sharedMesh;
                if(!mesh || mesh.GetTopology(0)!=MeshTopology.Points || mesh.vertexCount!=sizes[i] ||
                    mesh.HasVertexAttribute(VertexAttribute.Color)!=stable ||
                    saved[i].sharedMaterial.IsKeywordEnabled("SD_PARTICLE_IDS")!=stable)
                    throw new InvalidOperationException("粒子データの再読込に失敗しました。");
            }
            var output=Probe(saved,resolution);
            if(!original.SequenceEqual(output))
            {
                result="GPV の原版・変換後で表示差あり。元の描画を維持";
                return false;
            }
            var b=qa.Benchmark("GPV 提出時間 B");
            var b2=qa.Benchmark("GPV 提出時間 B2");
            var score=SDTrialPolicy.Compare(a,a2,b,b2);
            log.AppendLine($"GPV 提出時間中央値 A / A2 / B / B2（ms）   {SDTrialPolicy.Median(a):F3} / {SDTrialPolicy.Median(a2):F3} / {SDTrialPolicy.Median(b):F3} / {SDTrialPolicy.Median(b2):F3}");
            if(!score.Valid || score.Worse)
            {
                result="GPV 速度条件を満たさないため保留";
                return false;
            }
            result=$"GPV {saved.Length} 件   保存後の色・HDR・深度一致（周波数 0 の比較、包含→除外→復元、明示 ID {stable}）";
            return true;
        }
    }
}
#endif
