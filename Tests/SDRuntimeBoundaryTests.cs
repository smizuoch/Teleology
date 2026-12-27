// Synthetic TSV inputs only. No VRChat or Unity runtime timings.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Teleology;

static class SDRuntimeBoundaryTests
{
    static int checks, failures;
    static void Check(bool valid, string name)
    {
        checks++;
        if (!valid) failures++;
        Console.WriteLine((valid ? "PASS " : "FAIL ") + name);
    }

    static string Report(string value, string candidate="Case01", bool source=true,
                         bool visual=true, int pairs=3, int scenes=1)
    {
        var builds = new Dictionary<string,string>{{"Source","a"},{candidate,"b"}};
        var rows = new List<string>{SDRuntimeMetrics.Header};
        for(int c=1;c<=scenes;c++)
            for(int i=1;i<=pairs;i++)
            {
                string prefix = $"EditorMock\tSyntheticDevice\tSyntheticSettings\tScene{c}\t{i}\t300";
                string grade = visual ? "PASS" : "FAIL";
                if(source) rows.Add($"r\tSource\ta\t{prefix}\t{grade}\t8\t8.5\t12\t1\t\t\t");
                rows.Add($"r\t{candidate}\tb\t{prefix}\tPASS\t7\t{value}\t11\t1\t\t\t");
            }
        string report = SDRuntimeMetrics.Analyze(rows.ToArray(),"r",builds);
        Console.WriteLine($"Synthetic P95 8.5 -> {value}, candidate {candidate}, source={source}, visual={visual}, pairs={pairs}, scenes={scenes}");
        Console.Write(report);
        return report;
    }

    // In the median case only the middle pair regresses. In the repeat case
    // exactly two non-median pairs regress. The "single" control must stay clear.
    static bool Rejected(int column, decimal source, decimal candidate, string mode)
    {
        var builds = new Dictionary<string,string>{{"Source","a"},{"Case01","b"}};
        var rows = new List<string>{SDRuntimeMetrics.Header};
        int pairs = mode=="median" ? 3 : 5;
        for(int i=1;i<=pairs;i++)
        {
            string prefix = $"EditorMock\tSyntheticDevice\tSyntheticSettings\tScene1\t{i}\t300\tPASS";
            string Values(decimal value)
            {
                var fields = new[]{"0.1",column==0 ? "12" : "0.2","15","0","","",""};
                fields[column]=value.ToString(CultureInfo.InvariantCulture);
                return string.Join("\t",fields);
            }
            decimal a = mode=="median" && i==3 ? source+1.5m : source;
            bool changed = mode=="median" ? i==2 : mode=="repeat" ? i<=2 : i==1;
            rows.Add($"r\tSource\ta\t{prefix}\t{Values(a)}");
            rows.Add($"r\tCase01\tb\t{prefix}\t{Values(changed ? candidate : a)}");
        }
        var report=SDRuntimeMetrics.Analyze(rows.ToArray(),"r",builds);
        return report.Contains("悪化で保留");
    }

    static void RejectionThresholds()
    {
        foreach(int column in new[]{0,1,2,3})
        foreach(var limit in new[]{(5.1m,5.355m),(3.9m,4.15m),(1.2m,2.2m),(10m,10.5m),(2m,2.25m),(1m,2m)})
        {
            if((column==3)!=(limit.Item1==1.2m || limit.Item1==1m))continue;
            foreach(var mode in new[]{"median","repeat","single"})
            foreach(decimal delta in new[]{-.0001m,0m,.0001m,.0000000000000001m})
            {
                decimal candidate=limit.Item2+delta;
                bool expected=delta>0 && mode!="single";
                string label=FormattableString.Invariant($"column{column} {mode} {limit.Item1} -> {candidate} reject={expected}");
                Check(Rejected(column,limit.Item1,candidate,mode)==expected,label);
            }
        }
    }

    static int Main()
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
        bool Recommended(string report) => report.Contains("推奨   Case01");
        bool Held(string report) => !report.Contains("推奨   ") && report.Contains("保留");
        Check(!Recommended(Report("8.245")), "0.970 is not below threshold");
        Check(!Recommended(Report("8.245",pairs:4,scenes:17)), "boundary repeated over 17 scenes");
        Check(Recommended(Report("8.24499")), "improvement below threshold");
        Check(!Recommended(Report("8.24501")), "improvement above threshold");
        Check(Held(Report("8.0",source:false)), "missing Source must not yield a recommendation");
        Check(Held(Report("8.0",visual:false)), "failed Source visual must not yield a recommendation");
        Check(Held(Report("8.0",pairs:2)), "insufficient pairs must not yield a recommendation");
        var copy = Report("8.0","Unchanged");
        Check(copy.Contains("Unchanged") && copy.Contains("3 対") && !copy.Contains("推奨   Unchanged"),
              "unchanged copy is reported, never a speed winner");
        Check(Held(Report("8.0","Unchanged",visual:false)), "unchanged copy with failed visual");
        RejectionThresholds();
        Console.WriteLine($"{checks-failures}/{checks} synthetic boundary checks passed.");
        return failures == 0 ? 0 : 1;
    }
}