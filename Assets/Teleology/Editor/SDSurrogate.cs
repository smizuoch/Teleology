#if UNITY_EDITOR && UNITY_6000_0_OR_NEWER
using System;
using System.IO;

namespace Teleology
{
    internal sealed class SDSurrogate
    {
        const int Capacity=128;
        const uint Schema=0x31534253; // SBS1
        const double Carry=.75, Forget=.98;
        readonly int dimensions;
        static int Offset(int row)=>row*(row+1)/2;
        readonly double[][] history;
        readonly double[] precision,lower;
        readonly double[] rhs, projectedTarget, projectedQuery, pulls, returns;
        int head;
        bool dirty=true;
        internal int Count {get;private set;}

        internal SDSurrogate(int dimensions,int operators)
        {
            if(dimensions<1 || dimensions>64 || operators<1 || operators>32)throw new ArgumentOutOfRangeException();
            this.dimensions=dimensions;
            pulls=new double[operators];returns=new double[operators];
            history=new double[Capacity][];
            int entries=Offset(dimensions);
            precision=new double[entries];lower=new double[entries];
            rhs=new double[dimensions];projectedTarget=new double[dimensions];projectedQuery=new double[dimensions];
            // Independent unit Gaussian prior. Keep it even when the oldest observation expires.
            for(int i=0;i<dimensions;i++)precision[Offset(i)+i]=1;
        }
        static bool Unit(double v)=>v>=-1 && v<=1;
        bool Valid(double[] x)
        {
            if(x==null || x.Length!=dimensions)return false;
            for(int i=0;i<dimensions;i++)if(!Unit(x[i]))return false;
            return true;
        }
        void Update(double[] row,double sign)
        {
            double weight=sign*row[dimensions+1];
            for(int i=0;i<dimensions;i++)
            {
                double scaled=weight*row[i];
                rhs[i]+=scaled*row[dimensions];
                int offset=Offset(i);
                for(int j=0;j<=i;j++)precision[offset+j]+=scaled*row[j];
            }
        }
        internal void Observe(double[] features,double reward,double weight=1)
        {
            if(!Valid(features) || !Unit(reward) || !(weight>0 && weight<=16))throw new ArgumentOutOfRangeException();
            var row=history[head]??(history[head]=new double[dimensions+2]);
            if(Count==Capacity)Update(row,-1);
            else Count++;
            Array.Copy(features,row,dimensions);
            row[dimensions]=reward;row[dimensions+1]=weight;
            head=(head+1)%Capacity;
            Update(row,1);
            dirty=true;
        }

        // L L^T = I + X^T W X. Reuse L for all proposals between observations.
        void Project(double[] x,double[] result)
        {
            for(int i=0;i<dimensions;i++)
            {
                double v=x[i];
                int offset=Offset(i);
                for(int j=0;j<i;j++)v-=lower[offset+j]*result[j];
                result[i]=v/lower[offset+i];
            }
        }
        void Factor()
        {
            for(int i=0;i<dimensions;i++)
            for(int j=0;j<=i;j++)
            {
                int a=Offset(i),b=Offset(j);
                double v=precision[a+j];
                for(int k=0;k<j;k++)v-=lower[a+k]*lower[b+k];
                lower[a+j]=i==j?Math.Sqrt(v):v/lower[b+j];
            }
            Project(rhs,projectedTarget);
            dirty=false;
        }
        internal double Acquisition(double[] features,double exploration)
        {
            if(!Valid(features) || !(exploration>=0 && exploration<=16))throw new ArgumentOutOfRangeException();
            if(dirty)Factor();
            Project(features,projectedQuery);
            double mean=0,variance=0;
            for(int i=0;i<dimensions;i++)
            {
                mean+=projectedQuery[i]*projectedTarget[i];
                variance+=projectedQuery[i]*projectedQuery[i];
            }
            return mean+exploration*Math.Sqrt(variance);
        }

