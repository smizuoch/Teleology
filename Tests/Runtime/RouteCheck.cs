class Target{public Mesh Mesh;}
static class AssetDatabase
{
 public static HashSet<string> folders=new HashSet<string>();
 public static string CreateFolder(string parent,string name){
  var path=parent+"/"+name;
  if(!folders.Add(path))throw new Exception("duplicate");
  return path;
 }
 public static string GUIDToAssetPath(string path)=>path;
 public static bool DeleteAsset(string path)=>folders.Remove(path);
}
static class SDAutoBuild
{
 public static string active;
 public static void Open(string path)=>active=path;
}
static class RouteCheck
{
 static void Check(bool ok,string text){if(!ok)throw new Exception(text);}
 public static void Run(){
  var x=new Mesh();var y=new Mesh();
  var items=new[]{new Target{Mesh=x},new Target{Mesh=y},new Target{Mesh=x}};
  Check(SDGeometryTrial.Slice(items,0).Select(t=>t.Mesh).SequenceEqual(new[]{x,x}),"shared split");
  Check(SDGeometryTrial.Slice(items,1).Single().Mesh==y,"unique split");
  Check(SDGeometryTrial.Slice(new[]{items[0],items[2]},0).Length==0,"redundant split");
  var r=new SDGeometryTrial();
  foreach(var test in new[]{"winner","uncertain","throw","cancel","disabled"}){
   AssetDatabase.folders.Clear();SDAutoBuild.Open("Original");
   int calls=0;
   bool Stage(string folder,string path,out string message){
    calls++;message="ok";SDAutoBuild.Open(path);
    if(test!="disabled")r.TestEligibility();
    if(test=="cancel" && calls==3)throw new OperationCanceledException();
    if(test=="throw")throw new IOException("scene");
    var ratios=new[]{.94,.8,.4,.68,.25};
    r.Record(calls*10,new Score(test=="uncertain"?.99:ratios[calls-1],.04,calls==5));
    return calls!=3;
   }
   try{
    bool ok=r.Compete("Trial","Original",Stage,new StringBuilder(),out var path,out var message);
    Check(test!="cancel","cancel swallowed");
    Check(SDAutoBuild.active==path,"wrong loaded scene");
    if(test=="winner" || test=="disabled"){
     var name=test=="winner"?"Resident":"Packed";
     Check(ok && path=="Trial/"+name+"/Trial.unity" && message.StartsWith(name),"wrong winner");
     Check(r.ChosenBytes==(test=="winner"?40:10),"winner bytes");
     Check(AssetDatabase.folders.SetEquals(new[]{"Trial/"+name}),"winner folder");
    }else Check(!ok && path=="Original" && r.ChosenBytes==0 && AssetDatabase.folders.Count==0,"rollback");
    Check(calls==(test=="disabled"?1:5),"unexpected route attempts");
   }catch(OperationCanceledException){
    Check(test=="cancel" && SDAutoBuild.active=="Original" && AssetDatabase.folders.Count==0 && r.ChosenBytes==0,"cancel rollback");
   }
  }
  Console.WriteLine("PASS route gating, uncertainty, quality veto, speed veto, exceptions, cancel rollback and atomic shared-mesh slicing");
 }
}
