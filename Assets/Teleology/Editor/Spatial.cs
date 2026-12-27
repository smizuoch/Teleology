using System;
using System.Collections.Generic;

namespace Teleology
{
    internal static class Spatial
    {
        internal readonly struct Item
        {
            public readonly int Id, Vertices, Indices, OriginalVertices, PackedStride;
            public long PackedBytes => (long)PackedStride*Vertices+2L*Indices;
            public readonly float X, Y, Z, Rx, Ry, Rz;
            public Item(int id, int vertices, int indices, float x, float y, float z, float rx, float ry, float rz,
                int originalVertices=0,int packedStride=20)
            {
                OriginalVertices=originalVertices==0?vertices:originalVertices; PackedStride=packedStride;
                Id=id; Vertices=vertices; Indices=indices; X=x; Y=y; Z=z; Rx=rx; Ry=ry; Rz=rz;
            }
            public float Center(int axis) => axis==0 ? X : axis==1 ? Y : Z;
            public float Radius(int axis) => axis==0 ? Rx : axis==1 ? Ry : Rz;
        }

        static Comparer<Item> ByAxis(int axis) => Comparer<Item>.Create((p,q)=>{
            int c=p.Center(axis).CompareTo(q.Center(axis));
            return c!=0 ? c : p.Id.CompareTo(q.Id);
        });
        static readonly Comparer<Item>[] Axes={ByAxis(0),ByAxis(1),ByAxis(2)};

        public static List<int[]> Partition(Item[] source, int cap, float span)
        {
            if(cap<1 || span<=0) throw new ArgumentOutOfRangeException();
            var a=(Item[])source.Clone();
            var result=new List<int[]>();
            if(a.Length>0) Split(a,0,a.Length,cap,span,result);
            return result;
        }
        static void Split(Item[] a,int start,int n,int cap,float span,List<int[]> result,int sorted=-1)
        {
            if(n==1) {result.Add(new[]{a[start].Id});return;}
            int end=start+n, axis=0;
            long v=0,t=0;
            if(n<=cap) for(int i=start;i<end;i++) {v+=a[i].Vertices;t+=a[i].Indices;}
            bool fits=n<=cap && v<=60000 && t<=360000;
            double longest=-1, maxSpan=0;
            for(int k=0;k<3;k++)
            {
                double lo=double.PositiveInfinity, hi=double.NegativeInfinity, left=lo,right=hi;
                for(int i=start;i<end;i++)
                {
                    double c=a[i].Center(k);
                    lo=Math.Min(lo,c); hi=Math.Max(hi,c);
                    if(fits)
                    {
                        double r=a[i].Radius(k);
                        left=Math.Min(left,c-r); right=Math.Max(right,c+r);
                    }
                }
                if(hi-lo>longest) {longest=hi-lo;axis=k;}
                maxSpan=Math.Max(maxSpan,right-left);
            }
            if(fits && maxSpan<=span)
            {
                var ids=new int[n];
                for(int j=0;j<n;j++) ids[j]=a[start+j].Id;
                result.Add(ids); return;
            }
            if(axis!=sorted) Array.Sort(a,start,n,Axes[axis]);
            int cut=start+n/2, guard=Math.Max(1,n/8);
            double gap=longest*0.22;
            for(int j=start+guard;j<=end-guard;j++)
            {
                double space=(double)a[j].Center(axis)-a[j].Radius(axis)-a[j-1].Center(axis)-a[j-1].Radius(axis);
                if(space>gap) {cut=j;gap=space;}
            }
            Split(a,start,cut-start,cap,span,result,axis);
            Split(a,cut,end-cut,cap,span,result,axis);
        }

        public static bool PreferTable(long template,long packed,int count,int chunks)
            => chunks>1 && template+64L*count+1024L*chunks < packed*0.75;
    }
}