        internal int SelectOperator(Random random)
        {
            if(random==null)throw new ArgumentNullException(nameof(random));
            if(random.NextDouble()<.1)return random.Next(pulls.Length);
            double total=0;
            for(int i=0;i<pulls.Length;i++)total+=pulls[i];
            double log=Math.Log(1+total),optimism=.65+.45*random.NextDouble();
            int best=0,ties=0;
            double high=double.NegativeInfinity;
            for(int i=0;i<pulls.Length;i++)
            {
                double score=pulls[i]<1e-6?double.PositiveInfinity:
                    returns[i]/pulls[i]+optimism*Math.Sqrt(2*log/pulls[i]);
                if(score>high){best=i;high=score;ties=1;}
                else if(score==high && random.Next(++ties)==0)best=i;
            }
            return best;
        }
        internal void RewardOperator(int op,double reward)
        {
            if(op<0 || op>=pulls.Length || !Unit(reward))throw new ArgumentOutOfRangeException();
            for(int i=0;i<pulls.Length;i++)
            {
                pulls[i]*=Forget;returns[i]*=Forget;
            }
            pulls[op]++;returns[op]+=reward;
        }

        static uint Checksum(byte[] bytes,int length)
        {
            uint hash=2166136261u;
            for(int i=0;i<length;i++)hash=unchecked((hash^bytes[i])*16777619u);
            return hash;
        }
        int Size(int count)=>20+16*pulls.Length+8*(dimensions+2)*count;
        internal string Export()
        {
            var bytes=new byte[Size(Count)];
            using(var w=new BinaryWriter(new MemoryStream(bytes,true)))
            {
                w.Write(Schema);w.Write(dimensions);w.Write(pulls.Length);w.Write(Count);
                for(int i=0;i<pulls.Length;i++){w.Write(pulls[i]);w.Write(returns[i]);}
                for(int i=0;i<Count;i++)
                    foreach(double value in history[(head+Capacity-Count+i)%Capacity])w.Write(value);
                w.Write(Checksum(bytes,bytes.Length-4));
            }
            return Convert.ToBase64String(bytes);
        }
        internal bool TryImport(string data)
        {
            if(string.IsNullOrEmpty(data) || data.Length>4*((Size(Capacity)+2)/3))return false;
            byte[] bytes;
            try{bytes=Convert.FromBase64String(data);}
            catch(FormatException){return false;}
            if(bytes.Length<Size(0) || Convert.ToBase64String(bytes)!=data)return false;
            using(var r=new BinaryReader(new MemoryStream(bytes,false)))
            {
                if(r.ReadUInt32()!=Schema || r.ReadInt32()!=dimensions || r.ReadInt32()!=pulls.Length)return false;
                int count=r.ReadInt32();
                if(count<0 || count>Capacity || bytes.Length!=Size(count))return false;
                double total=0;
                for(int i=0;i<pulls.Length;i++)
                {
                    double n=r.ReadDouble(),sum=r.ReadDouble();
                    if(!(n>=0 && Math.Abs(sum)<=n))return false;
                    total+=n;
                }
                if(total>1/(1-Forget)+1e-6)return false;
                for(int i=0;i<count;i++)
                {
                    for(int j=0;j<=dimensions;j++)if(!Unit(r.ReadDouble()))return false;
                    double w=r.ReadDouble();
                    if(!(w>0 && w<=16))return false;
                }
                if(r.ReadUInt32()!=Checksum(bytes,bytes.Length-4))return false;

                r.BaseStream.Position=16;
                for(int i=0;i<pulls.Length;i++)
                {
                    pulls[i]=Carry*r.ReadDouble();returns[i]=Carry*r.ReadDouble();
                }
                Array.Clear(precision,0,precision.Length);
                Array.Clear(rhs,0,rhs.Length);
                for(int i=0;i<dimensions;i++)precision[Offset(i)+i]=1;
                head=Count=0;dirty=true;
                var x=new double[dimensions];
                for(int i=0;i<count;i++)
                {
                    for(int j=0;j<dimensions;j++)x[j]=r.ReadDouble();
                    double reward=r.ReadDouble(),weight=Carry*r.ReadDouble();
                    if(weight>=1e-8)Observe(x,reward,weight);
                }
                return true;
            }
        }
    }
}
#endif
