#if UNITY_EDITOR && UNITY_6000_0_OR_NEWER
using System;
using System.Linq;
using UnityEngine;

namespace Teleology
{
    internal enum Motion { Fixed, Group, Individual }

    internal sealed class WallData
    {
        internal int Layer;
        internal WallData[] Pool;
        internal Vector4 U => u;
        internal Vector4 V => v;
        internal Vector3 Center => center;
        internal Vector4 Normal => new Vector4(normal.x,normal.y,normal.z,thickness);
        float thickness;
        Vector4 u,v;
        Vector3 center,normal;
        internal SDOccMath.Panel? Face;
        internal float Area=>u.w*v.w;
        internal static WallData Surface(SDOccMath.Panel p,int layer)
        {
            Vector4 tangent=SDOccPanels.F(p.U),bitangent=SDOccPanels.F(p.T);
            tangent.w=(float)p.HalfU; bitangent.w=(float)p.HalfV;
            return new WallData{Layer=layer,Face=p,center=SDOccPanels.F(p.Center),normal=SDOccPanels.F(p.N),u=tangent,v=bitangent};
        }
        internal static WallData Discover(GameObject target)
        {
            var hits=SDOccPanels.All(target.scene,SDOccPanels.Lods(target.scene),target)
                .Where(p=>p.Layer==0).OrderByDescending(p=>p.Area).Take(1024).ToArray();
            if(hits.Length==0) throw new InvalidOperationException("対象の外に、Default Layer で Occluder Static の固定不透明面がありません。");
            return new WallData{Layer=0,Pool=hits};
        }
        internal static void CheckTarget(MeshRenderer r,GameObject target)
        {
            if(!r || !target || !target.scene.IsValid() || !target.scene.isLoaded ||
               r.gameObject.scene!=target.scene || r.transform.IsChildOf(target.transform) ||
               target.transform.IsChildOf(r.transform))
                throw new InvalidOperationException("対象の階層外にある同じシーンの壁を 1 枚選択してください。");
        }
        internal static WallData From(MeshRenderer r,GameObject target)
        {
            CheckTarget(r,target);
            if(!SDOccPanels.Eligible(r,true,SDOccPanels.Lods(target.scene),out var mesh,out var mats) ||
               !SDOccPanels.IsCube(mesh) || !SDOccPanels.Encloses(r,new Bounds(Vector3.zero,Vector3.one)))
                throw new InvalidOperationException("壁は表示中の固定された Unity 標準 Cube にしてください。LOD、反転、追加頂点、外部制御のある壁は使用できません。");
            if(!SDOccPanels.SafeMaterial(mats[0]))
                throw new InvalidOperationException("壁は表示中かつ標準 Unlit または Standard の不透明な Cube にしてください。");
            Matrix4x4 local=r.localToWorldMatrix;
            Vector3[] axis={local.GetColumn(0),local.GetColumn(1),local.GetColumn(2)};
            for(int a=0;a<3;a++)
            {
                if(!float.IsFinite(axis[a].magnitude) || axis[a].magnitude<.005f) throw new InvalidOperationException("壁の厚さは 5 mm 以上にしてください。");
                for(int b=0;b<a;b++)
                    if(Mathf.Abs(Vector3.Dot(axis[a].normalized,axis[b].normalized))>0.00001f)
                        throw new InvalidOperationException("せん断のある壁は指定できません。");
            }
            int k=0;
            for(int a=1;a<3;a++) if(axis[a].sqrMagnitude<axis[k].sqrMagnitude) k=a;
            Vector4 Tangent(int a)
            {
                Vector4 d=axis[a].normalized; d.w=axis[a].magnitude*.5f;
                if(d.w<.05f || d.w>150) throw new InvalidOperationException("壁の縦横は 10 cm ～ 300 m にしてください。");
                return d;
            }
            Vector3 center=local.MultiplyPoint3x4(Vector3.zero);
            if(!float.IsFinite(center.magnitude) || center.magnitude>2000)
                throw new InvalidOperationException("数値精度のため、壁の中心は原点から 2 km 以内にしてください。");
            return new WallData{center=center,normal=axis[k].normalized,thickness=axis[k].magnitude*.5f,u=Tangent((k+1)%3),v=Tangent((k+2)%3),Layer=r.gameObject.layer};
        }
        internal void Apply(Material m,Vector3 anchor)
        {
            int i=0;
            if(Pool==null) WritePanel(m,i++);
            else foreach(var w in Pool.OrderByDescending(w=>w.Area/(1+(anchor-w.center).sqrMagnitude)).Take(4))
                w.WritePanel(m,i++);
            Enable(m,i);
        }
        void WritePanel(Material m,int i) =>
            Write(m,i,new Vector4(center.x,center.y,center.z,Face.HasValue?1:0),Normal,u,v);
        internal static void Write(Material m,int i,Vector4 origin,Vector4 normal,Vector4 u,Vector4 v)
        {
            string suffix=i==0 ? "" : i.ToString();
            m.SetVector("_SDOrigin"+suffix,origin);
            m.SetVector("_SDNormal"+suffix,normal);
            m.SetVector("_SDU"+suffix,u);
            m.SetVector("_SDV"+suffix,v);
        }
        internal static void Enable(Material m,int i)
        {
            m.SetVector("_SDCount",new Vector4(i,0,0,0));
            if(i>1) m.EnableKeyword("SD_MANY"); else m.DisableKeyword("SD_MANY");
            m.EnableKeyword("SD_WALL");
        }
    }
}
#endif
