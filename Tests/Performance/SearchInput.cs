using System;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Globalization;
using Teleology;
using Item=Teleology.Spatial.Item;
using Option=Teleology.SDPortfolio.Option;
using Move=Teleology.SDLayoutCosts.Move;
using P=Teleology.SDPortfolio;
using L=Teleology.SDLayoutCosts;
class BenchTeleology {
 public static List<Option[]> Portfolio(int groups,int options,int seed){
  var rng=new Random(seed);
  return Enumerable.Range(0,groups).Select(i=>Enumerable.Range(0,options).Select(j=>new Option{
    Key=j.ToString(),Bytes=rng.Next(1024,180000),Gain=rng.Next(1,100000),ValidationGain=rng.Next(1,80000)}).ToArray()).ToList();
 }
 public static Func<L.Menu> Layout(int n,int views,int seed,int variety){
  var rng=new Random(seed);
  var items=Enumerable.Range(0,n).Select(i=>new Item(i,rng.Next(8,45),36,i%64*.25f,(i/64%32)*.5f,(i/2048)*.5f,.1f,.1f,.1f)).ToArray();
  ulong all=(1UL<<views)-1;
  var visible=items.Select(o=>variety==0?all:all>>((o.Id/8)%3*4)).ToArray();
  var pixels=items.Select(o=>Enumerable.Range(0,views).Select(i=>rng.NextDouble()*2300).ToArray()).ToArray();
  var splits=new List<Move>();
  if(variety==2)for(int i=0;i<n;i+=4)for(int j=1;j<=4;j++)splits.Add(new Move{Ids=new[]{i},Code=j,Gain=rng.Next(1,5000),Check=rng.Next(1,5000),Bytes=rng.Next(200,3000)});
  ulong Envelope(int[] ids){ ulong f=0; foreach(int id in ids)f|=visible[id];return f; }
  return ()=>L.Build(items,visible,pixels,views,Envelope,new L.Rates(1,1,1),3,24,n*350,true,splits,8,seed,3);
 }
 public static string Trace(int seed){
  var x=new SDSearchLoop(new SDSearchLoop.Context(31,8,19,4096,123456,.7,.5,.4),seed,24);
  for(int i=0;i<24;i++){
   var p=x.Next();if(p==null)break;
   x.Feedback(p,true,new SDTrialPolicy.Score(.75+(p.Plan.Mask%8)*.03,.03,false),p.Plan.Mask,3504,123456);
  }
  return x.Table+x.Export();
 }
 public static string Oracle(){
  var lines=new StringBuilder();
  for(int seed=1;seed<=105;seed++){
   var rng=new Random(seed);
   int n=seed<100?rng.Next(3,22):seed==100?94:12;
   int k=seed==100?8:rng.Next(1,seed<101?12:39);
   int opts=seed==100?8:seed==105?40:rng.Next(2,7);
   var inp=Portfolio(n,opts,seed);
   if(seed%3==0)foreach(var g in inp)foreach(var m in g){m.Bytes%=7;m.Gain%=9;m.Gain++;}
   var budget=seed%3==0?12:seed%4==0?long.MaxValue:rng.Next(n*12000,n*85000);
   foreach(var r in P.Solve(inp,budget,k))lines.AppendLine($"{seed} {r.Exact} {r.Bytes} {r.Gain:R} {r.ValidationGain:R} "+string.Join(",",r.Indices));
  }
  for(int seed=1;seed<=60;seed++){
   var rng=new Random(seed);
   int n=seed==60?2048:rng.Next(2,151);
   var menu=Layout(n,rng.Next(2,64),seed,seed%3)();
   lines.AppendLine($"{seed} {menu.Evaluated} {menu.Rejected} {menu.Test:R} {menu.Train:R} {menu.Pixels:R} {menu.Tried} {menu.Evolved} {menu.Rounds}");
   foreach(var x in menu.Layouts){
     lines.AppendLine($"{x.Method} {x.Price.Key} {x.Price.Bytes} {x.Price.Gain:R} {x.Price.ValidationGain:R}");
     foreach(var m in x.Moves)lines.AppendLine($"{m.Bytes} {m.Gain:R} {m.Check:R} {m.Code} {string.Join(",",m.Ids)}");
   }
  }
  for(int seed=0;seed<200;seed++)lines.AppendLine(Trace(seed));
  return lines.ToString();
 }
}
