using System;
using System.Collections.Generic;

namespace Teleology
{
    internal static class SDOccMath
    {
        internal readonly struct V
        {
            internal readonly double X,Y,Z;
            internal V(double x,double y,double z) {X=x;Y=y;Z=z;}
            public static V operator +(V a,V b)=>new V(a.X+b.X,a.Y+b.Y,a.Z+b.Z);
            public static V operator -(V a,V b)=>new V(a.X-b.X,a.Y-b.Y,a.Z-b.Z);
            public static V operator *(V a,double s)=>new V(a.X*s,a.Y*s,a.Z*s);
            internal double Dot(V b)=>X*b.X+Y*b.Y+Z*b.Z;
            internal V Cross(V b)=>new V(Y*b.Z-Z*b.Y,Z*b.X-X*b.Z,X*b.Y-Y*b.X);
            internal double Length=>Math.Sqrt(Dot(this));
            internal V Abs=>new V(Math.Abs(X),Math.Abs(Y),Math.Abs(Z));
            internal bool Valid => Math.Abs(X)<=1024 && Math.Abs(Y)<=1024 && Math.Abs(Z)<=1024;
            internal V Corner(int i)=>new V((i&1)>0?X:-X,(i&2)>0?Y:-Y,(i&4)>0?Z:-Z);
        }
        internal readonly struct Panel
        {
            internal readonly V Center,U,T,N;
            internal readonly double HalfU,HalfV;
            internal readonly bool Valid;
            internal Panel(V c,V u,V v,V n,double hu,double hv)
            {
                Center=c;U=u;T=v;N=n;HalfU=hu;HalfV=hv;
                Valid=c.Valid && hu>=.10 && hv>=.10 && hu<=150 && hv<=150 &&
                    Math.Abs(u.Dot(u)-1)<1e-8 && Math.Abs(v.Dot(v)-1)<1e-8 && Math.Abs(n.Dot(n)-1)<1e-8 &&
                    Math.Abs(u.Dot(v))<1e-8 && Math.Abs(v.Dot(n))<1e-8 && Math.Abs(u.Dot(n))<1e-8;
            }
        }
        static double Longest<T>(ref T a,ref T b,ref T c,double ab,double bc,double ca)
        {
            if(bc>ab && bc>=ca){(a,b,c)=(b,c,a);return bc;}
            if(ca>ab && ca>bc){(a,b,c)=(c,a,b);return ca;}
            return ab;
        }
        // For the longest base, the apex projects onto the base. Its half-height
        // cross-section projected back onto that base is wholly inside the face.
        internal static bool Triangle(V a,V b,V c,out Panel p,double w=0)
        {
            p=default;
            if(!a.Valid || !b.Valid || !c.Valid) return false;
            if(w==0)
            {
                double ab=(b-a).Length,bc=(c-b).Length,ca=(a-c).Length;
                w=Longest(ref a,ref b,ref c,ab,bc,ca);
            }
            if(!(w>=.48)) return false;
            V u=(b-a)*(1/w);
            double x=(c-a).Dot(u);
            if(!(x>=0 && x<=w)) return false;
            V perp=(c-a)-u*x;
            double h=perp.Length;
            if(!(h>=.48)) return false;
            V v=perp*(1/h);
            p=new Panel(a+u*(.25*w+.5*x)+v*(.25*h),u,v,u.Cross(v),.25*w-.02,.25*h-.02);
            return p.Valid;
        }
        internal static bool Quad(V a,V b,V c,V d,out Panel p)
        {
            p=default;
            if(!a.Valid || !b.Valid || !c.Valid || !d.Valid) return false;
            V ca=a-c,cb=b-c;
            double w=ca.Length,h=cb.Length;
            if(!(w>.24 && h>.24)) return false;
            V u=ca*(1/w),n=u.Cross(cb);
            double length=n.Length;
            if(length<.24) return false;
            n=n*(1/length);
            V v=n.Cross(u);
            if((cb-v*h).Length>0.00002 || (d-a-cb).Length>0.00002) return false;
            p=new Panel(c+u*(.5*w)+v*(.5*h),u,v,n,.5*w-.02,.5*h-.02);
            return p.Valid;
        }
        internal static void Append(V[] vertices,int a,int b,int c,
            Dictionary<(int,int),(int opposite,int slot)> edges,List<Panel> dst)
        {
            if((vertices[b]-vertices[a]).Cross(vertices[c]-vertices[a]).Length<.0576) return;
            double ab=(vertices[b]-vertices[a]).Length,
                   bc=(vertices[c]-vertices[b]).Length,ca=(vertices[a]-vertices[c]).Length;
            double width=Longest(ref a,ref b,ref c,ab,bc,ca);
            V u=vertices[a]-vertices[c],v0=vertices[b]-vertices[c];
            double projection=u.Dot(v0);
            bool right=projection*projection<=4.84e-10*u.Dot(u);
            if(right && edges.TryGetValue((b,a),out var old) &&
               Quad(vertices[a],vertices[b],vertices[c],vertices[old.opposite],out Panel quad))
            {
                if(old.slot>=0) dst[old.slot]=quad;else dst.Add(quad);
                edges.Remove((b,a));
                return;
            }
            bool fallback=Triangle(vertices[a],vertices[b],vertices[c],out Panel p,width);
            if(right)edges[(a,b)]=(c,fallback?dst.Count:-1);
            if(fallback)dst.Add(p);
        }
        static bool Inside(V axis,V e,V o,V r,V half,double first,double last,double limit)
        {
            double left=e.Dot(axis),right=o.Dot(axis);
            V abs=axis.Abs;
            double from=r.Dot(abs),to=half.Dot(abs);
            double start=Math.Abs((1-first)*left+first*right)+(1-first)*from+first*to;
            if(start>=limit-.00001) return false;
            double end=Math.Abs((1-last)*left+last*right)+(1-last)*from+last*to;
            return end<limit-.00001;
        }
        // For an eye E=sum alpha_i E_i and a target X=sum beta_j X_j the
        // intersection is the convex combination of 64 corner intersections
        // with weights proportional to alpha_i beta_j (a_i + b_j), where a_i
        // and b_j are the respective positive distances to the separator.
        internal static bool Certify(Panel p,V eye,double radius,V obj,V half,out float tLower)
        {
            tLower=0;
            if(!p.Valid || !eye.Valid || !obj.Valid || !half.Valid || !(radius>=.05 && radius<=4) ||
               half.X<0 || half.Y<0 || half.Z<0) return false;
            V e=eye-p.Center,o=obj-p.Center,r=new V(radius,radius,radius);
            double eyeZ=e.Dot(p.N),eyeExtent=r.Dot(p.N.Abs),a=eyeZ-eyeExtent;
            double b=-o.Dot(p.N),extent=half.Dot(p.N.Abs);
            if(!(a>.05 && b-extent>.05 && a>.08*(e.Length+r.Length) && b-extent>.08*(o.Length+half.Length))) return false;
            // Bound the projected boxes over the whole interval of intersection fractions.
            // Their support in either direction is affine in t. Borderline cases keep the corner test.
            double farEye=eyeZ+eyeExtent;
            double first=a/(a+b+extent),last=farEye/(farEye+b-extent);
            if(!Inside(p.U,e,o,r,half,first,last,p.HalfU-.015) || !Inside(p.T,e,o,r,half,first,last,p.HalfV-.015))
            {
                for(int i=0;i<8;i++)
                {
                    V from=e+r.Corner(i);
                    double z=from.Dot(p.N);
                    for(int j=0;j<8;j++)
                    {
                        V to=o+half.Corner(j);
                        double d=-to.Dot(p.N);
                        V q=(from*d+to*z)*(1/(z+d));
                        if(!(Math.Abs(q.Dot(p.U))<p.HalfU-.015 && Math.Abs(q.Dot(p.T))<p.HalfV-.015)) return false;
                    }
                }
            }
            tLower=(float)((a-.005)/(a+b+extent+.005));
            return tLower>0 && tLower<1;
        }
    }
}
