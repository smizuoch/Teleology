#if UNITY_EDITOR && UNITY_6000_0_OR_NEWER
using UnityEditor;
using UnityEngine;

namespace Teleology
{
    internal static class Visibility
    {
        public static string Inspect(Plan p)
        {
            var view=SceneView.lastActiveSceneView;
            if(!view || !view.camera) return "Scene ビューを開いてから再計算してください。";
            var cam=view.camera;
            var planes=GeometryUtility.CalculateFrustumPlanes(cam);
            long before=0,after=0;
            int renderers=0,groups=0; long packets=0; bool expand=false;
            foreach(var b in p.Batches)
            {
                if(b.Live) continue;
                expand|=b.Expanded;
                if((cam.cullingMask & (1<<b.Items[0].R.gameObject.layer))==0) continue;
                Bounds box=b.Items[0].Bounds;
                long triangles=0;
                foreach(var item in b.Items)
                {
                    box.Encapsulate(item.Bounds);
                    int count=item.I/3;
                    triangles+=count;
                    if(!GeometryUtility.TestPlanesAABB(planes,item.Bounds)) continue;
                    before+=count; renderers++;
                }
                if(GeometryUtility.TestPlanesAABB(planes,box))
                {after+=triangles;groups++;if(b.Expanded) packets+=(long)b.Items.Length*Planner.Packets(b.Items[0]);}
            }
            if(expand) return $"Scene ビューの概算   Renderer {renderers:N0} → {groups:N0}\nGPU 入力 {packets:N0} 点 / 生成上限 {after:N0} 三角形 / 元の画角内 {before:N0} 三角形\n視錐台と遮蔽判定による実際の生成数は含みません。";
            string ratio=before==0 ? "元の対象なし" : $"{(double)after/before:F2} 倍";
            return $"Scene ビューの画角内（統合対象のみ）\nRenderer    {renderers:N0} → {groups:N0}     三角形    {before:N0} → {after:N0}  /  {ratio}\n"+
                "境界箱による概算。遮蔽・鏡・影・距離制限は含みません。"+
                (after>before*1.25 ? "\n余計な三角形が増えています。最大幅や最大個数を小さくして再比較してください。" : "");
        }
    }
}
#endif
