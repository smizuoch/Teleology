#if UNITY_EDITOR && UNITY_6000_0_OR_NEWER
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;
using Slot=Teleology.WorldShaders.Slot;
using Route=Teleology.WorldShaders.Route;
using Object=UnityEngine.Object;

namespace Teleology
{
    internal static class SDMaterialTrial
    {
        static bool Visible(Slot a,SDQuality qa,SDQuality.Set original)
        {
            var f=a.R.GetComponent<MeshFilter>();
            var source=f.sharedMesh;
            if(source!=a.Mesh)return false;
            Mesh copy=null;
            bool off=a.R.forceRenderingOff;
            try
            {
                if(source.subMeshCount==1)a.R.forceRenderingOff=true;
                else
                {
                    copy=Object.Instantiate(source);
                    var desc=copy.GetSubMesh(a.Index);
                    desc.indexCount=0;
                    copy.SetSubMesh(a.Index,desc,MeshUpdateFlags.DontRecalculateBounds);
                    if(copy.GetIndexCount(a.Index)!=0)return false;
                    f.sharedMesh=copy;
                }
                return !qa.Compare(original,qa.Take("材質枠 "+a.Index+" のみ非表示"),0,false).Passed;
            }
            finally
            {
                if(copy)
                {
                    f.sharedMesh=source;
                    Object.DestroyImmediate(copy);
                }
                if(a.R.forceRenderingOff!=off)a.R.forceRenderingOff=off;
            }
        }

        static bool Check(Slot[] rows,int budget,int resolution,int attempt,List<SDView> extra)
        {
            var r=rows[0].R;
            if(!r.enabled || r.forceRenderingOff || !r.gameObject.activeInHierarchy)return false;
            var pending=new List<Slot>(rows);
            int tries=0;
            while(pending.Count!=0 && extra.Count<budget)
            {
                var first=pending[0];
                var bounds=r.bounds;
                if(rows.Length>1)
                {
                    var part=first.Mesh.GetSubMesh(first.Index).bounds;
                    var m=r.localToWorldMatrix;
                    Vector3 Magnitude(Vector3 d)=>new Vector3(Mathf.Abs(d.x),Mathf.Abs(d.y),Mathf.Abs(d.z));
                    var e=part.extents;
                    var size=Magnitude(m.MultiplyVector(new Vector3(e.x,0,0)))+
                        Magnitude(m.MultiplyVector(new Vector3(0,e.y,0)))+Magnitude(m.MultiplyVector(new Vector3(0,0,e.z)));
                    if(size.sqrMagnitude>0 && float.IsFinite(size.sqrMagnitude))
                        bounds=new Bounds(m.MultiplyPoint3x4(part.center),size*2);
                }
                var direction=Quaternion.Euler(0,120*(attempt+tries),0)*new Vector3(.43f,.23f,-1);
                var view=SDView.Look(bounds,direction,r.name+" #"+first.Index);
                var qa=new SDQuality(new[]{view},resolution);
                var original=qa.Take("新規材質の表示確認");
                var seen=pending.Where(a=>Visible(a,qa,original)).ToList();
                if(!qa.Compare(original,qa.Take("元の合成を再検査"),0,false).Passed)return false;
                if(seen.Count==0)
                {
                    if(++tries>=3)return false;
                    continue;
                }
                extra.Add(view);
                foreach(var a in seen)pending.Remove(a);
                tries=0;
            }
            return pending.Count==0;
        }

        internal static bool Select(SDAutoPlan p,List<SDView> views,int viewLimit,int resolution,int minimum,
            int attempt,StringBuilder log,out bool hasSlices)
        {
            var sets=p.World.Rows.Where(x=>x.R is MeshRenderer).GroupBy(x=>x.R)
                .Where(g=>g.Any(SDAutoPlan.New) && g.All(a=>a.Mode==Route.Instance))
                .Select(g=>g.OrderBy(a=>a.Index).ToArray())
                .Where(a=>a.Length==a[0].Mesh.subMeshCount && a.Length==a[0].R.sharedMaterials.Length)
                .GroupBy(a=>(a[0].Mesh,a[0].R.gameObject.layer,string.Join(",",a.Select(x=>x.Material.GetInstanceID()))))
                .OrderByDescending(g=>g.Sum(a=>a.Sum(x=>p.Priority(x)))).ThenBy(g=>g.First()[0].Asset,StringComparer.Ordinal)
                .ToArray();
            hasSlices=sets.Length>1;
            var chosen=new HashSet<Slot>();
            int limit=Math.Max(1,viewLimit-views.Count);
            for(int i=0;i<sets.Length;i++)
            {
                if(sets.Length<=limit && attempt>0 && i%2!=attempt-1)continue;
                var group=sets[(i+(sets.Length>limit?attempt*limit:0))%sets.Length];
                bool ok=false;
                if(views.Count<viewLimit && group.Count()>=minimum)
                foreach(var candidate in group.OrderByDescending(a=>a[0].R.bounds.extents.sqrMagnitude).Take(3))
                {
                    var extra=new List<SDView>();
                    if(!Check(candidate,viewLimit-views.Count,resolution,attempt,extra))continue;
                    foreach(var slots in group)chosen.UnionWith(slots);
                    views.AddRange(extra);
                    ok=true;
                    break;
                }
                if(!ok)log.AppendLine("保持   全材質枠の可視性・視点数・同一合成順の個数を確認できません   "+group.First()[0].Path);
            }
            foreach(var a in p.World.Rows.Where(a=>a.Change && !chosen.Contains(a)))
            {
                if(SDAutoPlan.New(a))a.Reason="全材質枠の可視性または合成順を確認できないため維持";
                a.Mode=Route.Keep;
            }
            p.World.FilterGroups(minimum);
            return p.World.Changes>0;
        }
    }
}
#endif
