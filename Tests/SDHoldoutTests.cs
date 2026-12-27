using System;
using System.Linq;
using System.Collections.Generic;
using System.Text;
using Teleology;
using UnityEngine;
namespace UnityEngine
{
    internal struct Vector3
    {
        internal System.Numerics.Vector3 v;
        internal float sqrMagnitude=>v.LengthSquared();
        internal Vector3(float x,float y,float z){v=new System.Numerics.Vector3(x,y,z);}
        public static Vector3 operator+(Vector3 a,Vector3 b)=>new Vector3{v=a.v+b.v};
        public static Vector3 operator-(Vector3 a,Vector3 b)=>new Vector3{v=a.v-b.v};
        public static Vector3 operator*(Vector3 a,float b)=>new Vector3{v=a.v*b};
    }
    internal struct Quaternion
    {
        internal System.Numerics.Quaternion q;
        internal static Quaternion Euler(float x,float y,float z)
        {
            const float d=MathF.PI/180;
            return new Quaternion{q=System.Numerics.Quaternion.CreateFromYawPitchRoll(y*d,x*d,z*d)};
        }
        public static Quaternion operator*(Quaternion a,Quaternion b)=>new Quaternion{q=a.q*b.q};
        public static Vector3 operator*(Quaternion a,Vector3 b)=>new Vector3{v=System.Numerics.Vector3.Transform(b.v,a.q)};
    }
    internal struct Pixel {internal byte r,g,b,a;}
}
namespace Teleology
{
    internal struct SDView
    {
        internal Vector3 Eye;
        internal Quaternion Rotation;
        internal string Label;
        internal int Mask;
        internal float Fov;
        internal SDView(Vector3 eye,Quaternion rot,string label,int mask=-1,float fov=72)
        {Eye=eye;Rotation=rot;Label=label;Mask=mask;Fov=fov;}
        internal SDView Offset(float m)=>new SDView(Eye+Rotation*new Vector3(m,0,0),Rotation,Label+(m<0?" L":" R"),Mask,Fov);
    }
    internal sealed class SDQuality
    {
        internal static bool SupportsHdr=true;
        internal static int Count,FailAt,Eye,Channel,Blank=-1;
        internal static readonly List<SDView> history=new List<SDView>();
        internal readonly List<SDView> Views;
        internal SDQuality(IEnumerable<SDView> v,int size)
        {
            if(size!=512)throw new Exception("resolution");
            Views=v.SelectMany(x=>new[]{x.Offset(-.032f),x.Offset(.032f)}).ToList();
        }
        internal class Frame
        {
            public Pixel[] Color=new Pixel[2];
            public float[] Depth={.5f,.5f};
            public ushort[] Linear=new ushort[8];
        }
        internal class Set {internal Frame[] Frames={new Frame(),new Frame()};}
        internal class Check {internal bool Passed;}
        internal Set Take(string label,bool hdr=false)
        {
            if(Views.Count!=2)throw new Exception("expected one pair");
            history.AddRange(Views);
            var set=new Set();
            int blank=Blank==2?Count/4%2:Blank;
            for(int i=0;i<2;i++)if(blank!=i)
                set.Frames[i].Color[1]=new Pixel{r=5,g=4,b=3,a=2};
            if(++Count==FailAt)
            {
                var frame=set.Frames[Eye];
                if(Channel==0)frame.Depth[1]=.5000001f;
                else if(hdr)frame.Linear[7]=(ushort)(Channel==1?1:0x7c00);
                else if(Channel==1)frame.Color[1].a++;
                else frame.Color[1].g++;
            }
            return set;
        }
        internal Check Compare(Set a,Set b,int profile,bool loose)
        {
            if(profile!=0 || loose)throw new Exception("inexact comparison");
            return new Check{Passed=Enumerable.Range(0,2).All(i=>a.Frames[i].Color.SequenceEqual(b.Frames[i].Color) &&
                a.Frames[i].Depth.SequenceEqual(b.Frames[i].Depth))};
        }
        internal static bool SameHdr(Set a,Set b)=>Enumerable.Range(0,2).All(i=>SDPrecision.Same(a.Frames[i].Linear,
            b.Frames[i].Linear,a.Frames[i].Depth,b.Frames[i].Depth));
    }
}
internal static class SDHoldoutTests
{
    static int checks;
    static void Check(bool v){if(!v)throw new Exception("check "+checks);checks++;}
    static void Reject(Action f){try{f();}catch(InvalidOperationException){Check(true);return;}throw new Exception("expected veto");}
    static void Reset(int fail=0,int eye=0,int channel=0)
    {
        SDQuality.history.Clear();SDQuality.Count=0;SDQuality.FailAt=fail;SDQuality.Eye=eye;SDQuality.Channel=channel;
    }
    static void Main()
    {
        SDView V(string name,float x,int mask)=>new SDView(new Vector3(x,1,4),Quaternion.Euler(-11,x,0),name,mask,78);
        var survey=new SDQuality(new[]{V("origin",1,7),V("scene",8,8),V("結合確認 test",-5,20)},512);
        SDFinalChecks Capture()=>SDFinalChecks.Capture(survey,512,V("overview",50,-1));
        var held=Capture();
        Check(held.Pairs==3 && SDQuality.Count==12);
        var h=SDQuality.history;
        Check(h[0].Mask==7 && h[8].Mask==-1 && h[16].Mask==20 && h.All(v=>v.Fov==78));
        Check(h.All(v=>survey.Views.All(x=>(v.Eye-x.Eye).sqrMagnitude>.0001f)));
        Reset();
        var log=new StringBuilder();
        Check(held.Verify(log) && SDQuality.Count==12 && log.ToString().Contains("overview"));
        for(int frame=1;frame<=12;frame++)
        for(int eye=0;eye<2;eye++)
        for(int channel=0;channel<3;channel++)
        {
            Reset(frame,eye,channel);
            Reject(()=>Capture());
            Reset(frame,eye,channel);
            Check(!held.Verify(new StringBuilder()));
        }
        Reset();
        SDQuality.SupportsHdr=false;Reject(()=>Capture());
        SDQuality.SupportsHdr=true;
        for(int i=0;i<2;i++){SDQuality.Blank=i;Reject(()=>Capture());}
        Reset();SDQuality.Blank=2;
        try{Capture();throw new Exception("no paired view with detail");}
        catch(InvalidOperationException){}
        SDQuality.Blank=-1;
        var far=V("far",1,1);far.Eye=new Vector3(1e8f,1e8f,1e8f);
        Reject(()=>SDFinalChecks.Capture(new SDQuality(new[]{far},512),512));
        Check(held.Verify(new StringBuilder()));
        Console.WriteLine($"PASS {checks} holdout assertions, injected SDR/HDR/depth faults in both eyes and all repetitions. Synthetic readback only.");
    }
}
