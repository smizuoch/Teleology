using System;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Teleology;
using M=Teleology.SDRuntimeMetrics;

static class SDRuntimeMetricsTests
{
    static int count;
    static void Check(bool ok,string why){if(!ok)throw new Exception(why);count++;}
    static readonly Dictionary<string,string> builds=new Dictionary<string,string>{{"Source","a"},{"Case01","b"}};
    static string[] Rows()
    {
        var lines=new List<string>{M.Header};
        foreach(var condition in new[]{"鏡","屋外"})
            for(int i=1;i<=3;i++)
            {
                lines.Add($"r\tSource\ta\tBeta\tPC-A\tVR90\t{condition}\t{i}\t900\tPASS\t8\t10\t13\t1\t\t7\t");
                lines.Add($"r\tCase01\tb\tBeta\tPC-A\tVR90\t{condition}\t{i}\t900\tPASS\t7\t9\t12\t0\t\t6.5\t");
            }
        return lines.ToArray();
    }
    static string Value(string row,int i,string value)
    {
        var f=row.Split('\t');f[i]=value;return string.Join("\t",f);
    }
    static void Reject(string[] rows)
    {
        try{M.Analyze(rows,"r",builds);}
        catch(InvalidDataException){count++;return;}
        throw new Exception("Invalid data accepted");
    }
    static bool Win(string[] rows)=>M.Analyze(rows,"r",builds).Contains("推奨   Case01");
    static M.Point P(double median,double worst,long bytes,double mirror)=>new M.Point{
        Score=new SDTrialPolicy.Score(median,.03,false,worst),Bytes=bytes,Profiles=new Dictionary<string,double>{{"mirror",mirror}}};
    static void Main()
    {
        CultureInfo.CurrentCulture=CultureInfo.GetCultureInfo("fr-FR");
        var rows=Rows();
        Check(Win(rows) && M.Analyze(rows,"r",builds).Contains("CPU 未測定→未測定"),"missing + recommendation");
        Check(Win(rows.Take(1).Concat(rows.Skip(1).Reverse()).ToArray()),"row order");
        Check(!Win(rows.Take(12).ToArray()),"missing pair");
        Check(!Win(rows.Take(5).ToArray()),"insufficient runs");
        foreach(int j in new[]{3,4,5,6,7,9})
        {
            var x=Rows();x[2]=Value(x[2],j,j==9?"FAIL":j==7?"8":"other");Check(!Win(x),"condition mismatch");
        }
        foreach(int col in new[]{0,1,2,3,4,5,6,7,8,9,10,11,12,13,14,15,16})
            foreach(var v in new[]{"","NaN","Infinity","-1","3.2e99999","0","1,3"})
            {
                if(col>=3 && col<=6 && v!="")continue;
                if(col>=14 && v=="" || col==13 && v=="0")continue;
                var x=Rows();x[2]=Value(x[2],col,v);Reject(x);
            }
        Reject(rows.Append(rows[1]).ToArray());
        foreach(int j in new[]{10,11,12,13})
        {
            var x=Rows();
            for(int i=2;i<=4;i+=2)x[i]=Value(x[i],j,new[]{"8.9","11","20","6"}[j-10]);
            Check(!Win(x),"repeated outlier");
            x[4]=rows[4];Check(Win(x),"one spike");
        }
        var stable=P(.91,.95,70,.93);var cheap=P(.91,.95,32,1.12);
        Check(!stable.Dominates(cheap) && !cheap.Dominates(stable),"preserve tradeoff");
        Check(stable.Prefer(cheap) && !cheap.Prefer(stable),"risk tie break");
        Check(stable.Dominates(P(.92,1,80,1)),"domination");
        Check(P(.91,.95,40,.94).Prefer(stable),"memory tie break");
        var rng=new Random(13);
        for(int i=0;i<5000;i++)
        {
            M.Point RandomPoint()=>P(.6+.5*rng.NextDouble(),.8+.3*rng.NextDouble(),rng.Next(1000),rng.NextDouble()*2);
            var a=RandomPoint();var b=RandomPoint();
            Check(!(a.Prefer(b) && b.Prefer(a)) && !(a.Dominates(b) && b.Dominates(a)),"mutual preference");
        }
        Console.WriteLine($"PASS {count} checks on paired TSV input, missing data, quality, thresholds, noise and retained tradeoffs. Synthetic only.");
    }
}
