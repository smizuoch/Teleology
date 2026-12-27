using System;
using System.Collections.Generic;
using Teleology;

static class SDSurrogateTests
{
    static int checks;
    static void Check(bool ok,string message)
    {
        if(!ok)throw new Exception(message);
        checks++;
    }
    static void Near(double a,double b)=>Check(Math.Abs(a-b)<1e-8,"mismatch "+a+" and "+b);
    static void Reject(Action bad)
    {
        try{bad();}
        catch(ArgumentException){checks++;return;}
        throw new Exception("bad argument accepted");
    }
    static void Basic()
    {
        var m=new SDSurrogate(2,3);
        var x=new[]{1.0,0.0};var y=new[]{0.0,1.0};
        Near(m.Acquisition(x,0),0);Near(m.Acquisition(x,.5),.5);
        m.Observe(x,.8,4);
        Near(m.Acquisition(x,0),.64);Near(m.Acquisition(x,1),.64+Math.Sqrt(.2));
        Near(m.Acquisition(y,1),1);
        m.Observe(y,-.8);
        Near(m.Acquisition(y,0),-.4);
        string before=m.Export();
        Reject(()=>new SDSurrogate(65,1));Reject(()=>new SDSurrogate(1,0));
        Reject(()=>m.Observe(null,1));Reject(()=>m.Observe(new double[1],0));
        Reject(()=>m.Observe(new[]{.9,1.000001},1));Reject(()=>m.Observe(x,double.NaN));
        Reject(()=>m.Observe(x,0,0));Reject(()=>m.Observe(x,0,double.PositiveInfinity));
        Reject(()=>m.Observe(x,-1,17));Reject(()=>m.Acquisition(x,double.NaN));
        Reject(()=>m.Acquisition(new[]{double.NaN,0.0},1));
        Reject(()=>m.RewardOperator(3,0));Reject(()=>m.RewardOperator(0,1.001));
        Reject(()=>m.SelectOperator(null));
        Check(m.Export()==before,"invalid arguments changed state");
    }
    struct Example
    {
        public double[] X;
        public double R,W;
    }
    static double Reference(List<Example> rows,double[] q,double exploration,double carry)
    {
        int n=q.Length;var a=new double[n,n+2];
        for(int i=0;i<n;i++){a[i,i]=1;a[i,n+1]=q[i];}
        foreach(var e in rows)for(int i=0;i<n;i++)
        {
            double scale=carry*e.W*e.X[i];
            a[i,n]+=scale*e.R;
            for(int j=0;j<n;j++)a[i,j]+=scale*e.X[j];
        }
        for(int i=0;i<n;i++)
        {
            double pivot=a[i,i];
            for(int j=i;j<n+2;j++)a[i,j]/=pivot;
            for(int k=0;k<n;k++)if(k!=i)
            {
                double t=a[k,i];
                for(int j=i;j<n+2;j++)a[k,j]-=t*a[i,j];
            }
        }
        double mean=0,v=0;
        for(int i=0;i<n;i++){mean+=q[i]*a[i,n];v+=q[i]*a[i,n+1];}
        return mean+exploration*Math.Sqrt(v);
    }
    static void Posterior()
    {
        var rng=new Random(91);
        foreach(int n in new[]{1,7,35,64})
        {
            var rows=new List<Example>();
            var m=new SDSurrogate(n,10);
            var q=new double[n];var x=new double[n];
            for(int k=0;k<600;k++)
            {
                for(int j=0;j<n;j++)
                {
                    x[j]=j==0 || k%3==0?1:2*rng.NextDouble()-1;
                    q[j]=2*rng.NextDouble()-1;
                }
                var e=new Example{X=(double[])x.Clone(),R=2*rng.NextDouble()-1,W=k%2==0?16:.1};
                rows.Add(e);if(rows.Count>128)rows.RemoveAt(0);
                m.Observe(x,e.R,e.W);
                Check(m.Count==rows.Count,"eviction count");
                x[0]=-1;
                if(k%59==0 || k==599)
                {
                    Near(m.Acquisition(q,.23),Reference(rows,q,.23,1));
                    var b=new SDSurrogate(n,10);
                    b.Observe(q,-1);
                    string data=m.Export();
                    Check(data.Length<100000 && b.TryImport(data) && b.Count==rows.Count,"carry");
                    Near(b.Acquisition(q,0),Reference(rows,q,0,.75));
                    Near(b.Acquisition(q,.38),Reference(rows,q,.38,.75));
                }
            }
        }
    }
    static void Persistence()
    {
        var m=new SDSurrogate(2,2);var x=new[]{1.0,1.0};
        m.Observe(x,.8);m.RewardOperator(1,.9);
        string good=m.Export();double old=m.Acquisition(x,.4);
        bool RejectData(string candidate)=>!m.TryImport(candidate) && good==m.Export() && old==m.Acquisition(x,.4);
        foreach(var s in new[]{null,"","?","   ",new string('Q',1000000),good+" ",good.Substring(4),
            new SDSurrogate(1,2).Export(),new SDSurrogate(2,1).Export()})Check(RejectData(s),"bad import");
        byte[] bytes=Convert.FromBase64String(good);
        for(int i=0;i<bytes.Length;i++)
        {
            bytes[i]^=1;
            Check(RejectData(Convert.ToBase64String(bytes)),"corrupt record accepted");
            bytes[i]^=1;
        }
        // Correct checksum cannot bypass validation of arm mass or examples.
        foreach(var field in new[]{(16,51.0),(24,-1.0),(32,-1.0),(40,double.NaN),(48,1.001),(56,-1.001),(64,double.PositiveInfinity),(72,0.0)})
        {
            byte[] altered=(byte[])bytes.Clone();
            Array.Copy(BitConverter.GetBytes(field.Item2),0,altered,field.Item1,8);
            uint hash=2166136261u;
            for(int j=0;j<altered.Length-4;j++)hash=unchecked((hash^altered[j])*16777619u);
            Array.Copy(BitConverter.GetBytes(hash),0,altered,altered.Length-4,4);
            Check(RejectData(Convert.ToBase64String(altered)),"non-physical record accepted");
        }
        for(int i=0;i<80;i++)Check(m.TryImport(m.Export()),"successive aging");
        Check(m.Count==0,"retire immaterial samples");
        m.Observe(x,1);Check(m.TryImport(new SDSurrogate(2,2).Export()),"empty import");
        Near(m.Acquisition(x,0),0);Near(m.Acquisition(x,1),Math.Sqrt(2));
    }
    static void Bandit()
    {
        var a=new SDSurrogate(3,5);var b=new SDSurrogate(3,5);
        var r=new Random(81);var twin=new Random(81);
        int wins=0;
        foreach(int preferred in new[]{1,3,0})
        {
            var counts=new int[5];
            for(int i=0;i<600;i++)
            {
                int arm=a.SelectOperator(r);Check(arm==b.SelectOperator(twin),"seed mismatch");
                counts[arm]++;
                double reward=arm==preferred?.96:-.8;
                a.RewardOperator(arm,reward);b.RewardOperator(arm,reward);
            }
            foreach(int c in counts)Check(c>0,"starvation");
            Check(counts[preferred]>330,"did not track reward change");
            wins+=counts[preferred];
        }
        var saved=new SDSurrogate(3,5);Check(saved.TryImport(a.Export()),"arm import");
        int selected=0;
        for(int i=0;i<100;i++)if(saved.SelectOperator(r)==0)selected++;
        Console.WriteLine("Post-import selections "+selected);Check(selected>60,"arm reward not carried");
        Console.WriteLine("Synthetic operator changes, preferred selections "+wins+" / 1800");
    }
    public static void Main()
    {
        Basic();Posterior();Persistence();Bandit();
        Console.WriteLine("PASS "+checks+" surrogate checks, posterior oracle, eviction, persistence, aging and adaptive operator selection");
    }
}
