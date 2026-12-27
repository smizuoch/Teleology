using System;
using System.Runtime.InteropServices;

namespace Teleology
{
    internal static class HiZMath
    {
        [StructLayout(LayoutKind.Sequential)]
        internal struct Pixel
        {
            public float Near,Far;
            public Pixel(float near,float far) {Near=near; Far=far;}
        }

        internal static Pixel[] Join(Pixel[][] layers,int size)
        {
            if(layers.Length<1 || layers.Length>4 || size<1 || size>256 || (size&(size-1))!=0)
                throw new ArgumentOutOfRangeException(nameof(size));
            int width=4*size,height=2*size;
            foreach(var layer in layers)
                if(layer.Length!=width*height)throw new ArgumentException(nameof(layers));
            if(layers.Length==1)return layers[0];
            var atlas=new Pixel[4*width*height];
            for(int slot=0;slot<layers.Length;slot++)
                for(int row=0;row<height;row++)
                    Array.Copy(layers[slot],row*width,atlas,
                        ((slot>>1)*height+row)*2*width+(slot&1)*width,width);
            return atlas;
        }

        internal readonly struct Axis
        {
            readonly double x,y,z;
            internal Axis(double x,double y,double z) {this.x=x;this.y=y;this.z=z;}
            internal double Dot(Axis a)=>x*a.x+y*a.y+z*a.z;
            internal Axis ForFace(int face)
            {
                switch(face)
                {
                    case 0:return this;
                    case 1:return new Axis(-z,y,x);
                    case 2:return new Axis(-x,y,-z);
                    case 3:return new Axis(z,y,-x);
                    case 4:return new Axis(x,-z,y);
                    case 5:return new Axis(x,z,-y);
                    default:throw new ArgumentOutOfRangeException(nameof(face));
                }
            }
            internal void Range(double u,double v,double half,out double low,out double high)
            {
                double middle=u*x+v*y+z;
                double radius=half*(Math.Abs(x)+Math.Abs(y));
                low=middle-radius;high=middle+radius;
            }
            internal bool Overlaps(double u,double v,double half,double minDepth,double maxDepth,double offset,double limit)
            {
                Range(u,v,half,out double a,out double b);
                return (a<0?a*maxDepth:a*minDepth)<offset+limit && (b<0?b*minDepth:b*maxDepth)>offset-limit;
            }
            internal bool Fits(double u,double v,double half,double near,double far,double offset,double limit)
            {
                Range(u,v,half,out double a,out double b);
                return (a<0?a*far:a*near)>offset-limit && (b<0?b*near:b*far)<offset+limit;
            }
        }

        // The normal points away from the probe. The camera is restricted to a ball.
        // Independent bounds on each axis enclose all translations in that ball.
        internal static void Stamp(Pixel[] pixels,int size,Axis n,Axis u,Axis v,
            double plane,double offsetU,double offsetV,double width,double height,double radius)
        {
            if(!(radius>=0 && radius<=4 && width>0 && width<=150 && height>0 && height<=150 &&
                Math.Abs(n.Dot(n)-1)<1e-5 && Math.Abs(u.Dot(u)-1)<1e-5 && Math.Abs(v.Dot(v)-1)<1e-5 &&
                Math.Abs(u.Dot(v))<1e-5 && Math.Abs(n.Dot(u))<1e-5 && Math.Abs(n.Dot(v))<1e-5)) return;
            double margin=radius+0.015;
            double l=width-margin,t=height-margin;
            if(plane<=margin || l<=0 || t<=0) return;
            double half=1.0/size;
            for(int face=0;face<6;face++)
            {
                Axis normal=n.ForFace(face),right=u.ForFace(face),up=v.ForFace(face);
                normal.Range(0,0,1,out _,out double max);
                if(max<=0) continue;
                int start=(face/4)*size*4*size+(face%4)*size;
                int tile=size>=128 ? 16 : 8;
                for(int y0=0;y0<size;y0+=tile) for(int x0=0;x0<size;x0+=tile)
                {
                    // Every accepted pixel must also project its center inside the panel.
                    double tx=(2*x0+tile)*half-1,ty=(2*y0+tile)*half-1,span=tile*half+1e-12;
                    normal.Range(tx,ty,span,out double low,out double high);
                    if(high<=.00001) continue;
                    double minDepth=plane/high,maxDepth=plane/Math.Max(.00001,low);
                    if(!right.Overlaps(tx,ty,span,minDepth,maxDepth,offsetU,l) ||
                       !up.Overlaps(tx,ty,span,minDepth,maxDepth,offsetV,t)) continue;
                    int x1=Math.Min(size,x0+tile),y1=Math.Min(size,y0+tile);
                    for(int y=y0;y<y1;y++) for(int x=x0;x<x1;x++)
                    {
                        double px=(2*x+1)*half-1,py=(2*y+1)*half-1;
                        normal.Range(px,py,half,out double a,out double b);
                        if(a<=0.00001) continue;
                        double near=(plane-margin)/b,far=(plane+margin)/a;
                        int id=start+y*size*4+x;
                        if(near<0.015 || far>=4096 || (pixels[id].Far>0 && pixels[id].Far<=far)) continue;
                        if(!right.Fits(px,py,half,near,far,offsetU,l) ||
                           !up.Fits(px,py,half,near,far,offsetV,t)) continue;
                        pixels[id]=new Pixel((float)(near-.002),(float)(far+.002));
                    }
                }
            }
        }
        internal static Pixel[] Reduce(Pixel[] src,int width,int height)
        {
            int w=Math.Max(1,width/2),h=Math.Max(1,height/2);
            var dst=new Pixel[w*h];
            if(width<2 || height<2) return dst;
            for(int y=0;y<h;y++) for(int x=0;x<w;x++)
            {
                int i=2*(y*width+x);
                Pixel a=src[i],b=src[i+1],c=src[i+width],d=src[i+width+1];
                float near=Math.Min(Math.Min(a.Near,b.Near),Math.Min(c.Near,d.Near));
                if(near>0) dst[y*w+x]=new Pixel(near,Math.Max(Math.Max(a.Far,b.Far),Math.Max(c.Far,d.Far)));
            }
            return dst;
        }
    }
}
