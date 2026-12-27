#if UNITY_EDITOR && UNITY_6000_0_OR_NEWER
using System;
using UnityEditor;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Teleology
{
    public sealed class TimingWindow : EditorWindow
    {
        const int Warmup = SDTimingCore.Warmup, Count = SDTimingCore.Capacity;
        const string Key = "Teleology.FrameSample.v3.";
        [Serializable]
        sealed class Result
        {
            public string scene, settings;
            public float median, p95, p99, over90, batches, calls, passes, triangles;
            public int missed;
            public SDTimingCore.Stats paired;
        }

        readonly float[] ms = new float[Count], batches = new float[Count],
            calls = new float[Count], passes = new float[Count], triangles = new float[Count];
        Result a, b;
        const string Live="連続";
        string target, message, stamp;
        int windows;
        Vector2 scroll;
        SDTimingCore data;
        SDTimingCore.WindowGate gate;
        readonly FrameTiming[] timing = new FrameTiming[1];
        ProfilerRecorder lease;
        bool apiFailed, scaled;
        int lastFrame, index, skipped, width, height, quality, sceneHandle;

        [MenuItem("Tools/Teleology/Frame Sample")]
        static void ShowPanel()
        {
            var window = GetWindow<TimingWindow>("Frame Sample");
            window.minSize = new Vector2(480, 515);
        }

        static Result Load(string slot)
        {
            string json = SessionState.GetString(Key + slot, "");
            try { return json.Length == 0 ? null : JsonUtility.FromJson<Result>(json); }
            catch (ArgumentException) { return null; }
        }

        void OnEnable()
        {
            a = Load("A");
            b = Load("B");
            EditorApplication.playModeStateChanged += PlayState;
        }

        void OnDisable()
        {
            EditorApplication.playModeStateChanged -= PlayState;
            Stop(null);
        }

        void PlayState(PlayModeStateChange state)
        {
            if (target != null && state == PlayModeStateChange.ExitingPlayMode)
                Stop("再生が終了したため中断しました。");
        }

        void StartSample(string slot)
        {
            if(target!=null)return;
            var scene=SceneManager.GetActiveScene();
            stamp=SDFrameProfile.Stamp(scene);
            if(slot==Live && stamp==null)
            {
                message="連続測定には保存済みの元シーンを 1 つ開いてください。";
                return;
            }
            if(slot!="B" && stamp!=null)SDFrameProfile.Forget(scene);
            target = slot;
            windows=0;data=new SDTimingCore();gate=new SDTimingCore.WindowGate();
            apiFailed=scaled=false;
            try { lease=ProfilerRecorder.StartNew(ProfilerCategory.Internal,"CPU Main Thread Frame Time"); }
            catch(Exception){lease=default;}
            index = -Warmup;
            skipped = 0;
            lastFrame = Time.frameCount;
            width = Screen.width;
            height = Screen.height;
            quality = QualitySettings.GetQualityLevel();
            sceneHandle = scene.handle;
            message = null;
            EditorApplication.update += Sample;
        }

        void Stop(string status)
        {
            EditorApplication.update -= Sample;
            if(lease.Valid)lease.Dispose();
            lease=default;
            gate=null;data=null;
            target = null;
            message = status;
            if (status != null) Repaint();
        }

        static float Median(float[] values)
        {
            Array.Sort(values);
            return .5f * (values[Count / 2 - 1] + values[Count / 2]);
        }

        void Capture()
        {
            if(apiFailed)return;
            try
            {
                FrameTimingManager.CaptureFrameTimings();
                if(FrameTimingManager.GetLatestTimings(1,timing)==0 || index<0)return;
                var t=timing[0];
                if((t.widthScale!=0 && !(Math.Abs(t.widthScale-1)<.001)) ||
                   (t.heightScale!=0 && !(Math.Abs(t.heightScale-1)<.001)))scaled=true;
                data.Add(t.frameStartTimestamp,t.cpuFrameTime,t.cpuMainThreadFrameTime,
                    t.cpuRenderThreadFrameTime,t.gpuFrameTime,t.cpuMainThreadPresentWaitTime);
            }
            catch(Exception){apiFailed=true;}
        }

        void Sample()
        {
            try { UpdateSample(); }
            catch(Exception ex){ Stop("測定を停止しました。"+ex.Message); }
        }

        void UpdateSample()
        {
            if (!EditorApplication.isPlaying || EditorApplication.isPaused ||
                width != Screen.width || height != Screen.height ||
                quality != QualitySettings.GetQualityLevel() ||
                sceneHandle != SceneManager.GetActiveScene().handle)
            {
                Stop("再生状態または条件が変わったため中断しました。");
                return;
            }
            int frame = Time.frameCount;
            if (frame == lastFrame) return;
            if (index >= 0) skipped += Math.Max(0, frame - lastFrame - 1);
            lastFrame = frame;
            Capture();
            if (index < 0) { index++; return; }
            ms[index] = Time.unscaledDeltaTime * 1000f;
            batches[index] = UnityStats.batches;
            calls[index] = UnityStats.drawCalls;
            passes[index] = UnityStats.setPassCalls;
            triangles[index] = UnityStats.triangles;
            if (++index != Count) return;

            var source=SceneManager.GetActiveScene();
            if(stamp!=null && stamp!=SDFrameProfile.Stamp(source))
            {
                Stop("シーンまたは描画条件が変化したため中止しました。");
                return;
            }
            var stats=data.Finish();
            string problem=apiFailed?"CPU/GPU API 利用不可":scaled?"動的解像度を検出":
                skipped>Count/4?"未取得フレームが多すぎます":null;
            var usable=problem==null?stats:new SDTimingCore.Stats();
            float median = Median(ms);
            var r = new Result {
                scene = source.name, paired=stats,
                settings = width + "×" + height + " / Quality " + quality,
                median = median, p95 = ms[(int)Math.Ceiling(Count * .95) - 1],
                p99=ms[(int)Math.Ceiling(Count * .99) - 1],
                over90=100f*Array.FindAll(ms,x=>x>1000f/90f).Length/Count,
                batches = Median(batches), calls = Median(calls),
                passes = Median(passes), triangles = Median(triangles), missed = skipped
            };
            if (!(median > 0) || !float.IsFinite(median) || !(r.batches>0) || !(r.calls>0))
            {
                Stop("描画統計を取得できません。Game ビューを表示してください。");
                return;
            }
            string summary=problem==null?"":problem+"。";
            if(target==Live)
            {
                windows++;
                var d=SDTimingCore.Decide(usable);
                string current=gate.Publish(usable)
                    ? SDFrameProfile.Save(source,stamp,usable).Summary
                    : "傾向を再確認中   "+(d.Cause==SDTimingCore.State.GPU?"GPU":"CPU 描画スレッド")+
                      "   描画 "+stats.render.ToString("F2")+" ms   GPU "+stats.gpu.ToString("F2")+" ms";
                message=$"測定 {windows} 回目   "+summary+current;
                Repaint();
                if(apiFailed || (stats.count==0 && windows>=2))
                {Stop(message+"\n有効な CPU/GPU 同時計測がないため停止しました。");return;}
                data=data.NextWindow();
                skipped=index=0;scaled=false;
                return;
            }
            SessionState.SetString(Key + target, JsonUtility.ToJson(r));
            if (target == "A")
            {
                a = r;
                summary+=SDFrameProfile.Save(source,stamp,usable).Summary;
            }
            else {b = r;summary+="B は比較用です。元シーンの重みは変更しません。";}
            Stop("測定完了。"+summary);
        }

        static void Row(string title, float? x, float? y, string format = "N0")
        {
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label(title, GUILayout.Width(136));
            GUILayout.Label(x?.ToString(format) ?? "—", GUILayout.Width(90));
            GUILayout.Label(y?.ToString(format) ?? "—", GUILayout.Width(90));
            GUILayout.Label(x.HasValue && y.HasValue && x.Value > 0
                ? (y.Value / x.Value - 1f).ToString("+0.0%;-0.0%;0.0%") : "—");
            EditorGUILayout.EndHorizontal();
        }

        void OnGUI()
        {
            scroll=EditorGUILayout.BeginScrollView(scroll);
            EditorGUILayout.HelpBox("Play 中に Game ビューで元シーンを測定します。60 回の準備後、240 回ごとに集計。A または連続測定の結果は、この Editor セッションの Auto Optimize に反映されます。実行中のワールドは変更しません。", MessageType.Info);
            EditorGUILayout.LabelField("連続測定では 2 回連続で同じ傾向を確認して切り替えます。GPU 時間が取得できない場合や待ち時間が多く判断できない場合は補正しません。",EditorStyles.wordWrappedLabel);
            if (target != null)
            {
                if (GUILayout.Button(target + " を測定中 … 停止")) Stop(target==Live ? "連続測定を終了しました。"+message : "中止しました。");
            }
            else
            {
                EditorGUILayout.BeginHorizontal();
                using (new EditorGUI.DisabledScope(!EditorApplication.isPlaying || EditorApplication.isPaused))
                {
                    if (GUILayout.Button("A   元シーンを測定")) StartSample("A");
                    if (GUILayout.Button("B   変換後を測定")) StartSample("B");
                    if (GUILayout.Button("連続測定")) StartSample(Live);
                }
                EditorGUILayout.EndHorizontal();
                if(GUILayout.Button("このシーンの実測補正を解除"))
                {SDFrameProfile.Forget(SceneManager.GetActiveScene());message="実測補正を解除しました。";}
            }
            if (message != null) EditorGUILayout.LabelField(message, EditorStyles.wordWrappedLabel);
            if (a != null) EditorGUILayout.LabelField("A   " + a.scene + "   /   " + a.settings);
            if (b != null) EditorGUILayout.LabelField("B   " + b.scene + "   /   " + b.settings);
            if (a != null && b != null && a.settings != b.settings)
                EditorGUILayout.HelpBox("解像度または品質が異なります。条件を揃えて再測定してください。", MessageType.Warning);
            EditorGUILayout.Space();
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label("指標", EditorStyles.boldLabel, GUILayout.Width(136));
            GUILayout.Label("A", EditorStyles.boldLabel, GUILayout.Width(90));
            GUILayout.Label("B", EditorStyles.boldLabel, GUILayout.Width(90));
            GUILayout.Label("変化率", EditorStyles.boldLabel);
            EditorGUILayout.EndHorizontal();
            Row("フレーム (ms)", a?.median, b?.median, "F2");
            Row("P95 (ms)", a?.p95, b?.p95, "F2");
            Row("P99 (ms)", a?.p99, b?.p99, "F2");
            Row("90 Hz 超過率 (%)",a?.over90,b?.over90,"F1");
            var x=a?.paired?.count>0?a.paired:null;
            var y=b?.paired?.count>0?b.paired:null;
            Row("CPU メイン (ms)", (float?)x?.main, (float?)y?.main, "F2");
            Row("CPU 描画 (ms)", (float?)x?.render, (float?)y?.render, "F2");
            Row("GPU (ms)", (float?)x?.gpu, (float?)y?.gpu, "F2");
            Row("表示待ち (ms)", (float?)x?.wait, (float?)y?.wait, "F2");
            Row("CPU/GPU 有効ペア", a?.paired?.count, b?.paired?.count);
            Row("Batches", a?.batches, b?.batches, "N1");
            Row("Draw Calls", a?.calls, b?.calls, "N1");
            Row("SetPass", a?.passes, b?.passes, "N1");
            Row("Triangles", a?.triangles, b?.triangles);
            if ((a?.missed ?? 0) + (b?.missed ?? 0) > 0)
                EditorGUILayout.LabelField($"未取得フレーム数   A {a?.missed}   /   B {b?.missed}   （集計外）");
            EditorGUILayout.EndScrollView();
        }
    }
}
#endif
