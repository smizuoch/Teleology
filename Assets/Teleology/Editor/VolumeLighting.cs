#if UNITY_EDITOR && UNITY_6000_0_OR_NEWER
using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Teleology
{
    internal sealed class VolumeLighting
    {
        internal readonly float Strength,Bias,Point,Metallic,Smoothness;
        internal readonly bool Additive,Specular;
        internal VolumeLighting(Options o)
        {
            Strength=o.Strength; Bias=o.Bias; Point=o.PointShading;
            Metallic=o.Metallic; Smoothness=o.Smoothness;
            Additive=o.Additive; Specular=o.Specular;
            if(!float.IsFinite(Strength+Bias+Point+Metallic+Smoothness) || Strength<0 || Strength>1 ||
               Metallic<0 || Metallic>1 || Smoothness<0 || Smoothness>1 || Point<0 || Point>8 || Mathf.Abs(Bias)>1)
                throw new InvalidOperationException("VRCLV の照明パラメータが範囲外です。");
        }
        internal string Description =>
            $"VRCLV  {(Additive ? "加算のみ" : "通常＋加算")}  強さ {Strength:0.###}  バイアス {Bias:0.###} m  点光源 {Point:0.##}"+
            (Specular ? $"  光沢 {Smoothness:0.##}  金属度 {Metallic:0.##}" : "  拡散のみ");

        internal void Apply(Material m)
        {
            m.EnableKeyword(Specular ? "SD_LV_SPECULAR" : "SD_LV");
            m.SetFloat("_SDStrength",Strength);
            m.SetFloat("_SDAdditive",Additive ? 1 : 0);
            m.SetFloat("_SDBias",Bias);
            m.SetFloat("_SDPointShading",Point);
            m.SetFloat("_SDMetallic",Metallic);
            m.SetFloat("_SDSmoothness",Smoothness);
        }

        internal static string Inspect(Scene scene)
        {
            if(!scene.IsValid() || !scene.isLoaded) return "対象シーンを開いてください。";
            var type=AppDomain.CurrentDomain.GetAssemblies()
                .Select(a=>a.GetType("VRCLightVolumes.LightVolumeManager",false))
                .FirstOrDefault(t=>t!=null && typeof(Component).IsAssignableFrom(t));
            if(type==null) return "公式 VRCLV Manager が未導入です。照明を供給するには公式パッケージを導入してください。";
            var active=scene.GetRootGameObjects().SelectMany(g=>g.GetComponentsInChildren(type,true))
                .OfType<Behaviour>().Where(b=>b && !b.CompareTag("EditorOnly") && b.isActiveAndEnabled).Take(2).ToArray();
            if(active.Length==0) return "シーンで有効な VRCLV Manager が見つかりません。無効時は元の Unlit 表示です。";
            if(active.Length>1) return "有効な VRCLV Manager が複数あります。グローバル照明の設定を確認してください。";
            var m=active[0];
            using(var so=new SerializedObject(m))
            {
                var atlas=so.FindProperty("LightVolumeAtlas") ?? so.FindProperty("LightVolumeAtlasBase");
                string size=atlas==null ? "不明" : atlas.objectReferenceValue ? "あり" : "なし（点光源のみなら可）";
                string text=$"VRCLV Manager   {m.name}   照明アトラス {size}";
                var volumes=so.FindProperty("LightVolumeInstances");
                var points=so.FindProperty("PointLightVolumeInstances");
                if(volumes==null || points==null || !volumes.isArray || !points.isArray) return text;
                int dynamicCount=0,autoTexture=0,autoShadow=0,duplicates=0;
                var seen=new System.Collections.Generic.HashSet<int>();
                int Count(SerializedProperty list)
                {
                    int count=0;
                    for(int i=0;i<list.arraySize;i++)
                    {
                        var p=list.GetArrayElementAtIndex(i);
                        if(p.propertyType!=SerializedPropertyType.ObjectReference || !p.objectReferenceValue) continue;
                        if(!seen.Add(p.objectReferenceInstanceIDValue)) {duplicates++;continue;}
                        using(var item=new SerializedObject(p.objectReferenceValue))
                        {
                            count++;
                            if(item.FindProperty("IsDynamic")?.boolValue==true) dynamicCount++;
                            if(item.FindProperty("AutoUpdateCustomTexture")?.boolValue==true) autoTexture++;
                            if(item.FindProperty("AutoUpdateShadowMap")?.boolValue==true) autoShadow++;
                        }
                    }
                    return count;
                }
                int regular=Count(volumes),lights=Count(points);
                text+=$"\n登録数   ベイク済みボリューム {regular}   点・スポット・面光源 {lights}"+
                    $"\n自動更新の指定数   位置 {dynamicCount}   投影テクスチャ {autoTexture}   影 {autoShadow}";
                if(duplicates!=0) text+=$"\n登録の重複 {duplicates} 件";
                if(dynamicCount>0 && so.FindProperty("AutoUpdateVolumes")?.boolValue==false)
                    text+="\n動く光源がありますが Manager の Auto Update Volumes が OFF です。";
                if(autoTexture+autoShadow>0 && so.FindProperty("AutoUpdateTextures")?.boolValue==false)
                    text+="\nManager の Auto Update Textures が OFF です。";
                if(dynamicCount+autoTexture+autoShadow>0)
                    text+="\n静止した光源に不要な自動更新がないか確認してください。設定は変更しません。";
                return text;
            }
        }
    }
}
#endif
