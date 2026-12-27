using System;
using System.Diagnostics;
using System.Numerics;
using System.Linq;
using System.Runtime.InteropServices;
using H=Teleology.HiZMath;
using B=Prior.HiZMath;
using O=Teleology.SDOccMath;
using A=Prior.SDOccMath;
class Speed {
 static Random random=new Random(50040);
 static float Val()=>(float)(random.NextDouble()*2-1);
 static Vector3 V()=>new Vector3(Val(),Val(),Val());
 static Vector3 Unit()=>Vector3.Normalize(V());
 static H.Axis Axis(Vector3 a)=>new H.Axis(a.X,a.Y,a.Z);
 static B.Axis Prev(Vector3 a)=>new B.Axis(a.X,a.Y,a.Z);
 static O.V D(Vector3 a)=>new O.V(a.X,a.Y,a.Z);
 static A.V E(Vector3 a)=>new A.V(a.X,a.Y,a.Z);
 static void Compare(Action a,Action b,string title,int n=7) {
   a();b();
   double[] x=new double[n],y=new double[n];
   double Time(Action fn){var w=Stopwatch.StartNew();fn();return w.Elapsed.TotalMilliseconds;}
   for(int i=0;i<n;i++){if(i%2==0){x[i]=Time(a);y[i]=Time(b);}else{y[i]=Time(b);x[i]=Time(a);}}
   Array.Sort(x);Array.Sort(y);Console.WriteLine($"{title} old {x[n/2]:F3} ms new {y[n/2]:F3} ms {x[n/2]/y[n/2]:F2}x");
 }
 static void Main(){
  long cells=0; int hits=0;
  foreach(int s in new[]{16,29,32,64,128,256}) {
   var x=new B.Pixel[s*s*8];var y=new H.Pixel[x.Length];
   for(int k=0;k<(s<=64?350:90);k++){
     Vector3 n=Unit(),a=Vector3.Normalize(Vector3.Cross(n,Unit())),b=Vector3.Cross(n,a);
     float d=4+Val()*3.7f,rx=Val()*7f,ry=Val()*6f,l=3+2.99f*Val(),h=3+2.99f*Val(),r=.5f*(1+Val());
     if(k%8==0){n=Vector3.UnitZ;a=Vector3.UnitX;b=Vector3.UnitY;}
     if(k%9==0){d=0.1f;r=0;l=h=0.15f;rx=ry=0;}
     if(k%12==0){Array.Clear(x);Array.Clear(y);}
     B.Stamp(x,s,Prev(n),Prev(a),Prev(b),d,rx,ry,l,h,r);
     H.Stamp(y,s,Axis(n),Axis(a),Axis(b),d,rx,ry,l,h,r);
     if(!MemoryMarshal.AsBytes(x.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(y.AsSpan())))throw new Exception($"diff {k} {s}");
     cells+=6*s*s;
   }
   if(s>=64){
    var points=Enumerable.Range(0,64).Select(_=>Unit()).ToArray();
    var us=points.Select(p=>Vector3.Normalize(Vector3.Cross(p,Unit()))).ToArray();
    var vs=points.Select((p,i)=>Vector3.Cross(p,us[i])).ToArray();
    Compare(()=>{Array.Clear(x);for(int i=0;i<64;i++)B.Stamp(x,s,Prev(points[i]),Prev(us[i]),Prev(vs[i]),6,i%5-2,i%7-3,2,2,.5);},
     ()=>{Array.Clear(y);for(int i=0;i<64;i++)H.Stamp(y,s,Axis(points[i]),Axis(us[i]),Axis(vs[i]),6,i%5-2,i%7-3,2,2,.5);},"HiZ "+s+" 64 walls");
   }
  }
  Console.WriteLine("PASS "+cells+" pixel comparisons");
  int count=0;
  for(int i=0;i<500000;i++){
    Vector3 n=Unit(),u=Vector3.Normalize(Vector3.Cross(n,Unit())),v=Vector3.Cross(n,u),c=V()*350;
    double hu=3+Val()*2.89,hv=2+Val()*1.89;
    var nu=D(n);nu=nu*(1/nu.Length);var uu=nu.Cross(D(v));uu=uu*(1/uu.Length);var vv=nu.Cross(uu);
    A.V Old(O.V val)=>new A.V(val.X,val.Y,val.Z);
    var p=new A.Panel(E(c),Old(uu),Old(vv),Old(nu),hu,hv);var q=new O.Panel(D(c),uu,vv,nu,hu,hv);
    if(i%3==0){p=new A.Panel(default,new A.V(1,0,0),new A.V(0,1,0),new A.V(0,0,1),hu,hv);q=new O.Panel(default,new O.V(1,0,0),new O.V(0,1,0),new O.V(0,0,1),hu,hv);c=default;n=Vector3.UnitZ;}
    var pos=c+n*(3+Val()*2)+V()*2;var obj=c-n*(4+Val()*2)+V()*2;var half=Vector3.Abs(V());var radius=.55+Val()*.5;
    bool a=A.Certify(p,E(pos),radius,E(obj),E(half),out float x);bool b=O.Certify(q,D(pos),radius,D(obj),D(half),out float y);
    if(a!=b||x!=y)throw new Exception("corner "+i);
    if(a)hits++;if(p.Valid)count++;
  }
  Console.WriteLine("PASS 500000 corner trials, valid "+count+" hidden "+hits);
  var panel=new A.Panel(default,new A.V(1,0,0),new A.V(0,1,0),new A.V(0,0,1),2,2);
  var panel1=new O.Panel(default,new O.V(1,0,0),new O.V(0,1,0),new O.V(0,0,1),2,2);
  var list=Enumerable.Range(0,100000).Select(i=>new Vector3(6*Val(),6*Val(),-5+2*Val())).ToArray();
  int xh=0,yh=0;
  Compare(()=>{xh=0;foreach(var pos in list)if(A.Certify(panel,new A.V(0,0,3),.4,E(pos),new A.V(.3,.3,.3),out _))xh++;},()=>{yh=0;foreach(var pos in list)if(O.Certify(panel1,new O.V(0,0,3),.4,D(pos),new O.V(.3,.3,.3),out _))yh++;},"Certify");
  if(xh!=yh)throw new Exception();Console.WriteLine("hidden "+yh);
 }
}
