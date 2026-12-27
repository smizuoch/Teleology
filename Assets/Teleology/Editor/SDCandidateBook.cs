#if UNITY_EDITOR && UNITY_6000_0_OR_NEWER
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Teleology
{
    internal sealed class SDCandidateBook
    {
        const string Manifest="run\tcandidate\tbuild\tscene\tstatus\tscope\tunity\tsdk\ttarget\tgpu\tquality\tmsaa\txr\tprofile\tpx\tviews\tmirrors\tcameras";
        readonly string directory,source,scope;
        readonly SDSettings settings;
        readonly Dictionary<int,(string name,string scene,string dir,SDRuntimeMetrics.Point value)> points=
            new Dictionary<int,(string,string,string,SDRuntimeMetrics.Point)>();
        internal SDCandidateBook(string directory,string source,string scope,SDSettings settings)
        {this.directory=directory;this.source=source;this.scope=scope;this.settings=settings;}
        internal void Add(int index,string name,string scene,string dir,SDTrialPolicy.Score score,long bytes,Dictionary<string,double> profiles)
        {
            points.Add(index,(name,scene,dir,new SDRuntimeMetrics.Point{Score=score,Bytes=bytes,Profiles=profiles}));
        }
        internal bool Prefer(int left,int right)=>points[left].value.Prefer(points[right].value);
        static string Token(string path)=>AssetDatabase.AssetPathToGUID(path)+"-"+AssetDatabase.GetAssetDependencyHash(path);
        internal HashSet<string> Export(string world,int selected,HashSet<int> vetoed,StringBuilder log)
        {
            string run=Guid.NewGuid().ToString("N");
            var keep=new HashSet<string>(StringComparer.Ordinal);
            var trials=new StringBuilder("candidate\tstatus\tmedian_ratio\tworst_ratio\tnoise\tlayout_B\tprofiles\n");
            var manifest=new StringBuilder(Manifest+"\n");
            var samples=new StringBuilder(SDRuntimeMetrics.Header+"\n");
            static string Number(double value)=>value.ToString("G9",CultureInfo.InvariantCulture);
            void Record(string id,string path,string status)
            {
                string build=Token(path);
                var fields=new object[]{run,id,build,path,status,scope,Application.unityVersion,SDSceneAudit.Sdk,
                    EditorUserBuildSettings.activeBuildTarget,SystemInfo.graphicsDeviceName,QualitySettings.GetQualityLevel(),
                    QualitySettings.antiAliasing,PlayerSettings.stereoRenderingPath,settings.Profile,settings.Resolution,
                    settings.ViewLimit,settings.CheckMirrors,settings.CheckCameras};
                manifest.AppendLine(string.Join("\t",fields.Select(x=>x.ToString().Replace('\t',' ').Replace('\n',' ').Replace('\r',' '))));
                samples.AppendLine(run+"\t"+id+"\t"+build+new string('\t',14));
            }
            Record("Source",source,"baseline");
            if(selected==0)Record("Unchanged",world,"copy");
            var valid=points.Keys.Where(i=>!vetoed.Contains(i)).OrderBy(i=>i).ToArray();
            var front=valid.Where(i=>i!=selected && !points[i].value.Score.Worse && !points[i].value.Score.Uncertain &&
                !valid.Any(j=>j!=i && points[j].value.Dominates(points[i].value))).ToArray();
            var reserve=new HashSet<int>();
            void SaveBest(Func<SDRuntimeMetrics.Point,double> price)
            {
                if(!settings.KeepCandidates || reserve.Count>=4)return;
                int i=front.OrderBy(j=>price(points[j].value)).FirstOrDefault();
                if(i>0 && double.IsFinite(price(points[i].value)))reserve.Add(i);
            }
            SaveBest(p=>p.Score.WorstRatio);
            SaveBest(p=>p.Bytes);
            foreach(string k in front.SelectMany(i=>points[i].value.Profiles.Keys).Distinct().OrderBy(x=>x,StringComparer.Ordinal))
                SaveBest(p=>p.Profiles.TryGetValue(k,out var n)?n:double.PositiveInfinity);
            SaveBest(p=>p.Score.Ratio);
            foreach(int i in points.Keys.OrderBy(n=>n))
            {
                var x=points[i];
                var p=x.value;
                var score=p.Score;
                string status=i==selected?"selected":vetoed.Contains(i)?"vetoed":reserve.Contains(i)?"experiment":"discarded";
                if(i==selected)Record(x.name,world,status);
                if(reserve.Contains(i))
                {
                    keep.Add(x.scene);keep.Add(x.dir);
                    foreach(var dependency in AssetDatabase.GetDependencies(x.scene,true))keep.Add(dependency);
                    Record(x.name,x.scene,status);
                }
                trials.AppendLine(string.Join("\t",x.name,status,Number(score.Ratio),Number(score.WorstRatio),Number(score.Noise),
                    p.Bytes.ToString(CultureInfo.InvariantCulture),string.Join(" ",p.Profiles.Select(e=>e.Key+"="+Number(e.Value)))));
            }
            SDAutoBuild.Write(directory+"/Benchmarks.tsv",trials.ToString());
            SDAutoBuild.Write(directory+"/Manifest.tsv",manifest.ToString());
            SDAutoBuild.Write(directory+"/Runtime.tsv",samples.ToString());
            log.AppendLine($"実機データ未取得   {run}   Manifest.tsv と Runtime.tsv   比較用に残した別案 {reserve.Count} 件は最終検査の対象外です。");
            return keep;
        }
        [MenuItem("Tools/Teleology/Import Runtime TSV")]
        static void Import()
        {
            string path=EditorUtility.OpenFilePanel("Teleology   実機測定表を選択",Application.dataPath,"tsv");
            if(string.IsNullOrEmpty(path))return;
            try
            {
                var manifest=Path.Combine(Path.GetDirectoryName(path),"Manifest.tsv");
                if(!File.Exists(manifest) || new FileInfo(manifest).Length>131072 || new FileInfo(path).Length>8388608)
                    throw new InvalidDataException("同じフォルダーの Manifest.tsv と測定表のサイズを確認してください。");
                var lines=File.ReadAllLines(manifest);
                if(lines.Length<3 || lines[0]!=Manifest)throw new InvalidDataException("出力台帳を確認できません。");
                var builds=new Dictionary<string,string>(StringComparer.Ordinal);
                string run=null,config=null;
                foreach(var row in lines.Skip(1))
                {
                    var f=row.Split('\t');
                    if(f.Length!=18 || !Guid.TryParseExact(f[0],"N",out _) || (run!=null && f[0]!=run) ||
                        !f[3].StartsWith("Assets/",StringComparison.Ordinal) || !f[3].EndsWith(".unity",StringComparison.Ordinal) ||
                        f[3].Contains("..") || f[3].Contains("\\") || string.IsNullOrEmpty(AssetDatabase.AssetPathToGUID(f[3])) ||
                        f[2]!=Token(f[3]))throw new InvalidDataException("測定対象が変わったか、出力台帳が一致しません。");
                    run=f[0];
                    string key=string.Join("\t",f.Skip(5));
                    if(config!=null && config!=key)throw new InvalidDataException("異なる環境の出力が混在しています。");
                    config=key;builds.Add(f[1],f[2]);
                }
                var report=SDRuntimeMetrics.Analyze(File.ReadAllLines(path),run,builds);
                string output=Path.Combine("Library","Teleology","Runtime");
                Directory.CreateDirectory(output);
                string saved=Path.Combine(output,run+"-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-ffff")+".txt");
                File.WriteAllText(saved,run+"\n"+report,Encoding.UTF8);
                Debug.Log("Teleology   "+saved+"\n"+report);
                EditorUtility.RevealInFinder(saved);
            }
            catch(Exception ex){EditorUtility.DisplayDialog("Teleology",ex.Message,"OK");}
        }
    }
}
#endif
