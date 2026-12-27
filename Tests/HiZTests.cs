// Compile with Assets/Teleology/Editor/HiZMath.cs in a .NET 8 console project.
using System;
using Teleology;
using System.IO;
using System.Numerics;
using Axis=Teleology.HiZMath.Axis;
using Pixel=Teleology.HiZMath.Pixel;

class HiZTests
{
    const int N=64;
    const float Radius=.5f;
    static Random rng=new Random(600671);
    static double R()=>2*rng.NextDouble()-1;
    static Vector3 Vector()=>new Vector3((float)R(),(float)R(),(float)R());
    static Vector3 Unit()=>Vector3.Normalize(Vector());
    static Axis AxisFrom(Vector3 a)=>new Axis(a.X,a.Y,a.Z);
    static Vector3 Direction(int face,float u,float v)
    {
        switch(face){
        case 0:return new Vector3(u,v,1);
        case 1:return new Vector3(1,v,-u);
        case 2:return new Vector3(-u,v,-1);
        case 3:return new Vector3(-1,v,u);
        case 4:return new Vector3(u,1,-v);
        default:return new Vector3(u,-1,v);
        }
    }
    static void Check(bool enabled,string s){if(!enabled) throw new Exception(s);}
    static void Main(string[] args)
    {
        var invalid=new Pixel[N*N*8];
        var nx=AxisFrom(Vector3.UnitX);var ny=AxisFrom(Vector3.UnitY);var nz=AxisFrom(Vector3.UnitZ);
        HiZMath.Stamp(invalid,N,nz,nx,nx,4,0,0,3,3,Radius);
        HiZMath.Stamp(invalid,N,nz,nx,ny,4,0,0,3,3,-.2);
        HiZMath.Stamp(invalid,N,nz,nx,ny,4,0,0,double.PositiveInfinity,3,Radius);
        Check(!Array.Exists(invalid,x=>x.Near!=0 || x.Far!=0),"invalid probe generated occlusion");
        int tested=0,effective=0,holes=0;
        var faces=new int[6];
        for(int iter=0;iter<60;iter++)
        {
            var pixels=new Pixel[N*N*8];
            var normal=iter==0?Vector3.UnitZ:Unit();
            var side=iter==0?Vector3.UnitX:Vector3.Normalize(Vector3.Cross(normal,Unit()));
            var top=Vector3.Cross(normal,side);
            float distance=iter==0?4:(float)(6+R()*3);
            float width=iter==0?3:(float)(3+R()*1.8),height=iter==0?3:(float)(3+R()*1.8);
            float x=iter==0?0:(float)R()*5,y=iter==0?0:(float)R()*5;
            HiZMath.Stamp(pixels,N,AxisFrom(normal),AxisFrom(side),AxisFrom(top),distance,x,y,width,height,Radius);
            using var file=iter==0 && args.Length>0 ? new BinaryWriter(File.Create(args[0])):null;
            for(int size=N;size>=1;size/=2)
            {
                if(file!=null) foreach(var q in pixels){file.Write(q.Near);file.Write(q.Far);}
                for(int f=0;f<6;f++) for(int j=0;j<size;j++) for(int i=0;i<size;i++)
                {
                    var p=pixels[(f/4*size+j)*4*size+f%4*size+i];
                    if(p.Near<=0){holes++;continue;}
                    faces[f]++; effective++;
                    for(int k=0;k<10;k++)
                    {
                        float a=k<4?k%2:(float)rng.NextDouble();
                        float b=k<4?k/2:(float)rng.NextDouble();
                        var ray=Direction(f,2f*(i+a)/size-1,2f*(j+b)/size-1);
                        Vector3 eye=Unit()*Radius*(k<7?1f:(float)rng.NextDouble());
                        float t=(distance-Vector3.Dot(eye,normal))/Vector3.Dot(ray,normal);
                        var point=eye+ray*t;
                        Check(t>=p.Near && t<=p.Far,"depth interval");
                        Check(Math.Abs(Vector3.Dot(point,side)-x)<width &&
                              Math.Abs(Vector3.Dot(point,top)-y)<height,"ray escaped opaque rectangle");
                        tested++;
                    }
                }
                pixels=HiZMath.Reduce(pixels,size*4,size*2);
            }
        }
        var data=new[]{new Pixel(2,3),new Pixel(1,2),new Pixel(3,4),new Pixel(5,6)};
        var merged=HiZMath.Reduce(data,2,2)[0];
        Check(merged.Near==1 && merged.Far==6,"interval union");
        for(int i=0;i<4;i++)
        {
            var saved=data[i]; data[i]=default;
            Check(HiZMath.Reduce(data,2,2)[0].Near==0,"lost opening");
            data[i]=saved;
        }
        foreach(var count in faces) Check(count>500,"missing face");
        Console.WriteLine($"PASS rays={tested}, valid cells={effective}, empty cells={holes}, faces={string.Join(",",faces)}, hole controls=4");
    }
}
