using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using Teleology;
using P=Teleology.SDTrialPolicy;
using Item=Teleology.Spatial.Item;
using Costs=Teleology.SDLayoutCosts;
namespace UnityEngine
{
    static class Application{public static string dataPath,unityVersion="fixture";}
    static class SystemInfo{public static string graphicsDeviceName="test",graphicsDeviceType="mock",graphicsDeviceVersion="0";}
    static class QualitySettings{public static int antiAliasing=1,activeColorSpace=0;public static int GetQualityLevel()=>1;}
    static class Hash128{public static string Compute(string s)=>Convert.ToBase64String(System.Text.Encoding.ASCII.GetBytes(s)).Replace('/','_');}
}
static class SDIntegrationTests
{
    static int n;
    static void Check(bool b,string s){if(!b)throw new Exception(s);n++;}
    static void Main(string[] args)
    {
        CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
        var temp=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"Teleology-fixture-"+Guid.NewGuid().ToString("N")));
        UnityEngine.Application.dataPath=Directory.CreateDirectory(Path.Combine(temp.FullName,"Assets")).FullName;
        try
        {
            var items=Enumerable.Range(0,32).Select(i=>new Item(i,800,2400,(i%16)*.57f,0,i/16,.2f,.2f,.2f)).ToArray();
            const long budget=27*20800;
            var ctx=new SDSearchLoop.Context(31,3,19,256,528000,.43,1.0,1.3);
            SDSearchLoop New()=>new SDSearchLoop(ctx,120,16);
            var loop=New();
            SDLocalHistory.Load(loop);
            Check(loop.Learned==0,"prior should be empty");
            var qualified=new List<(int number,P.Score score)>();
            int evaluated=0;
            for(var trial=loop.Next();trial!=null;trial=loop.Next())
            {
                var g=trial.Plan;
                int applied=g.Mask;
                long bytes=0;double saving=0;
                if((applied&P.Layout)!=0)
                {
                    long ceiling=(long)(budget*g.BudgetFactor);
                    var menu=Costs.Build(items,items.Select(i=>15UL).ToArray(),items.Select(i=>new double[4]).ToArray(),
                        4,ids=>15,new Costs.Rates(1.3,1,1),3,12*g.SpanFactor,ceiling,true,new List<Costs.Move>(),5,120,g.Recipe);
                    evaluated+=menu.Evaluated;
                    var options=new List<SDPortfolio.Option[]>{menu.Layouts.Select(x=>x.Price).ToArray()};
                    var solution=SDPortfolio.Solve(options,ceiling,3);
                    if(solution.Count<=g.Rank || solution[g.Rank].Indices[0]<0)applied &= ~P.Layout;
                    else
                    {
                        var pick=solution[g.Rank];
                        var price=Costs.Reprice(menu.Layouts[pick.Indices[0]].Moves,items.Length,ceiling);
                        Check(pick.Bytes==price.Bytes && price.Gain==pick.Gain && price.ValidationGain>0,"portfolio");
                        bytes=price.Bytes;
                        saving=price.Gain/menu.Train;
                    }
                }
                // Trials 4 and 11 get injected quality faults, 7 a timing outlier.
                double Weight(int bit)=>(applied&bit)==0?0:g.First(bit)>0?.5:1;
                double ratio=1-.55*saving-.08*Weight(P.Native)-.11*Weight(P.Mesh)+.03*Weight(P.Walls)
                    +.12*Weight(P.Custom)-(g.Swap?.09:0)+(g.Late?.03:0);
                if(trial.Number==7)ratio=1.48;
                var a=new[]{5.0,5.1,4.9,5.0,6.0,6.05};
                var b=a.Select(x=>ratio*x).ToArray();
                var score=P.Compare(a,a,b,b);
                if(trial.Number==4 || trial.Number==11)score=default;
                bool ok=applied!=0 && score.Valid && !score.Worse;
                if(ok)qualified.Add((trial.Number,score));
                loop.Feedback(trial,ok,score,applied,bytes,budget);
            }
            int Best()
            {
                int best=0;
                for(int j=1;j<qualified.Count;j++)if(qualified[j].score.Beats(qualified[best].score))best=j;
                return qualified[best].number;
            }
            Check(loop.Count==16 && qualified.Count>2 && loop.Cells>=2 && loop.Depth>=2,"search");
            int veto=Best();
            qualified.RemoveAll(x=>x.number==veto);
            int chosen=Best();
            var table=loop.FinalTable(chosen,new HashSet<int>{veto});
            var rows=table.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries);
            Check(rows.Length==17 && rows.All(x=>x.Split('\t').Length==21),"table format");
            Check(rows[chosen].EndsWith("\tselected") && rows[veto].EndsWith("\tvetoed"),"holdout veto");
            foreach(var i in new[]{4,7,11})Check(rows[i].EndsWith("\trejected"),"rejected trial");
            foreach(var i in new[]{4,7,11,veto,17})
            {
                try{loop.FinalTable(i,new HashSet<int>{veto});throw new Exception("bad selection");}
                catch(ArgumentException){n++;}
            }
            Check(!loop.FinalTable(0,new HashSet<int>()).Contains("\tselected"),"zero changes");
            if(args.Length==1)File.WriteAllText(args[0],table);
            Console.WriteLine($"Synthetic 16-trial run. {evaluated} heuristic evaluations. {loop.Cells} cells. Max ancestry {loop.Depth}. Veto #{veto}, selected #{chosen}.");
            SDLocalHistory.Save(loop);
            var fresh=New();SDLocalHistory.Load(fresh);
            Check(fresh.Count==0 && fresh.Cells==0 && fresh.Learned==16,"load");
            SDLocalHistory.Save(fresh);
            var file=Directory.GetFiles(temp.FullName,"*",SearchOption.AllDirectories).Single();
            Check(File.ReadAllText(file)==fresh.Export(),"atomic overwrite");
            SDLocalHistory.Save(fresh,"scopeA");
            var same=New();SDLocalHistory.Load(same,"scopeA");Check(same.Learned==16,"matching scope");
            var other=New();SDLocalHistory.Load(other,"scopeB");Check(other.Learned==0,"different scene or pass");
            SDLocalHistory.Clear("scopeA");
            var empty=New();SDLocalHistory.Load(empty,"scopeA");Check(empty.Learned==0 && File.Exists(file),"clear one scope");
            UnityEngine.SystemInfo.graphicsDeviceName="another";
            var mismatch=New();SDLocalHistory.Load(mismatch);Check(mismatch.Learned==0,"different device");
            UnityEngine.SystemInfo.graphicsDeviceName="test";
            foreach(var bad in new[]{"bad",new string('a',131073)})
            {
                File.WriteAllText(file,bad);
                var broken=New();SDLocalHistory.Load(broken);
                Check(broken.Learned==0,"corrupt cache");
            }
            SDLocalHistory.Clear();
            Check(!File.Exists(file),"forget");
            Console.WriteLine("PASS "+n+" integration checks, constrained plans, fallback, TSV and project cache");
        }
        finally{temp.Delete(true);}
    }
}
