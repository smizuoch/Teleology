using System;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Globalization;
class Compare{
 static void Test(string name,Func<object> original,Func<object> current,int count=1){
  var methods=new[]{original,current};
  var clocks=new[]{new double[5],new double[5]};var mem=new long[2];
  for(int k=-1;k<5;k++){
   for(int rev=0;rev<2;rev++){
    int idx=(k+rev)&1;
    var m=methods[idx];
    GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();
    var t=Stopwatch.StartNew();long b=GC.GetAllocatedBytesForCurrentThread();object result=null;
    for(int j=0;j<count;j++)result=m();
    mem[idx]=(GC.GetAllocatedBytesForCurrentThread()-b)/count;t.Stop();
    if(k>=0)clocks[idx][k]=t.Elapsed.TotalMilliseconds/count;
    GC.KeepAlive(result);
   }
  }
  foreach(var a in clocks)Array.Sort(a);
  Console.WriteLine($"{name} {clocks[0][2]:F4} -> {clocks[1][2]:F4} ms ({clocks[0][2]/clocks[1][2]:F2}x), {mem[0]} -> {mem[1]} bytes");
 }
 static void Main(){
  var old=BenchBefore.Oracle();var current=BenchAfter.Oracle();
  if(old!=current)throw new Exception("Search output differs");
  Console.WriteLine("PASS search lines "+old.Count(c=>c=='\n'));
  var a=BenchBefore.Portfolio(2048,6,11103);
  var b=BenchAfter.Portfolio(2048,6,11103);
  Test("search-24",()=>BenchBefore.Trace(512),()=>BenchAfter.Trace(512),30);
  Test("layout-2048",BenchBefore.Layout(2048,32,213,0),BenchAfter.Layout(2048,32,213,0),2);
  Test("layout-splits-2048",BenchBefore.Layout(2048,32,213,2),BenchAfter.Layout(2048,32,213,2),2);
  Test("layout-128",BenchBefore.Layout(128,16,213,1),BenchAfter.Layout(128,16,213,1),20);
  Test("unrestricted-2048",()=>Before.SDPortfolio.Solve(a,long.MaxValue,6),()=>After.SDPortfolio.Solve(b,long.MaxValue,6),4);
  Test("constrained-2048",()=>Before.SDPortfolio.Solve(a,64L*1024*1024,6),()=>After.SDPortfolio.Solve(b,64L*1024*1024,6));
 }
}
