#if UNITY_EDITOR && UNITY_6000_0_OR_NEWER
using System;

namespace Teleology
{
    internal sealed class SDTimingCore
    {
        internal const int Capacity=240, Warmup=60, Minimum=144;
        internal enum State { Insufficient, Capped, Mixed, Main, Submission, GPU }
        [Serializable]
        internal sealed class Stats
        {
            public int count, mainVotes, submitVotes, gpuVotes, idleVotes, duplicates, rejected;
            public double total, main, render, gpu, wait;
        }
        internal readonly struct Decision
        {
            internal readonly State Cause;
            internal readonly double Submission,Vertex,Pixel;
            internal bool Valid=>Cause==State.Submission || Cause==State.GPU;
            internal Decision(State state,double submit=1,double vertex=1,double pixel=1)
            {
                Cause=state;Submission=submit;Vertex=vertex;Pixel=pixel;
            }
        }
        internal SDTimingCore NextWindow()=>new SDTimingCore{last=this.last};
        internal sealed class WindowGate
        {
            State pending,active;
            internal bool Publish(Stats stats)
            {
                var decision=Decide(stats);
                if(!decision.Valid)
                {
                    pending=active=State.Insufficient;
                    return true;
                }
                bool ready=active==decision.Cause || pending==decision.Cause;
                pending=decision.Cause;
                if(ready)active=decision.Cause;
                return ready;
            }
        }
        readonly Stats s=new Stats();
        readonly double[] elapsed=new double[Capacity], mainWork=new double[Capacity], renderWork=new double[Capacity],
            gpuWork=new double[Capacity], waiting=new double[Capacity];
        ulong last;
        static bool Time(double ms)=>ms>0 && ms<=500 && double.IsFinite(ms);
        static bool Valid(double total,double main,double render,double gpu,double wait) =>
            Time(total) && Time(main) && Time(render) && Time(gpu) && wait>=0 && wait<=total &&
            main<=total*1.2 && render<=total*1.5 && gpu<=total*2;
        // Unity FrameTiming distinguishes thread work, main-thread Present
        // wait and full frame intervals. Do not subtract wait from thread work.
        static State Classify(double total,double main,double render,double gpu,double wait)
        {
            double full=total*.8;
            if(gpu>=full && Math.Max(main,render)<full && gpu>Math.Max(main,render)*1.12)
                return State.GPU;
            if(wait>Math.Max(.5,.10*total) || Math.Max(gpu,Math.Max(main,render))<full)
                return State.Capped;
            if(gpu<full && render>=full && render>Math.Max(main,gpu)*1.12)return State.Submission;
            if(gpu<full && main>=full && main>Math.Max(render,gpu)*1.12)return State.Main;
            return State.Mixed;
        }
        internal void Add(ulong stamp,double total,double main,double render,double gpu,double wait)
        {
            if(s.count>=Capacity)return;
            if(stamp==0){s.rejected++;return;}
            if(stamp<=last){s.duplicates++;return;}
            last=stamp;
            if(!Valid(total,main,render,gpu,wait)){s.rejected++;return;}
            int i=s.count++;
            elapsed[i]=total;mainWork[i]=main;renderWork[i]=render;gpuWork[i]=gpu;waiting[i]=wait;
            switch(Classify(total,main,render,gpu,wait))
            {
                case State.Submission:s.submitVotes++;break;
                case State.GPU:s.gpuVotes++;break;
                case State.Main:s.mainVotes++;break;
                case State.Capped:s.idleVotes++;break;
            }
        }
        double Median(double[] data)
        {
            if(s.count==0)return 0;
            Array.Sort(data,0,s.count);
            return .5*(data[(s.count-1)/2]+data[s.count/2]);
        }
        internal Stats Finish()
        {
            s.total=Median(elapsed);s.main=Median(mainWork);s.render=Median(renderWork);
            s.gpu=Median(gpuWork);s.wait=Median(waiting);
            return s;
        }
        internal static Decision Decide(Stats x)
        {
            if(x==null || x.count<Minimum || x.count>Capacity ||
                x.mainVotes<0 || x.submitVotes<0 || x.gpuVotes<0 || x.idleVotes<0 ||
                (long)x.mainVotes+x.submitVotes+x.gpuVotes+x.idleVotes>x.count ||
                !Valid(x.total,x.main,x.render,x.gpu,x.wait))return new Decision(State.Insufficient);
            if(x.idleVotes*2>=x.count)return new Decision(State.Capped);
            int threshold=(2*x.count+2)/3;
            var majority=Classify(x.total,x.main,x.render,x.gpu,x.wait);
            if(x.mainVotes>=threshold && majority==State.Main)return new Decision(State.Main);
            if(x.submitVotes>=threshold && majority==State.Submission)
            {
                double gap=(x.render-Math.Max(x.main,x.gpu))/x.render;
                double k=Math.Min(1,2*gap)*x.submitVotes/Capacity;
                return new Decision(State.Submission,1+.6*k,1-.15*k,1-.15*k);
            }
            if(x.gpuVotes>=threshold && majority==State.GPU)
            {
                double gap=(x.gpu-Math.Max(x.main,x.render))/x.gpu;
                double k=Math.Min(1,2*gap)*x.gpuVotes/Capacity;
                return new Decision(State.GPU,1-.25*k,1+.45*k,1+.45*k);
            }
            return new Decision(State.Mixed);
        }
    }
}
#endif
