#if UNITY_EDITOR && UNITY_6000_0_OR_NEWER
using System;
using System.Collections.Generic;
using System.Linq;

namespace Teleology
{
    internal static class SDTrialPolicy
    {
        internal const int Native=1,Custom=2,Walls=4,Layout=8,Mesh=16,Far=32,Shader=64;
        internal readonly struct Variant
        {
            internal readonly int Mask,Rank;
            internal readonly bool Late;
            internal Variant(int mask,int rank,bool late){Mask=mask;Rank=rank;Late=late;}
            internal bool Has(int flag)=>(Mask&flag)!=0;
            public override string ToString()
            {
                var names=new List<string>();
                if(Has(Native))names.Add("既知材質");
                if(Has(Custom))names.Add("未知材質");
                if(Has(Walls)&&!Late)names.Add("遮蔽");
                if(Has(Layout))names.Add("配置 "+(Rank+1));
                if(Has(Walls)&&Late)names.Add("遮蔽");
                if(Has(Mesh))names.Add("単体");
                if(Has(Far))names.Add("遠景");
                if(Has(Shader))names.Add("遠景材質・微小物");
                return string.Join(" → ",names);
            }
        }
        internal static List<Variant> Schedule(int enabled,int count,int ranks)
        {
            if(enabled<0 || enabled>127 || count<1 || count>8 || ranks<0)throw new ArgumentOutOfRangeException();
            if(ranks==0)enabled&=~Layout;
            var result=new List<Variant>();
            void Add(int bits,int rank=0,bool late=false)
            {
                if(result.Count>=count)return;
                bits&=enabled;
                if((bits&Mesh)==0)bits&=~Far;
                if((bits&Far)==0)bits&=~Shader;
                if(bits==0 || (rank>0 && ((bits&Layout)==0 || rank>=ranks)))return;
                if(late && (bits&(Layout|Walls))!=(Layout|Walls))return;
                if(!result.Any(v=>v.Mask==bits && v.Rank==rank && v.Late==late))
                    result.Add(new Variant(bits,rank,late));
            }
            Add(enabled);
            Add(enabled,0,true);
            Add(enabled,1);
            foreach(int f in new[]{Layout,Walls,Custom,Native,Mesh,Far,Shader})
                if((enabled&f)!=0)Add(enabled&~f);
            for(int i=2;i<Math.Min(ranks,count);i++)Add(enabled,i);
            foreach(int bits in new[]{Layout|Walls,Mesh|Layout,Native|Custom,Mesh|Walls,Layout,Mesh})
                Add(bits);
            return result;
        }

        internal readonly struct Score
        {
            internal readonly double Ratio,Noise,WorstRatio;
            internal readonly int WorstView;
            internal readonly bool Valid,HardRegression;
            internal Score(double ratio,double noise,bool hard,double worst=0,int view=-1)
            {Ratio=ratio;Noise=noise;Valid=true;HardRegression=hard;WorstRatio=worst;WorstView=view;}
            internal bool Uncertain=>Noise>.35;
            internal bool Improved=>Valid && !HardRegression && !Uncertain && Ratio<1-Noise;
            internal bool Worse=>!Valid || HardRegression || Ratio>1+Noise;
            internal bool Beats(Score other)
            {
                if(!Valid || Worse)return false;
                if(!other.Valid || other.Worse)return true;
                if(Uncertain)return false;
                if(other.Uncertain)return Improved || (Ratio<=other.Ratio && Ratio<=1);
                return Ratio+Math.Max(Noise,other.Noise)<other.Ratio;
            }
        }
        internal static double Median(double[] a)
        {
            Array.Sort(a);
            return a[(a.Length-1)/2]*.5+a[a.Length/2]*.5;
        }
        static bool Ok(double v)=>v>0 && v<=60000 && double.IsFinite(v);
        internal static Score Compare(double[] a,double[] control,double[] b,double[] repeat)
        {
            if(a==null || control==null || b==null || repeat==null || a.Length<2 ||
               a.Length!=control.Length || a.Length!=b.Length || a.Length!=repeat.Length)return default;
            bool veto=false;double worst=0;int view=-1;
            var ratio=new double[a.Length];var spread=new double[a.Length];var ms=new double[a.Length];
            for(int i=0;i<a.Length;i++)
            {
                if(!Ok(a[i]) || !Ok(b[i]) || !Ok(control[i]) || !Ok(repeat[i]))return default;
                double upper=Math.Max(a[i],control[i]),lower=Math.Min(b[i],repeat[i]);
                double sustained=lower/upper;
                if(!double.IsFinite(sustained))return default;
                if(sustained>worst){worst=sustained;view=i;}
                veto|=lower-upper>Math.Max(.25,.20*upper);
                ms[i]=(a[i]+control[i])*.5;
                ratio[i]=(b[i]+repeat[i])*.5/ms[i];
                spread[i]=Math.Max(Math.Abs(a[i]-control[i]),Math.Abs(b[i]-repeat[i]))/ms[i];
                if(ratio[i]<=0 || !double.IsFinite(ratio[i]) || !double.IsFinite(spread[i]))return default;
            }
            double center=Median(ratio);if(center<=0)return default;
            for(int i=0;i<ratio.Length;i++)ratio[i]=Math.Abs(ratio[i]-center);
            double reference=Median(ms);
            double noise=Math.Max(.03,Math.Max(.08/reference,Math.Max(2*Median(spread),1.5*Median(ratio))));
            bool hard=center>1.2 && (center-1)*reference>.25;
            return double.IsFinite(noise)?new Score(center,noise,hard || veto,worst,view):default;
        }
    }
}
#endif
