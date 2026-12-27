class Test {
 static int batches,refs,templates,packs,warn;
 static long oldVert,newVert,totalOld,totalNew;
 static Random r=new Random(272311);
 static float F()=>(float)(r.NextDouble()*16-8);
 static Vector3 V()=>new Vector3(F(),F(),F());
 static void Check(bool ok,string why){ if(!ok)throw new Exception(why); }
 static bool Same<T>(T a,T b)where T:unmanaged{
  return MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref a,1)).SequenceEqual(MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref b,1)));
 }
 static Mesh Make(int n,int mode,bool unused=false){
  var m=new Mesh{vertices=new Vector3[n],normals=new Vector3[n],uv=mode==5?null:new Vector2[n]};
  int unique=mode==6?1:Math.Max(3,n/4);
  for(int i=0;i<n;i++){
   m.vertices[i]=i<unique || mode==4 ? V() : m.vertices[i%unique];
   m.normals[i]=i<unique || mode==2||mode==3 ? V() : m.normals[i%unique];
   if(m.uv!=null)m.uv[i]=i<unique || mode==1||mode==3 ? new Vector2(F(),F()) : m.uv[i%unique];
  }
  int ids=n-(unused?1:0);
  m.indices=Enumerable.Range(0,ids*3).Select(i=>i%ids).OrderBy(_=>r.Next()).ToArray();
  m.bounds=Bounds.Calc(m.vertices);return m;
 }
 static Entry E(Mesh m,bool solid)=>new Entry{Mesh=m,Solid=solid,matrix=new M{x=1+MathF.Abs(F()),y=1+MathF.Abs(F()),z=1+MathF.Abs(F()),m03=F(),m13=F(),m23=F()}};
 static void Compare(Mesh a,Mesh b,bool solid,bool lit,bool tpl,bool sameSize){
  Check(a.indices.Length==b.indices.Length,"index length");
  Check(b.vertexCount<=a.vertexCount&&(!sameSize||a.vertexCount==b.vertexCount),"vertex count");
  Check(Same(a.bounds,b.bounds),"bounds");
  Check((a.normals!=null)==lit&&(b.normals!=null)==lit,"normal stream");
  if(!tpl)Check((b.uv==null)==solid,"uv stream");
  for(int i=0;i<a.indices.Length;i++){
   int x=a.indices[i],y=b.indices[i];
   Check(Same(a.vertices[x],b.vertices[y]),"position");
   if(lit)Check(Same(a.normals[x],b.normals[y]),"normal");
   if(tpl) {
    Check(Same(a.uv3[x].z,b.uv3[y].z),"instance id");
    if(!solid)Check(Same(a.uv3[x],b.uv3[y]),"texture uv3");
   }else if(!solid)Check(Same(a.uv[x],b.uv[y]),"texture uv2");
   refs++;
  }
  oldVert+=a.vertexCount;newVert+=b.vertexCount;
  ++batches;
 }
 static void TestBatch(int n,int mode,bool lit,bool solid,bool shared,bool unused){
   var x=new Before();var y=new After();
   if(lit)x.lighting=y.lighting=new object();
   var mesh=Make(n,mode,unused);
   int copies=n>4096?1:1+r.Next(9);
   var group=Enumerable.Range(0,copies).Select(i=>E(mesh,solid)).ToArray();
   var other=Enumerable.Range(0,copies).Select(i=>E(mesh,!solid)).ToArray();
   var plan=new Plan();plan.Batches.Add(new Batch{Items=group,Kind=Strategy.Resident});
   if(shared)plan.Batches.Add(new Batch{Items=other,Kind=Strategy.Resident});
   x.Setup(plan);y.Setup(plan);
   var metrics=new After.ProxyMetrics(lit);
   foreach(var b in plan.Batches){
    var a1=x.Template(mesh,copies);var b1=y.Template(mesh,copies);
    Compare(a1,b1,b.Items[0].Solid,lit,true,unused||mode==6);templates++;
    Check(ReferenceEquals(b1,y.Template(mesh,copies)),"template cache");
    Check(metrics.Resident(group[0],solid&&!shared)*copies==b1.vertexCount*(lit?36L:24L)+2L*b1.indices.Length,"resident compact preflight");
   }
   foreach(var g in new []{group,other}){
    if(n<4000&&g.Length>1)g[0].Mesh=Make(24,mode);
    var c=V(); long before=y.PackedBytesSaved;
    var p=x.Pack(g,c);var q=y.Pack(g,c);
    Compare(p,q,g[0].Solid,lit,false,false);packs++;
    long a=p.vertexCount*(12+(lit?12:0)+(p.uv==null?0:8)),b=q.vertexCount*(12+(lit?12:0)+(q.uv==null?0:8));
    Check(g.Sum(e=>e.V)*(lit?32L:20L)-b==y.PackedBytesSaved-before,"accounting mismatch");
    Check(g.Sum(metrics.Packed)==b+2L*q.indices.Length,"packed compact preflight");
    totalOld+=a;totalNew+=b;
   }
 }
 static void Invalid(){
  foreach(bool lit in new[]{false,true})foreach(int fail in new[]{0,1,2,3,4}){
   var mesh=Make(24,0);
   if(fail==0)mesh.vertices[3].x=float.NaN;
   if(fail==1)mesh.uv[9].x=float.PositiveInfinity;
   if(fail==2)mesh.indices[6]=25;
   if(fail==3)mesh.bounds=new Bounds(default,default);
   if(fail==4)mesh.normals[7]=default;
   var x=new Before();var y=new After();
   if(lit)x.lighting=y.lighting=new object();
   bool a=false,b=false;
   try{x.Template(mesh,1);}catch(InvalidOperationException){a=true;}
   try{y.Template(mesh,1);}catch(InvalidOperationException){b=true;}
   Check(a==b&&a==(lit||fail!=4),"invalid accepted");warn++;
  }
 }
 static void Main(){
  foreach(bool lit in new[]{false,true})foreach(bool solid in new[]{false,true})foreach(bool share in new[]{false,true})for(int mode=0;mode<7;mode++){
    for(int i=0;i<12;i++)TestBatch(i==0?3:i==1?24:r.Next(3,310),mode,lit,solid,share,i%5==2);
  }
  TestBatch(30000,0,true,true,true,false);
  TestBatch(30000,1,false,true,false,false);
  Invalid();
  Console.WriteLine($"PASS {templates} resident templates, {packs} packed, {batches} total, {refs} indexed corners, {warn} safety checks");
  Console.WriteLine($"Vertex references {oldVert} -> {newVert}; packet bytes {totalOld} -> {totalNew}");
  CubeTest();
  StorageTest();
  RouteCheck.Run();
  foreach(bool samples in new[]{false,true})
  foreach(bool field in new[]{false,true})
  foreach(bool anchor in new[]{false,true}){
    Check(Planner.Probes(LightProbeUsage.Off,samples,field,anchor)==Planner.ProbePath.Group,"disabled probe");
    Check(Planner.Probes(LightProbeUsage.BlendProbes,samples,field,anchor)==
          (samples&&field&&!anchor?Planner.ProbePath.Individual:Planner.ProbePath.Group),"unanchored or explicit common sample");
    foreach(var mode in new[]{LightProbeUsage.UseProxyVolume,LightProbeUsage.CustomProvided})
      Check(Planner.Probes(mode,samples,field,anchor)==(samples?Planner.ProbePath.Preserve:Planner.ProbePath.Group),"unsupported SH source");
  }
  Console.WriteLine("PASS 32 probe source, field and anchor policy cases");
 }
 static void StorageTest(){
  foreach(bool lit in new[]{false,true})foreach(bool solidFirst in new[]{false,true}){
   var source=Cube();
   var first=Enumerable.Range(0,8).Select(_=>E(source,solidFirst)).ToArray();
   var second=Enumerable.Range(0,8).Select(_=>E(source,!solidFirst)).ToArray();
   var storage=new Planner.Storage(lit);
   long resident=storage.Charge(Strategy.Resident,first,true);
   long extra=storage.Charge(Strategy.Resident,second,false);
   Check(storage.Charge(Strategy.Resident,second,false)==extra,"preview changed templates");
   Check(storage.Charge(Strategy.Resident,second,true)==extra,"upgrade changed cost");
   Check(resident+extra==8*((lit?24:16)*(lit?36:24)+72)+2*8*64,"solid/textured template upgrade");
   Check(storage.Charge(Strategy.Resident,first,true)==8*64,"resident template reuse");
   long faces=(lit?96L:64L)*12;
   Check(storage.Charge(Strategy.Expansion,first,true)==26*8+8*64+faces,"fixed packets");
   Check(storage.Charge(Strategy.Expansion,second,true)==8*64,"fixed packets and faces reused");
   Check(storage.Charge(Strategy.ExpansionMoving,first,true)==26,"independent moving points, shared faces");
   Check(storage.Charge(Strategy.ExpansionMoving,second,true)==0,"moving reuse");
   var other=Cube();foreach(var e in first)e.Mesh=other;
   Check(storage.Charge(Strategy.Expansion,first,true)==8*64+faces,"shared fixed points, new faces");
   Check(storage.Charge(Strategy.ExpansionMoving,first,true)==26,"moving bounds cannot be shared");
   Check(storage.Charge(Strategy.Moving,first,true)==0&&storage.Charge(Strategy.Native,first,true)==0,"no proxy");
   var padded=Make(65,0);
   var many=Enumerable.Range(0,4).Select(_=>E(padded,solidFirst)).ToArray();
   Check(storage.Charge(Strategy.Expansion,many,true)==26*6*4+4*64+(lit?96:64)*128,"partial row padding");
  }
  Console.WriteLine("PASS template upgrades, fixed/moving packet sharing, face padding and preflight byte counts");
 }
 static Mesh Cube(){
  var mesh=new Mesh{vertices=new Vector3[24],normals=new Vector3[24],uv=new Vector2[24],indices=new int[36]};
  for(int f=0;f<6;f++){
   float sign=(f&1)==0?1:-1;
   for(int t=0;t<4;t++){
    float x=(t&1)==0?-1:1,y=(t&2)==0?-1:1;
    mesh.vertices[f*4+t]=(f<2?new Vector3(sign,x,y):f<4?new Vector3(x,sign,y):new Vector3(x,y,sign))*.5f;
    mesh.normals[f*4+t]=f<2?new Vector3(sign,0,0):f<4?new Vector3(0,sign,0):new Vector3(0,0,sign);
    mesh.uv[f*4+t]=new Vector2((x+1)*.5f,(y+1)*.5f);
   }
   int i=0;foreach(int k in new[]{0,1,2,2,1,3})mesh.indices[f*6+i++]=4*f+k;
  }
  mesh.bounds=Bounds.Calc(mesh.vertices);
  return mesh;
 }
 static void CubeTest(){
  refs=0;
  var cube=Cube();
  foreach(var lit in new[]{false,true})foreach(var solid in new[]{false,true}){
   var entries=Enumerable.Range(0,256).Select(i=>E(cube,solid)).ToArray();
   var x=new Before();var y=new After();
   if(lit)x.lighting=y.lighting=new object();
   var plan=new Plan{Batches=new List<Batch>{new Batch{Kind=Strategy.Resident,Items=entries}}};
   x.Setup(plan);y.Setup(plan);
   var a=x.Template(cube,256);var b=y.Template(cube,256);
   Compare(a,b,solid,lit,true,false);
   Console.WriteLine($"Resident cube x256 lit={lit} solid={solid} vertices {a.vertexCount}->{b.vertexCount}, index count {b.indices.Length}");
   var c=x.Pack(entries,Vector3.zero);var d=y.Pack(entries,Vector3.zero);
   Compare(c,d,solid,lit,false,false);
   int expected=lit?6144:solid?2048:4096;
   Check(b.vertexCount==expected && d.vertexCount==expected && d.indices.Length==9216,"cube output");
   Console.WriteLine($"Packed cube x256 lit={lit} solid={solid} vertices {c.vertexCount}->{d.vertexCount}, index count {d.indices.Length}, vertex bytes {c.vertexCount*((lit?24:12)+(c.uv==null?0:8))}->{d.vertexCount*((lit?24:12)+(solid?0:8))}");
  }
  Console.WriteLine("PASS cube corners "+refs);
 }
}
