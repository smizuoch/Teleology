#if UNITY_EDITOR && UNITY_6000_0_OR_NEWER
using System;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace Teleology
{
    internal sealed class SDFrameProfile
    {
        const string Prefix="Teleology.MeasuredProfile.v1.";
        public readonly bool Valid;
        public readonly string Summary;
        public readonly double Submission=1,Vertex=1,Pixel=1;
        [Serializable]
        sealed class Entry
        {
            public string stamp;
            public SDTimingCore.Stats stats;
        }
        SDFrameProfile(string why)
        {
            Summary="実測補正なし   "+why;
        }
        SDFrameProfile(SDTimingCore.Stats stats)
        {
            var d=SDTimingCore.Decide(stats);
            Valid=d.Valid;Submission=d.Submission;Vertex=d.Vertex;Pixel=d.Pixel;
            string label;
            switch(d.Cause)
            {
                case SDTimingCore.State.GPU:label="GPU 側が優勢";break;
                case SDTimingCore.State.Submission:label="CPU 描画スレッド側が優勢";break;
                case SDTimingCore.State.Main:label="メインスレッド側が優勢";break;
                case SDTimingCore.State.Capped:label="表示待ち・負荷に余裕あり";break;
                case SDTimingCore.State.Mixed:label="負荷が混在";break;
                default:label="対になる測定値が不足";break;
            }
            Summary=$"Editor 測定 {stats.count}/{SDTimingCore.Capacity}   {label}   "+
                (Valid?$"重み 提出 {Submission:F2}   頂点 {Vertex:F2}   画素 {Pixel:F2}":"補正なし");
            if(stats.count>0)Summary+=$"\n中央値   メイン {stats.main:F2}   描画 {stats.render:F2}   GPU {stats.gpu:F2}   表示待ち {stats.wait:F2} ms";
        }

        static string Key(Scene source)
        {
            if(!source.IsValid() || !source.isLoaded || string.IsNullOrEmpty(source.path))return null;
            string guid=AssetDatabase.AssetPathToGUID(source.path);
            return string.IsNullOrEmpty(guid)?null:Prefix+guid;
        }
        internal static string Stamp(Scene source)
        {
            try
            {
                if(Key(source)==null || source.isDirty || SceneManager.sceneCount!=1 ||
                    Screen.width<=0 || Screen.height<=0 || GraphicsSettings.currentRenderPipeline)return null;
                return Hash128.Compute(string.Join("|",AssetDatabase.GetAssetDependencyHash(source.path),
                    EditorUserBuildSettings.activeBuildTarget,Application.unityVersion,SystemInfo.graphicsDeviceName,
                    SystemInfo.graphicsDeviceType,SystemInfo.graphicsDeviceVersion,Graphics.activeTier,
                    QualitySettings.GetQualityLevel(),QualitySettings.antiAliasing,QualitySettings.vSyncCount,
                    QualitySettings.shadowResolution,QualitySettings.shadows,QualitySettings.activeColorSpace,
                    QualitySettings.lodBias,QualitySettings.maximumLODLevel,Screen.width,Screen.height)).ToString();
            }
            catch(Exception){return null;}
        }
        internal static void Forget(Scene scene)
        {
            string key=Key(scene);
            if(key!=null)SessionState.EraseString(key);
        }
        internal static SDFrameProfile Save(Scene source,string start,SDTimingCore.Stats stats)
        {
            string key=Key(source);
            if(key==null || string.IsNullOrEmpty(start) || start!=Stamp(source))
                return new SDFrameProfile("保存済みシーン・測定条件を確認してください");
            var value=new SDFrameProfile(stats);
            SessionState.SetString(key,JsonUtility.ToJson(new Entry{stamp=start,stats=stats}));
            return value;
        }
        internal static SDFrameProfile Read(Scene source)
        {
            try
            {
                string key=Key(source);
                string json=key==null?null:SessionState.GetString(key,"");
                if(string.IsNullOrEmpty(json))return new SDFrameProfile("Frame Sample の A で元シーンを測定できます");
                var e=JsonUtility.FromJson<Entry>(json);
                if(e?.stats==null || string.IsNullOrEmpty(e.stamp) || e.stamp!=Stamp(source))
                    return new SDFrameProfile("シーン・解像度・画質などが測定時と異なります");
                return new SDFrameProfile(e.stats);
            }
            catch(Exception){return new SDFrameProfile("測定結果を復元できません");}
        }
    }
}
#endif
