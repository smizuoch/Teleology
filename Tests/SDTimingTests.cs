using System;
using Core=Teleology.SDTimingCore;
using Cause=Teleology.SDTimingCore.State;

internal static class SDTimingTests
{
    static int checks;
    static void Expect(bool b,string name) {checks++;if(!b)throw new Exception(name);}
    static Core.Stats Samples(double main,double render,double gpu,double wait=0,int count=240)
    {
        var d=new Core();
        for(ulong i=1;i<=(ulong)count;i++)d.Add(i,10,main,render,gpu,wait);
        return d.Finish();
    }
    static void Check(Core.Stats s,Cause expected)
    {
        var d=Core.Decide(s);
        Expect(d.Cause==expected,"state "+expected+" / "+d.Cause);
        Expect(d.Submission>=.75 && d.Submission<=1.6 && d.Pixel>=.85 && d.Pixel<=1.45 && d.Vertex==d.Pixel,"weights");
        if(expected==Cause.GPU)Expect(d.Valid && d.Pixel>1 && d.Submission<1,"gpu preference");
        else if(expected==Cause.Submission)Expect(d.Valid && d.Pixel<1 && d.Submission>1,"render preference");
        else Expect(!d.Valid && d.Submission==1 && d.Pixel==1,"neutral");
    }
    static void Main()
    {
        var gpu=Samples(3,4,9);var cpu=Samples(4,9,3);var idle=Samples(3,4,4,4);
        Check(gpu,Cause.GPU);Check(cpu,Cause.Submission);Check(idle,Cause.Capped);
        Check(Samples(9,2,4),Cause.Main);
        Check(Samples(4,5,3),Cause.Capped);
        Check(Samples(2,9,4,2),Cause.Capped);
        Check(Samples(9,8.5,4),Cause.Mixed);
        Check(Samples(5,9,8.5),Cause.Mixed);
        Check(Samples(3,7.9,8.1),Cause.Mixed);
        Check(Samples(2,3,9.5,4),Cause.GPU);
        Check(Samples(2,3,0),Cause.Insufficient);
        Check(Samples(2,3,9,0,143),Cause.Insufficient);
        Check(Samples(2,3,9,0,144),Cause.GPU);
        Check(Samples(2,3,9,0,1024),Cause.GPU);
        Check(null,Cause.Insufficient);
        var c=new Core();
        c.Add(100,10,4,8,4,0);
        c.Add(100,10,4,8,4,0);c.Add(1,10,4,8,4,0);c.Add(0,10,4,8,4,0);
        c.Add(101,10,4,10,6,0);
        var stats=c.Finish();
        Expect(stats.count==2 && stats.duplicates==2 && stats.rejected==1,"unique monotone timestamps");
        Expect(stats.gpu==5 && stats.render==9,"even median");
        var next=c.NextWindow();
        next.Add(101,10,4,10,6,0);next.Add(102,10,4,10,6,0);
        var s=next.Finish();
        Expect(s.count==1 && s.duplicates==1 && s.gpu==6,"continuity");
        foreach(double value in new[]{double.NaN,double.PositiveInfinity,double.NegativeInfinity,-1,0,1500})
        for(int j=0;j<5;j++)
        {
            if(value==0 && j==4)continue;
            var q=new Core();
            var a=new[]{10d,3,9,4,0};a[j]=value;
            q.Add(1,a[0],a[1],a[2],a[3],a[4]);
            Expect(q.Finish().count==0,"bad sample "+value+" field "+j);
        }
        for(int k=0;k<=240;k++)
        {
            var votes=new Core();
            for(int i=0;i<240;i++)votes.Add((ulong)(i+1),10,4,i<k?9:3,i<k?3:9,0);
            Check(votes.Finish(),k>=160?Cause.Submission:k<=80?Cause.GPU:Cause.Mixed);
        }
        var invalid=Samples(3,4,9);invalid.mainVotes=1;
        Check(invalid,Cause.Insufficient);
        invalid=Samples(3,4,9);invalid.gpu=double.NaN;
        Check(invalid,Cause.Insufficient);
        invalid=Samples(3,4,9);invalid.count=999;
        Check(invalid,Cause.Insufficient);
        var h=new Core.WindowGate();
        Expect(!h.Publish(cpu) && !h.Publish(gpu) && !h.Publish(cpu),"hold mixed windows");
        Expect(h.Publish(cpu) && h.Publish(cpu),"confirm then refresh");
        Expect(!h.Publish(gpu) && h.Publish(cpu),"revert transient");
        Expect(!h.Publish(gpu) && h.Publish(gpu),"switch on two");
        Expect(h.Publish(idle) && !h.Publish(gpu),"clear stale");
        Expect(h.Publish(invalid) && !h.Publish(cpu),"reset invalid");
        var random=new Random(9025);
        int mixed=0;
        for(int j=0;j<100;j++)
        {
            bool render=j%2==0;
            var q=new Core();
            for(int i=0;i<240;i++)
            {
                double total=4+random.NextDouble()*16, high=total*(.87+.1*random.NextDouble()),
                    low=total*(.1+.4*random.NextDouble());
                if(i%11==0)high=low;
                if(i%23==0)low=0;
                q.Add((ulong)i+1,total,total*.35,render?high:low,render?low:high,0);
            }
            var measured=q.Finish();
            bool agree=(render?measured.render:measured.gpu)>=.8*measured.total;
            if(!agree)mixed++;
            Check(measured,!agree?Cause.Mixed:render?Cause.Submission:Cause.GPU);
        }
        Console.WriteLine($"PASS {checks} checks with synthetic CPU/GPU timing pairs. 241 vote splits, 100 jitter windows, {mixed} neutralized for inconsistent medians.");
        foreach(var sample in new[]{cpu,gpu,idle})
        {
            var d=Core.Decide(sample);
            Console.WriteLine($"{d.Cause}   submit {d.Submission:F3}   vertex {d.Vertex:F3}   pixel {d.Pixel:F3}");
        }
    }
}
