#if UNITY_EDITOR && UNITY_6000_0_OR_NEWER
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;

namespace Teleology
{
    internal sealed class SDFinalChecks
    {
        sealed class Probe
        {
            internal SDQuality Camera;
            internal SDQuality.Set Color,Hdr;
            internal string Name;
        }
        readonly List<Probe> probes=new List<Probe>();
        internal int Pairs=>probes.Count;
        SDFinalChecks(){}

        static IEnumerable<SDView> Centers(SDQuality survey,SDView? overview)
        {
            var eyes=survey.Views;
            if(eyes.Count==0 || eyes.Count%2!=0)
                throw new InvalidOperationException("左右の基準視点が揃っていません。");
            SDView Center(int i)
            {
                var l=eyes[i];var r=eyes[i+1];
                var name=l.Label.EndsWith(" L",StringComparison.Ordinal)?l.Label.Substring(0,l.Label.Length-2):l.Label;
                return new SDView((l.Eye+r.Eye)*.5f,l.Rotation,name,l.Mask,l.Fov);
            }
            yield return Center(0);
            yield return overview??Center(eyes.Count-2);
            for(int i=2;i<eyes.Count;i+=2)
                if(eyes[i].Label.StartsWith("結合確認 ",StringComparison.Ordinal))yield return Center(i);
            yield return Center(eyes.Count/4*2);
        }

        static bool DistinctPair(SDQuality qa,List<SDView> prior)
        {
            float separation=(qa.Views[0].Eye-qa.Views[1].Eye).sqrMagnitude;
            if(!(separation>=.060f*.060f && separation<=.068f*.068f))return false;
            foreach(var eye in qa.Views)
                foreach(var v in prior)
                    if((eye.Eye-v.Eye).sqrMagnitude<.0001f)return false;
            return true;
        }

        static bool HasDetail(Probe p,int eye)
        {
            var l=p.Color.Frames[eye];var h=p.Hdr.Frames[eye];
            for(int i=1;i<l.Color.Length;i++)
            {
                var a=l.Color[0];var b=l.Color[i];
                if(a.r!=b.r || a.g!=b.g || a.b!=b.b || a.a!=b.a ||
                    l.Depth[0]!=l.Depth[i] || h.Depth[0]!=h.Depth[i])return true;
                for(int k=0;k<4;k++)
                {
                    ushort x=h.Linear[k],y=h.Linear[4*i+k];
                    if(x!=y && ((x|y)&0x7fff)!=0)return true;
                }
            }
            return false;
        }

        internal static SDFinalChecks Capture(SDQuality survey,int resolution,SDView? overview=null)
        {
            if(!SDQuality.SupportsHdr)
                throw new InvalidOperationException("最終検査に必要な線形 RGBAHalf を使用できません。元のシーンを維持します。");
            var result=new SDFinalChecks();
            var prior=new List<SDView>(survey.Views);
            var offsets=new[]{new Vector3(.117f,.063f,.021f),new Vector3(-.183f,.091f,-.039f),new Vector3(.059f,-.081f,.033f)};
            var turns=new[]{Quaternion.Euler(2,-7,0),Quaternion.Euler(-3,6,0),Quaternion.Euler(-4,-5,0)};
            foreach(var center in Centers(survey,overview))
            {
                if(center.Mask==0)continue;
                int i=result.Pairs;
                var view=new SDView(center.Eye+center.Rotation*offsets[i],center.Rotation*turns[i],
                    "予備 "+(i+1)+" "+center.Label,center.Mask,center.Fov);
                var camera=new SDQuality(new[]{view},resolution);
                if(!DistinctPair(camera,prior))continue;
                prior.AddRange(camera.Views);
                var p=new Probe{Camera=camera,Name=view.Label};
                p.Color=camera.Take("予備視点の基準");
                if(!camera.Compare(p.Color,camera.Take("予備視点の安定性"),0,false).Passed)
                    throw new InvalidOperationException(view.Label+" の色・深度が安定しません。");
                p.Hdr=camera.Take("予備視点の HDR 基準",true);
                if(!SDQuality.SameHdr(p.Hdr,camera.Take("予備視点の HDR 安定性",true)))
                    throw new InvalidOperationException(view.Label+" の HDR・深度が安定しないか、非有限値があります。");
                result.probes.Add(p);
                if(result.Pairs==3)break;
            }
            if(result.Pairs<2 || !result.probes.Any(p=>HasDetail(p,0) && HasDetail(p,1)))
                throw new InvalidOperationException("予備視点の左右で十分な描画を確認できません。元のシーンを維持します。");
            return result;
        }

        internal bool Verify(StringBuilder log)
        {
            foreach(var p in probes)
            {
                for(int pass=1;pass<=2;pass++)
                {
                    var check=p.Camera.Compare(p.Color,p.Camera.Take("最終予備検査 "+pass),0,false);
                    if(!check.Passed)
                    {
                        log.AppendLine($"不採用   {p.Name}   {pass} 回目   {check}");
                        return false;
                    }
                    if(!SDQuality.SameHdr(p.Hdr,p.Camera.Take("最終予備 HDR 検査 "+pass,true)))
                    {
                        log.AppendLine($"不採用   {p.Name}   {pass} 回目   HDR または深度の差・非有限値");
                        return false;
                    }
                }
                log.AppendLine($"予備視点   {p.Name}   左右の色・HDR・深度が 2 回とも基準と一致");
            }
            return Pairs>=2;
        }
    }
}
#endif
