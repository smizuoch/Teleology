#if UNITY_EDITOR && UNITY_6000_0_OR_NEWER
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Move=Teleology.SDLayoutCosts.Move;
using Slot=Teleology.WorldShaders.Slot;

namespace Teleology
{
    internal sealed partial class SDAutoPlan
    {
        internal SDLayoutCosts.Rates Rates;
        internal string ProfileSummary,SearchMode="配置変更なし";
        internal int Choices;
        internal double Gain,CheckGain;
        readonly Dictionary<Material,double> pixelPrice=new Dictionary<Material,double>();
        void UseProfile(SDFrameProfile profile)
        {
            bool use=O.Measured && profile!=null && profile.Valid;
            Rates=use ? new SDLayoutCosts.Rates(profile.Submission,profile.Vertex,profile.Pixel) :
                        new SDLayoutCosts.Rates(1,1,1);
            ProfileSummary=O.Measured ? profile?.Summary??"計測値なし   標準の重み" : "標準の重みを使用";
            Notes.AppendLine($"描画提出 {Rates.Submit:F1}   頂点 {Rates.Vertex:F3}   画素 {Rates.Pixel:F6}   相対係数");
        }
        static double PixelWeight(Material m)
        {
            var shader=m.shader;
            int textures=0;
            int count=shader.GetPropertyCount();
            for(int i=0;i<count && textures<16;i++)
                if(shader.GetPropertyType(i)==ShaderPropertyType.Texture && m.GetTexture(shader.GetPropertyName(i)))textures++;
            double value=shader.name=="Unlit/Color"?.5:shader.name=="Unlit/Texture"?1.25:
                1+Math.Min(textures,16)*.35+.3*Math.Min(8,Math.Max(0,m.passCount-1));
            if(m.IsKeywordEnabled("_NORMALMAP"))value+=.45;
            if(m.IsKeywordEnabled("_PARALLAXMAP"))value+=.6;
            if(m.IsKeywordEnabled("_DETAIL_MULX2"))value+=.8;
            if(m.renderQueue>=3000)value*=1.4;
            return value;
        }
        void PriceMaterials()
        {
            foreach(var row in World.Rows)
            {
                var m=row.Material;
                if(!m || !m.shader || row.Mode==WorldShaders.Route.Warning || pixelPrice.ContainsKey(m))continue;
                double w=1;
                try{w=PixelWeight(m);}
                catch(Exception){Notes.AppendLine("画素係数を標準値に保持   "+m.name);}
                pixelPrice[m]=w;
                Notes.AppendLine($"画素係数   {m.shader.name}   {m.name}   {w:F2}（相対推定）");
            }
        }
        internal double Priority(Slot slot)
        {
            double weight=slot.Material && pixelPrice.TryGetValue(slot.Material,out var x)?x:1;
            var r=slot.R;
            if(!r)return 0;
            double area=0;
            var bounds=r.bounds;
            int bit=1<<r.gameObject.layer;
            float radiusSq=bounds.extents.sqrMagnitude;
            foreach(var v in Views)
            {
                if((v.Mask&bit)==0)continue;
                double fraction=radiusSq/Math.Max(.01,(v.Eye-bounds.center).sqrMagnitude);
                area+=Math.Min(1,fraction)*1080*1080;
            }
            return Rates.Submit+Rates.Pixel*area*weight/Math.Max(1,Views.Count);
        }
        void Layout(Dictionary<Mesh,int> seen,int rank)
        {
            var buckets=new List<(Target[] t,SDLayoutCosts.Menu menu)>();
            var choices=new List<SDPortfolio.Option[]>();
            var candidates=Targets.Values.Where(t=>t.Unlit && t.Step==SDStep.Original && t.Mesh && t.Mesh.vertexCount>0 && t.Mesh.GetIndexCount(0)>0 &&
                (O.Static || (GameObjectUtility.GetStaticEditorFlags(t.R.gameObject)&StaticEditorFlags.BatchingStatic)==0))
                .OrderBy(t=>t.Path,StringComparer.Ordinal);
            double train=0,test=0;
            var metrics=new Builder.ProxyMetrics(false);
            var coverage=O.SampleCoverage ? SDCoverage.Sample(candidates.Select(t=>t.R),Views,Notes) : null;
            foreach(var g in candidates.GroupBy(t=>(t.R.sharedMaterial,t.R.gameObject.layer,t.R.renderingLayerMask,t.R.allowOcclusionWhenDynamic)))
            {
                if(!O.Split && (!O.Cluster || g.Count()<O.Minimum))continue;
                int layer=g.Key.layer;
                bool solid=g.Key.sharedMaterial.shader.name=="Unlit/Color";
                var targets=g.Where(t=>
                {
                    try{return metrics.Vertices(t.Mesh,solid)>0;}
                    catch(OperationCanceledException){throw;}
                    catch(Exception ex){Notes.AppendLine($"統合対象外   {t.Path}   {ex.Message}");return false;}
                }).ToArray();
                if(targets.Length<O.Minimum && !O.Split)continue;
                var boxes=targets.Select(t=>t.R.bounds).ToArray();
                var cache=new Dictionary<Bounds,ulong>();
                ulong Visible(Bounds b)
                {
                    if(!cache.TryGetValue(b,out var f))cache[b]=f=Samples.Visible(b,layer);
                    return f;
                }
                ulong Union(int[] ids)
                {
                    var b=boxes[ids[0]];
                    for(int i=1;i<ids.Length;i++)b.Encapsulate(boxes[ids[i]]);
                    return Visible(b);
                }
                var splits=new List<Move>();
                if(O.Split)
                for(int i=0;i<targets.Length;i++)
                {
                    var t=targets[i];
                    if(seen[t.Mesh]!=1 || t.Mesh.GetIndexCount(0)<12288 || boxes[i].size.magnitude<10)continue;
                    try
                    {
                        foreach(var option in SDArchitecture.Options(t.R,Visible,Rates.Submit,Rates.Vertex))
                            splits.Add(new Move{Ids=new[]{i},Code=option.Code,Bytes=option.Bytes,Gain=option.Gain,Check=option.CheckGain});
                    }
                    catch(OperationCanceledException){throw;}
                    catch(Exception ex){Notes.AppendLine($"分割対象外   {t.Path}   {ex.Message}");}
                }
                if(splits.Count==0 && (!O.Cluster || targets.Length<O.Minimum))continue;
                double weight=pixelPrice.TryGetValue(g.Key.sharedMaterial,out var w)?w:1;
                var items=new Spatial.Item[boxes.Length];
                var masks=new ulong[boxes.Length];
                var pixels=new double[boxes.Length][];
                for(int i=0;i<boxes.Length;i++)
                {
                    var mesh=targets[i].Mesh;
                    var center=boxes[i].center; var half=boxes[i].extents;
                    items[i]=new Spatial.Item(i,metrics.Vertices(mesh,solid),(int)mesh.GetIndexCount(0),
                        center.x,center.y,center.z,half.x,half.y,half.z,mesh.vertexCount,metrics.Stride(solid));
                    pixels[i]=new double[Samples.Count];
                    masks[i]=cache[boxes[i]]=Samples.Visible(boxes[i],layer,pixels[i],weight);
                    if(coverage!=null)coverage.Adjust(targets[i].R,pixels[i],weight);
                }
                var menu=SDLayoutCosts.Build(items,masks,
                    pixels,Samples.Count,Union,Rates,O.Minimum,O.Span,O.LayoutBudget,
                    O.Cluster,splits,O.Rounds,O.Seed,O.Recipe,
                    observed:coverage==null?null:targets.Select((t,i)=>coverage.Signature(t.R,masks[i])).ToArray());
                if(O.Evolving)
                {
                    Programs+=menu.Evaluated;NewLayouts+=menu.Evolved;
                    MaxRounds=Math.Max(MaxRounds,menu.Rounds);
                    Notes.AppendLine($"配置式   {menu.Rounds} 世代   評価 {menu.Evaluated} 本   新規 {menu.Evolved} 案");
                }
                Tries+=menu.Tried;
                Notes.AppendLine($"配置   {g.Key.sharedMaterial.name}   {targets.Length} 個   組合せ候補 {menu.Layouts.Count}   検査除外 {menu.Rejected} 群   推定加重画素 {menu.Pixels:F0}");
                if(menu.Layouts.Count==0)continue;
                buckets.Add((targets,menu));train+=menu.Train;test+=menu.Test;
                choices.Add(menu.Layouts.Select(x=>x.Price).ToArray());
            }
            if(buckets.Count==0)return;
            var top=SDPortfolio.Solve(choices,O.LayoutBudget,Mathf.Clamp(O.Alternatives,1,8)).Where(x=>x.Gain>0).ToArray();
            Choices=top.Length;
            if(rank<0 || rank>=Choices)return;
            var solution=top[rank];
            SearchMode=solution.Exact?"生成候補内で厳密探索":"探索幅を制限";
            for(int j=0;j<top.Length;j++)
                Notes.AppendLine($"全体案 {j+1}   {top[j].Bytes:N0} B   推定削減 {top[j].Gain:F1}   検証視点 {top[j].ValidationGain:F1}");
            var affected=new HashSet<MeshRenderer>();
            for(int i=0;i<buckets.Count;i++)
            {
                int choice=solution.Indices[i];
                if(choice<0)continue;
                var b=buckets[i];var layout=b.menu.Layouts[choice];
                var price=SDLayoutCosts.Reprice(layout.Moves,b.t.Length,O.LayoutBudget-EstimatedBytes);
                EstimatedBytes+=price.Bytes;Gain+=price.Gain;CheckGain+=price.ValidationGain;
                Notes.AppendLine($"選択   {b.t[0].R.sharedMaterial.name}   {layout.Method}   {price.Bytes:N0} B   検証削減 {price.ValidationGain:F1}");
                foreach(var move in layout.Moves)
                {
                    if(move.Code==0)Groups++;
                    foreach(int id in move.Ids)
                    {
                        var t=b.t[id];
                        if(!affected.Add(t.R))throw new InvalidOperationException("重複した描画対象があります。");
                        t.Section=move.Code;t.Group=move.Code==0?Groups:0;t.Lod=false;
                        t.Step=move.Code==0?SDStep.Cluster:SDStep.Split;
                        t.Detail=layout.Method+"   "+(move.Code==0?"群 "+Groups:"分割 "+move.Code);
                    }
                }
            }
            if(EstimatedBytes!=solution.Bytes || Gain!=solution.Gain || CheckGain!=solution.ValidationGain || EstimatedBytes>O.LayoutBudget)
                throw new InvalidOperationException("選択した配置を再集計できません。");
            Notes.AppendLine($"配置対象の総推定コスト   {train:F1} → {train-Gain:F1}   検証 {test:F1} → {test-CheckGain:F1}   時間の単位ではありません。");
        }
    }
}
#endif
