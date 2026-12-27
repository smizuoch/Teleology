#if UNITY_EDITOR && UNITY_6000_0_OR_NEWER
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Teleology
{
    internal static class SDRuntimeMetrics
    {
        internal const string Header="run\tcandidate\tbuild\tclient\tdevice\tsettings\tcondition\tpair\tframes\tvisual\tp50_ms\tp95_ms\tp99_ms\tmiss_pct\tcpu_ms\tgpu_ms\tvram_MiB";
        internal sealed class Point
        {
            internal SDTrialPolicy.Score Score;
            internal long Bytes;
            internal Dictionary<string,double> Profiles;
            double Risk=>Math.Max(Score.WorstRatio,Profiles.Values.DefaultIfEmpty(0).Max());
            internal bool Prefer(Point other)
            {
                if(Score.Beats(other.Score))return true;
                if(other.Score.Beats(Score) || Score.Worse || Score.Uncertain)return false;
                if(other.Score.Worse || other.Score.Uncertain)return true;
                if(!Profiles.Keys.All(other.Profiles.ContainsKey) || !other.Profiles.Keys.All(Profiles.ContainsKey))
                    return Score.Ratio<other.Score.Ratio;
                if(Math.Abs(Risk-other.Risk)>.03)return Risk<other.Risk;
                return Bytes<other.Bytes || (Bytes==other.Bytes && Score.Ratio<other.Score.Ratio);
            }
            internal bool Dominates(Point other)
            {
                if(Score.Uncertain || Score.Worse || Score.Ratio>other.Score.Ratio || Score.WorstRatio>other.Score.WorstRatio ||
                   Bytes>other.Bytes || !other.Profiles.All(e=>Profiles.TryGetValue(e.Key,out var x) && x<=e.Value))return false;
                return Score.Ratio<other.Score.Ratio || Score.WorstRatio<other.Score.WorstRatio || Bytes<other.Bytes ||
                       other.Profiles.Any(e=>Profiles[e.Key]<e.Value);
            }
        }
        sealed class Sample
        {
            internal string Candidate,Group,Condition;
            internal int Pair;
            internal bool Visual;
            internal double[] Values;
        }
        static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
        internal static string Analyze(string[] lines,string run,Dictionary<string,string> builds)
        {
            if(lines.Length<2 || lines.Length>20001 || lines[0]!=Header || !builds.ContainsKey("Source"))
                throw new InvalidDataException("実機 TSV の見出しまたは行数が不正です。");
            var rows=new List<Sample>();
            var seen=new HashSet<(string,string,string,int)>();
            for(int i=1;i<lines.Length;i++)
            {
                if(string.IsNullOrWhiteSpace(lines[i]))continue;
                var f=lines[i].Split('\t');
                InvalidDataException Error()=>new InvalidDataException($"実機 TSV の {i+1} 行目が不正です。ID、数値、重複、必須列を確認してください。");
                if(f.Length!=17 || f[0]!=run || !builds.TryGetValue(f[1],out var token) || f[2]!=token)throw Error();
                if(f.Skip(3).All(string.IsNullOrEmpty))continue;
                if(f.Skip(3).Take(4).Any(x=>string.IsNullOrWhiteSpace(x) || x.Trim()!=x || x.Length>200 || x.Any(char.IsControl)) ||
                   !int.TryParse(f[7],NumberStyles.None,Inv,out int pair) || pair<=0 ||
                   !int.TryParse(f[8],NumberStyles.None,Inv,out int frames) || frames<300 ||
                   (f[9]!="PASS" && f[9]!="FAIL"))throw Error();
                string env=string.Join("\t",f,3,3);
                if(!seen.Add((env,f[6],f[1],pair)))throw Error();
                var v=new double[7];
                for(int j=0;j<7;j++)
                {
                    if(j>=4 && f[10+j]==""){v[j]=double.NaN;continue;}
                    if(!double.TryParse(f[10+j],NumberStyles.Float,Inv,out v[j]) || !double.IsFinite(v[j]) ||
                        (j==3?v[j]<0 || v[j]>100:v[j]<=0 || v[j]>(j==6?1e7:60000)))throw Error();
                }
                if(v[0]>v[1] || v[1]>v[2])throw Error();
                rows.Add(new Sample{Candidate=f[1],Group=env,Pair=pair,Condition=f[6],Visual=f[9]=="PASS",Values=v});
            }
            if(rows.Count==0)throw new InvalidDataException("実機結果は未入力です。");
            var report=new StringBuilder();
            static string F(double n)=>double.IsFinite(n)?n.ToString("F3",Inv):"未測定";
            foreach(var group in rows.GroupBy(x=>x.Group))
            {
                report.AppendLine("環境   "+group.Key.Replace("\t","  "));
                var table=group.ToLookup(x=>(x.Candidate,x.Condition));
                var conditions=group.Select(x=>x.Condition).Distinct().ToArray();
                string best="Source";double min=1;
                foreach(var candidate in builds.Keys.Where(k=>k!="Source" && k!="Unchanged").OrderBy(k=>k,StringComparer.Ordinal))
                {
                    bool pass=true;
                    var costs=new List<double>();
                    foreach(string condition in conditions)
                    {
                        var a=table[("Source",condition)].OrderBy(x=>x.Pair).ToArray();
                        var b=table[(candidate,condition)].OrderBy(x=>x.Pair).ToArray();
                        if(a.Length<3 || !a.Select(x=>x.Pair).SequenceEqual(b.Select(x=>x.Pair)) || !a.Concat(b).All(x=>x.Visual))
                        {report.AppendLine($"{candidate}   {condition}   保留   画質不合格または対照不足");pass=false;continue;}
                        double Med(Sample[] data,int j)=>data.All(x=>double.IsFinite(x.Values[j])) ?
                            SDTrialPolicy.Median(data.Select(x=>x.Values[j]).ToArray()):double.NaN;
                        double Ratio(int j)=>SDTrialPolicy.Median(a.Zip(b,(x,y)=>y.Values[j]/x.Values[j]).ToArray());
                        bool worse=false;
                        for(int j=0;j<4;j++)
                        {
                            bool Slower(double x,double y)=>y-x>(j==3?1:Math.Max(.25,.05*x));
                            if(Slower(Med(a,j),Med(b,j)) || a.Zip(b,(x,y)=>Slower(x.Values[j],y.Values[j])).Count(x=>x)>=2)worse=true;
                        }
                        if(worse)pass=false;
                        costs.Add(Ratio(1));
                        string AB(int k)=>F(Med(a,k))+"→"+F(Med(b,k));
                        report.AppendLine($"{candidate}   {condition}   {a.Length} 対   P50 {AB(0)}   P95 {AB(1)}   P99 {AB(2)} ms   超過 {AB(3)} %   CPU {AB(4)}   GPU {AB(5)} ms   VRAM {AB(6)} MiB"+(worse?"   悪化で保留":""));
                    }
                    if(!pass || costs.Count==0)continue;
                    double price=costs.Average();
                    if(price<.97 && price<min){best=candidate;min=price;}
                }
                report.AppendLine($"この環境の推奨   {best}   場面別 P95 比の平均 {F(min)}   シーンは変更していません。");
            }
            return report.ToString();
        }
    }
}
#endif
