using System;
using System.Collections.Generic;
using Teleology;
using V=Teleology.SDOccMath.V;
using Panel=Teleology.SDOccMath.Panel;

internal static class SDOccTests
{
    static readonly Random Rng=new Random(795312);
    static double R()=>2*Rng.NextDouble()-1;
    static V P(double s)=>new V(R()*s,R()*s,R()*s);
    static V Point(V ext)=>new V(R()*ext.X,R()*ext.Y,R()*ext.Z);
    static void Require(bool ok,string msg) {if(!ok) throw new Exception(msg);}
    static void Main()
    {
        V a=new V(3,-2,0),b=new V(-3,2,0),c=new V(-3,-2,0),d=new V(3,2,0);
        V eye=new V(0,0,4),obj=new V(0,0,-4),half=new V(.2,.2,.2);
        Require(SDOccMath.Quad(a,b,c,d,out Panel panel) && panel.N.Z>.99999,"rectangle");
        Require(!SDOccMath.Quad(a,b,c,c,out _) && !SDOccMath.Quad(a,b,c,d+new V(0,0,.001),out _),"folded");
        Require(!SDOccMath.Quad(a,b,c,new V(2.99,2,0),out _),"missing edge");
        Require(!SDOccMath.Triangle(a,a,d,out _) && !SDOccMath.Triangle(new V(double.NaN,0,0),a,b,out _),"invalid");
        var points=new[]{a,b,c,d,a,b};
        var edges=new Dictionary<(int,int),(int,int)>();
        var panels=new List<Panel>();
        SDOccMath.Append(points,2,0,1,edges,panels);
        Require(panels.Count==1 && panels[0].HalfU*panels[0].HalfV<3,"triangle only");
        SDOccMath.Append(points,0,3,1,edges,panels);
        Require(panels.Count==1 && panels[0].HalfU*panels[0].HalfV>5.8 && panels[0].N.Z>.999,"deduplicate");
        edges.Clear();panels.Clear();
        SDOccMath.Append(points,0,1,2,edges,panels);
        SDOccMath.Append(points,5,4,3,edges,panels);
        Require(panels.Count==2,"separate topology");
        bool Hit(V x,V y,V e)=>SDOccMath.Certify(panel,x,.4,y,e,out _);
        Require(Hit(eye,obj,half) && !Hit(obj,eye,half),"one-sided");
        Require(!Hit(eye,new V(0,0,-.1),half) && !Hit(new V(0,0,.4),obj,half),"straddles");
        Require(!Hit(eye,new V(5.6,0,-4),half) && !Hit(eye,new V(0,3.6,-4),half),"partially visible");
        Require(!Hit(eye,obj,new V(-1,1,1)) && !Hit(eye,obj,new V(0,double.NaN,0)),"bad bound");
        var flat=new Panel(default,panel.U,panel.U,panel.N,3,2);
        Require(!SDOccMath.Certify(flat,eye,.4,new V(0,6,-4),half,out _),"parallel axes erase a visible dimension");
        Require(!SDOccMath.Triangle(a,b,c,out _,12),"incorrect cached edge length");
        int triangles=0,accepted=0,rejected=0,segments=0;
        for(int n=0;n<10000;n++)
        {
            V mid=P(180);
            V x=mid+P(12),y=mid+P(12),z=mid+P(12);
            if(!SDOccMath.Triangle(x,y,z,out Panel p)) continue;
            triangles++;
            V normal=(y-x).Cross(z-x);
            double denom=normal.Dot(normal);
            Require(p.N.Dot(normal)>0,"winding");
            for(int i=0;i<4;i++)
            {
                V q=p.Center+p.U*((i&1)>0?p.HalfU:-p.HalfU)+p.T*((i&2)>0?p.HalfV:-p.HalfV);
                double u=(q-x).Cross(z-x).Dot(normal)/denom;
                double v=(y-x).Cross(q-x).Dot(normal)/denom;
                Require(Math.Abs((q-x).Dot(p.N))<1e-9 && u>0 && v>0 && u+v<1,"triangle escaped");
            }
            double radius=.05+.3*Rng.NextDouble();
            V e=p.Center+p.N*4+P(.5),o=p.Center-p.N*4+P((n&1)==0?.5:9),h=P(.5).Abs,r=new V(radius,radius,radius);
            if(!SDOccMath.Certify(p,e,radius,o,h,out float lower)) {rejected++;continue;}
            accepted++;
            for(int i=0;i<64;i++)
            {
                V from=e+Point(r),to=o+Point(h);
                double t=(p.Center-from).Dot(p.N)/(to-from).Dot(p.N);
                V q=from+(to-from)*t-p.Center;
                Require(t>=lower && t<1 && Math.Abs(q.Dot(p.U))<p.HalfU && Math.Abs(q.Dot(p.T))<p.HalfV,"ray escaped");
                segments++;
            }
        }
        Require(triangles>9500 && accepted>3500 && rejected>500,"coverage");
        Console.WriteLine($"PASS  inscribed triangles {triangles}, certified boxes {accepted}, rejected {rejected}, independent rays {segments}, escaped 0");
    }
}
