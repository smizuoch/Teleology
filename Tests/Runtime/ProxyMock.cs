using System.IO;
using System.Text;
using Score=Teleology.SDTrialPolicy.Score;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Teleology;
struct Vector2{
 public float x,y;
 public Vector2(float x,float y){this.x=x;this.y=y;}
}
struct Vector3{
 public float x,y,z;
 public Vector3(float x,float y,float z){this.x=x;this.y=y;this.z=z;}
 public static Vector3 zero=>default;
 public static Vector3 one=>new Vector3(1,1,1);
 public static Vector3 operator+(Vector3 a,Vector3 b)=>new Vector3(a.x+b.x,a.y+b.y,a.z+b.z);
 public static Vector3 operator-(Vector3 a,Vector3 b)=>new Vector3(a.x-b.x,a.y-b.y,a.z-b.z);
 public static Vector3 operator*(Vector3 a,float b)=>new Vector3(a.x*b,a.y*b,a.z*b);
 public static Vector3 operator/(Vector3 a,float b)=>new Vector3(a.x/b,a.y/b,a.z/b);
 public float sqrMagnitude=>x*x+y*y+z*z;
}
struct Bounds{
 public Vector3 center,size;
 public Bounds(Vector3 a,Vector3 b){center=a;size=b;}
 public void Expand(Vector3 x){size+=x;}
 public bool Contains(Vector3 x){var d=x-center;return Math.Abs(d.x)<=size.x*.5f&&Math.Abs(d.y)<=size.y*.5f&&Math.Abs(d.z)<=size.z*.5f;}
 public static Bounds Calc(Vector3[] v){
  var l=v[0];var h=l;
  foreach(var w in v){
   l=new Vector3(MathF.Min(l.x,w.x),MathF.Min(l.y,w.y),MathF.Min(l.z,w.z));
   h=new Vector3(MathF.Max(h.x,w.x),MathF.Max(h.y,w.y),MathF.Max(h.z,w.z));
  }
  return new Bounds((l+h)*.5f,h-l);
 }
}
struct M {
 public float m03,m13,m23,x,y,z;
 public M inverse=>new M{x=1/x,y=1/y,z=1/z};
 public M transpose=>this;
 public Vector3 MultiplyVector(Vector3 a)=>new Vector3(x*a.x,y*a.y,z*a.z);
 public Vector3 MultiplyPoint3x4(Vector3 a)=>MultiplyVector(a)+new Vector3(m03,m13,m23);
}
class Mathf {public static float Sqrt(float f)=>MathF.Sqrt(f);}
enum VertexAttribute{TexCoord0}
enum Allocator{Temp}
enum NativeArrayOptions{ClearMemory}
class NativeArray<T>:IDisposable{
 public T[] data;public NativeArray(int n,Allocator a,NativeArrayOptions b=default){data=new T[n];}
 public T[] ToArray()=>(T[])data.Clone();public void Dispose(){}
}
class Mesh{
 public string name="mesh";
 public Vector3[] vertices,normals,uv3;
 public Vector2[] uv;
 public int[] indices;
 public Bounds bounds;
 public int vertexCount=>vertices.Length;
 public int subMeshCount=>1;
 public bool HasVertexAttribute(VertexAttribute k)=>uv!=null;
 public void GetVertices(NativeArray<Vector3> v)=>vertices.CopyTo(v.data,0);
 public void GetNormals(NativeArray<Vector3> v)=>normals.CopyTo(v.data,0);
 public void GetUVs(int i,NativeArray<Vector2> v)=>uv.CopyTo(v.data,0);
 public void GetIndices(NativeArray<int> v,int sub,bool apply)=>indices.CopyTo(v.data,0);
 public int GetIndexCount(int sub)=>indices.Length;
 public void SetUVs(int i,Vector3[] x){uv3=x;}
 public void SetTriangles(int[] ix,int i,bool calculateBounds){indices=ix;if(calculateBounds)bounds=Bounds.Calc(vertices);}
}
class MeshUtility:IDisposable {
 Mesh mesh;public static MeshUtility AcquireReadOnlyMeshData(Mesh m)=>new MeshUtility{mesh=m};
 public Mesh this[int i]=>mesh;
 public void Dispose(){}
}
class Entry {public Mesh Mesh; public bool Solid;public M matrix;public int V=>Mesh.vertices.Length;public int I=>Mesh.indices.Length;}
enum LightProbeUsage{Off,BlendProbes,UseProxyVolume,CustomProvided}
enum Strategy{Resident,Packed,Expansion,Native,Moving,ExpansionMoving}
class Batch{public Strategy Kind;public Entry[] Items;}
class Plan{public List<Batch> Batches=new List<Batch>();}
