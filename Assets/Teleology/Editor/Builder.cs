#if UNITY_EDITOR && UNITY_6000_0_OR_NEWER
using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Text;
using System.Runtime.InteropServices;
using Unity.Collections;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;

namespace Teleology
{
    internal sealed class Builder
    {
        readonly string dir;
        readonly Dictionary<Material,Material> native=new Dictionary<Material, Material>();
        readonly Dictionary<(Mesh,int,int),Mesh> templates=new Dictionary<(Mesh,int,int),Mesh>();
        readonly Dictionary<Mesh,Texture2D> faces=new Dictionary<Mesh,Texture2D>();
        readonly Dictionary<Mesh,Source> cache=new Dictionary<Mesh, Source>();
        readonly Dictionary<(Mesh,bool),Source> proxies=new Dictionary<(Mesh,bool),Source>();
        readonly HashSet<(Mesh,int)> texturedTemplates=new HashSet<(Mesh,int)>();
        internal long PackedBytesSaved {get;private set;}
        readonly StringBuilder log=new StringBuilder("batch\tpath\tmesh\tmaterial\tvertices\n");
        int serial;
        long savedBytes;
        Transform container, follow;
        WallData wall;
        bool baked;
        VolumeLighting lighting;
        StereoMode stereo;

        Matrix4x4 Matrix(Entry e) => follow ? follow.worldToLocalMatrix * e.R.localToWorldMatrix : e.R.localToWorldMatrix;
        Bounds LocalBox(Entry e)
        {
            if(!follow) return e.Bounds;
            var m=Matrix(e);
            var src=e.Mesh.bounds;
            var radius=src.extents;
            Vector3 half=Vector3.zero;
            for(int i=0;i<3;i++)
                for(int k=0;k<3;k++) half[i]+=Mathf.Abs(m[i,k])*radius[k];
            return new Bounds(m.MultiplyPoint3x4(src.center),half*2);
        }

        internal Builder(string dir) {this.dir=dir;}

        sealed class Source
        {
            public Vector3[] Pos,Normals;
            public Vector2[] UV;
            public int[] Idx;
            Source() {}
            internal Source Compact(bool solid)
            {
                if(Pos.Length<3 || Pos.Length>60000)return this;
                var used=new bool[Pos.Length];
                foreach(var id in Idx)used[id]=true;
                if(Array.IndexOf(used,false)>=0)return this;
                var streams=new List<byte[]>{MemoryMarshal.AsBytes(Pos.AsSpan()).ToArray()};
                var strides=new List<int>{12};
                if(!solid){streams.Add(MemoryMarshal.AsBytes(UV.AsSpan()).ToArray());strides.Add(8);}
                if(Normals!=null){streams.Add(MemoryMarshal.AsBytes(Normals.AsSpan()).ToArray());strides.Add(12);}
                var input=new SDMeshCore.Input{Streams=streams.ToArray(),Strides=strides.ToArray(),Indices=new[]{Idx}};
                var result=SDMeshCore.Exact(input,true);
                if(result==null || result.Source.Length<3)return this;
                T[] Remap<T>(T[] data)
                {
                    if(data==null)return null;
                    var output=new T[result.Source.Length];
                    for(int i=0;i<output.Length;i++)output[i]=data[result.Source[i]];
                    return output;
                }
                return new Source{Pos=Remap(Pos),UV=Remap(UV),Normals=Remap(Normals),Idx=result.Indices[0]};
            }
            public Source(Mesh mesh,bool lit)
            {
                using(var view=MeshUtility.AcquireReadOnlyMeshData(mesh))
                {
                    var src=view[0];
                    if(src.vertexCount!=mesh.vertexCount || src.subMeshCount!=1)
                        throw new InvalidOperationException("メッシュのデータが変化しました。");
                    using(var v=new NativeArray<Vector3>(src.vertexCount,Allocator.Temp))
                    using(var uv=new NativeArray<Vector2>(src.vertexCount,Allocator.Temp,NativeArrayOptions.ClearMemory))
                    using(var ix=new NativeArray<int>((int)mesh.GetIndexCount(0),Allocator.Temp))
                    {
                        src.GetVertices(v);
                        if(lit)
                        {
                            using(var n=new NativeArray<Vector3>(src.vertexCount,Allocator.Temp))
                            {
                                src.GetNormals(n);
                                Normals=n.ToArray();
                                for(int i=0;i<Normals.Length;i++)
                                    if(!float.IsFinite(Normals[i].sqrMagnitude) || Normals[i].sqrMagnitude<1e-12f)
                                        throw new InvalidOperationException(mesh.name+" に不正な法線があります。");
                            }
                        }
                        if(src.HasVertexAttribute(VertexAttribute.TexCoord0)) src.GetUVs(0,uv);
                        src.GetIndices(ix,0,true);
                        Pos=v.ToArray(); UV=uv.ToArray(); Idx=ix.ToArray();
                        var bounds=mesh.bounds;
                        bounds.Expand(bounds.size*.00001f+Vector3.one*.0001f);
                        for(int i=0;i<Pos.Length;i++)
                            if(!float.IsFinite(Pos[i].sqrMagnitude) || !float.IsFinite(UV[i].x) || !float.IsFinite(UV[i].y))
                                throw new InvalidOperationException(mesh.name+" の座標または UV が不正です。");
                        if(Idx.Length==0 || Idx.Length%3!=0) throw new InvalidOperationException(mesh.name+" の面数が不正です。");
                        foreach(int id in Idx)
                            if((uint)id>=(uint)Pos.Length || !bounds.Contains(Pos[id]))
                                throw new InvalidOperationException(mesh.name+" の頂点番号または境界が不正です。");
                    }
                }
            }
        }
        Source Read(Mesh m)
        {
            if(!cache.TryGetValue(m,out var s)) cache[m]=s=new Source(m,lighting!=null);
            return s;
        }
        Source ProxySource(Mesh mesh,bool solid)
        {
            var key=(mesh,solid);
            if(!proxies.TryGetValue(key,out var src))proxies[key]=src=Read(mesh).Compact(solid);
            return src;
        }
        internal sealed class ProxyMetrics
        {
            readonly Dictionary<(Mesh,bool),int> counts=new Dictionary<(Mesh,bool),int>();
            readonly bool lit;
            internal ProxyMetrics(bool lit){this.lit=lit;}
            internal int Vertices(Mesh mesh,bool solid)
            {
                if(mesh.vertexCount>60000 || mesh.GetIndexCount(0)>360000)return mesh.vertexCount;
                var key=(mesh,solid);
                if(!counts.TryGetValue(key,out int count))
                    counts[key]=count=new Source(mesh,lit).Compact(solid).Pos.Length;
                return count;
            }
            internal int Stride(bool solid)=>(solid?12:20)+(lit?12:0);
            internal long Packed(Entry e)=>(long)Stride(e.Solid)*Vertices(e.Mesh,e.Solid)+2L*e.I;
            internal long Resident(Entry e,bool solid)=>(lit?36L:24L)*Vertices(e.Mesh,solid)+2L*e.I;
        }
        T Save<T>(T value,string label,string ext) where T:Object
        {
            value.name=label+"_"+(++serial).ToString("D5");
            string path=dir+"/"+value.name+ext;
            if(File.Exists(path)) throw new IOException("既存アセットを上書きできません。 "+path);
            AssetDatabase.CreateAsset(value,path);
            if(AssetDatabase.LoadAssetAtPath<T>(path)!=value) throw new IOException(path);
            if(value is Mesh mesh)savedBytes=checked(savedBytes+SDMeshOptimizer.BufferBytes(mesh));
            if(value is Texture2D tex)
            {
                if(tex.format!=TextureFormat.RGBAFloat || tex.mipmapCount!=1)throw new IOException(path);
                savedBytes=checked(savedBytes+16L*tex.width*tex.height);
            }
            return value;
        }
        internal static void Record(Object o)
        {
            if(PrefabUtility.IsPartOfPrefabInstance(o))
                PrefabUtility.RecordPrefabInstancePropertyModifications(o);
            EditorUtility.SetDirty(o);
        }
        internal static void ClearStatic(GameObject go,StaticEditorFlags mask)
        {
            var before=GameObjectUtility.GetStaticEditorFlags(go);
            if((before&mask)==0) return;
            GameObjectUtility.SetStaticEditorFlags(go,before&~mask);
            Record(go);
        }

        void PrepareLive(MeshRenderer renderer)
        {
            ClearStatic(renderer.gameObject,StaticEditorFlags.BatchingStatic);
            if(baked) renderer.allowOcclusionWhenDynamic=true;
        }

        void Native(Entry[] entries)
        {
            Material original=entries[0].Mat;
            if(!native.TryGetValue(original,out var m))
            {
                m=original;
                if(!original.enableInstancing)
                {
                    m=Save(NativeMaterials.CloneInstanced(original),"Instance",".mat");
                    if(!m.enableInstancing) throw new InvalidOperationException("Instancing を有効にできません。");
                }
                native.Add(original,m);
            }
            foreach(var e in entries)
            {
                PrepareLive(e.R);
                if(m!=original) e.R.sharedMaterial=m;
                if(baked || m!=original) Record(e.R);
            }
        }

        internal static void CopyMainTexture(Material src,Material dst)
        {
            dst.SetTexture("_MainTex",src.GetTexture("_MainTex"));
            dst.SetTextureScale("_MainTex",src.GetTextureScale("_MainTex"));
            dst.SetTextureOffset("_MainTex",src.GetTextureOffset("_MainTex"));
        }

        internal static void CopyUnlit(Material src,Material dst)
        {
            if(src.shader.name=="Unlit/Color")
            {
                dst.EnableKeyword("SD_SOLID");
                dst.SetColor("_Color",src.GetColor("_Color"));
            }
            else
            {
                dst.mainTexture=src.mainTexture;
                dst.mainTextureScale=src.mainTextureScale;
                dst.mainTextureOffset=src.mainTextureOffset;
            }
        }

        internal static void SetBounds(Material m,Bounds bounds)
        {
            m.SetVector("_SDCenter",bounds.center);
            m.SetVector("_SDHalf",bounds.extents);
        }

        void VisibilityData(Material m,Entry[] entries)
        {
            SetBounds(m,entries[0].Mesh.bounds);
            if(wall==null) return;
            var box=entries[0].Bounds;
            if(wall.Pool!=null)
                foreach(var e in entries) box.Encapsulate(e.Bounds);
            wall.Apply(m,box.center);
        }

        static Texture2D NewDataTexture(int width,int height) =>
            new Texture2D(width,height,TextureFormat.RGBAFloat,false,true)
                {filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp,anisoLevel=0};

        internal static Texture2D DataTexture(int width,int height,Vector4[] data)
        {
            var tex=NewDataTexture(width,height);
            tex.SetPixelData(data,0);
            tex.Apply(false,false);
            return tex;
        }

        void SetFaces(Material m,Mesh source)
        {
            var src=Read(source);
            int count=src.Idx.Length/3;
            if(!faces.TryGetValue(source,out var tex))
            {
                int stride=lighting==null ? 4 : 6;
                int w=stride*Math.Min(Planner.FacesPerRow,count),h=(count+Planner.FacesPerRow-1)/Planner.FacesPerRow;
                tex=NewDataTexture(w,h);
                try
                {
                    var data=tex.GetRawTextureData<Vector4>();
                    for(int i=0;i<count;i++)
                    {
                        Vector4 y=default;
                        for(int k=0;k<3;k++)
                        {
                            int id=src.Idx[3*i+k];
                            var v=src.Pos[id]; var uv=src.UV[id];
                            data[stride*i+k]=new Vector4(v.x,v.y,v.z,uv.x);
                            if(lighting==null)y[k]=uv.y;
                            else
                            {
                                var n=src.Normals[id];
                                data[stride*i+3+k]=new Vector4(n.x,n.y,n.z,uv.y);
                            }
                        }
                        if(lighting==null)data[4*i+3]=y;
                    }
                    for(int i=stride*count;i<data.Length;i++)data[i]=default;
                    tex.Apply(false,false);
                }
                catch {Object.DestroyImmediate(tex);throw;}
                faces.Add(source,Save(tex,"Faces",".asset"));
            }
            m.SetTexture("_SDFaces",tex);
            m.SetFloat("_SDFaceCount",count);
        }

        Mesh Points(Entry first,int n,bool live)
        {
            var key=Planner.PointKey(first,n,live);
            if(templates.TryGetValue(key,out var mesh)) return mesh;
            int packets=key.packets;
            int total=checked(n*packets);
            if(total<1 || total>60000) throw new InvalidOperationException("点の数が範囲外です。");
            var bounds=live ? first.Mesh.bounds : new Bounds(Vector3.zero,Vector3.one*2.002f);
            var v=new Vector3[total];
            var ids=new int[total];
            var codes=new Vector3[total];
            for(int i=0;i<total;i++)
            {
                // Keep codes exact even with half-precision UV streams. Do not
                // depend on SV_VertexID or index order after build optimization.
                int packet=i%packets;
                v[i]=total==1 ? bounds.center : (i%2==0 ? bounds.min : bounds.max);
                codes[i]=new Vector3(i/packets,packet&255,packet>>8);
                ids[i]=i;
            }
            mesh=new Mesh{vertices=v};
            mesh.SetUVs(0,codes);
            mesh.SetIndices(ids,MeshTopology.Points,0,false);
            mesh.bounds=bounds;
            templates.Add(key,Save(mesh,"Packets_"+n,".asset"));
            return mesh;
        }

        void Moving(Entry[] entries,bool expand)
        {
            var shader=Shader.Find(expand ? Planner.ExpansionShader : Planner.MovingShader);
            var source=entries[0];
            var material=new Material(shader){enableInstancing=true};
            CopyUnlit(source.Mat,material);
            lighting?.Apply(material);
            VisibilityData(material,entries);
            Mesh points=null;
            if(expand)
            {
                material.EnableKeyword("SD_LOCAL");
                StereoSettings.Apply(material,stereo);
                SetFaces(material,source.Mesh);
                points=Points(source,1,true);
            }
            Save(material,expand ? "ExpansionMoving" : "Moving",".mat");
            foreach(var e in entries)
            {
                PrepareLive(e.R);
                if(expand)
                {
                    var filter=e.R.GetComponent<MeshFilter>();
                    filter.sharedMesh=points;
                    Record(filter);
                }
                e.R.sharedMaterial=material;
                Record(e.R);
            }
        }

        Mesh Template(Mesh source,int n)
        {
            var key=(source,n,0);
            if(templates.TryGetValue(key,out var mesh)) return mesh;
            var src=ProxySource(source,!texturedTemplates.Contains((source,n)));
            var v=new Vector3[src.Pos.Length*n];
            var uv=new Vector3[v.Length];
            var normals=lighting!=null ? new Vector3[v.Length] : null;
            var idx=new int[src.Idx.Length*n];
            for(int i=0;i<n;i++)
            {
                int start=src.Pos.Length*i;
                Array.Copy(src.Pos,0,v,start,src.Pos.Length);
                if(normals!=null) Array.Copy(src.Normals,0,normals,start,src.Pos.Length);
                for(int j=0;j<src.Pos.Length;j++)
                    uv[start+j]=new Vector3(src.UV[j].x,src.UV[j].y,i);
                for(int j=0;j<src.Idx.Length;j++) idx[i*src.Idx.Length+j]=start+src.Idx[j];
            }
            mesh=new Mesh { vertices=v };
            if(normals!=null) mesh.normals=normals;
            mesh.SetUVs(0,uv);
            mesh.SetTriangles(idx,0,false);
            mesh.bounds=new Bounds(Vector3.zero,Vector3.one*2.002f);
            templates.Add(key,Save(mesh,"Template_"+n,".asset"));
            return mesh;
        }

        static Vector3 Extents(Bounds b)
        {
            var c=b.center;
            var p=new Vector3(Mathf.Abs(c.x),Mathf.Abs(c.y),Mathf.Abs(c.z))*0.0000005f;
            return b.extents*1.00001f + p + Vector3.one*0.001f;
        }

        Material Table(Entry[] entries,Vector3 center,Vector3 scale,bool expand)
        {
            var records=new Vector4[4*entries.Length];
            for(int i=0;i<entries.Length;i++)
            {
                var m=Matrix(entries[i]);
                for(int k=0;k<3;k++)
                {
                    Vector4 row=m.GetRow(k);
                    row.w-=center[k];
                    records[4*i+k]=row/scale[k];
                    if(!float.IsFinite(records[4*i+k].sqrMagnitude))
                        throw new InvalidOperationException("行列テーブルの座標が範囲外です。");
                }
                records[4*i+3]=entries[i].Solid ? entries[i].Mat.GetColor("_Color") : Color.white;
            }
            var tex=DataTexture(4,entries.Length,records);
            Save(tex,"Rows",".asset");
            var shader=Shader.Find(expand ? Planner.ExpansionShader : Planner.ShaderName);
            if(!shader || !shader.isSupported || ShaderUtil.ShaderHasError(shader))
                throw new InvalidOperationException("Resident シェーダーを使用できません。");
            var result=new Material(shader);
            result.SetTexture("_Rows",tex);
            if(expand) SetFaces(result,entries[0].Mesh);
            if(entries[0].Solid) result.EnableKeyword("SD_SOLID");
            else CopyMainTexture(entries[0].Mat,result);
            lighting?.Apply(result);
            if(expand) StereoSettings.Apply(result,stereo);
            VisibilityData(result,entries);
            return Save(result,expand ? "Expansion" : "Resident",".mat");
        }

        Mesh Pack(Entry[] entries,Vector3 center)
        {
            bool solid=entries.All(e=>e.Solid);
            var sources=entries.Select(e=>ProxySource(e.Mesh,solid)).ToArray();
            var v=new Vector3[sources.Sum(s=>s.Pos.Length)];
            var uv=solid ? null : new Vector2[v.Length];
            var normals=lighting!=null ? new Vector3[v.Length] : null;
            var idx=new int[entries.Sum(e=>e.I)];
            int vi=0,ti=0;
            for(int j=0;j<entries.Length;j++)
            {
                var e=entries[j];var src=sources[j];
                var m=Matrix(e);
                m.m03-=center.x; m.m13-=center.y; m.m23-=center.z;
                for(int i=0;i<src.Pos.Length;i++)
                {
                    v[vi+i]=m.MultiplyPoint3x4(src.Pos[i]);
                    if(!float.IsFinite(v[vi+i].sqrMagnitude))
                        throw new InvalidOperationException(e.Mesh.name+" の変換先の座標が範囲外です。");
                }
                if(normals!=null)
                {
                    var it=m.inverse.transpose;
                    for(int i=0;i<src.Pos.Length;i++)
                    {
                        var n=it.MultiplyVector(src.Normals[i]);
                        if(!float.IsFinite(n.sqrMagnitude) || n.sqrMagnitude<=1e-30f)
                            throw new InvalidOperationException(e.Mesh.name+" の法線変換が不正です。");
                        normals[vi+i]=n/Mathf.Sqrt(n.sqrMagnitude);
                    }
                }
                if(uv!=null)Array.Copy(src.UV,0,uv,vi,src.UV.Length);
                foreach(var i in src.Idx) idx[ti++]=i+vi;
                vi+=src.Pos.Length;
            }
            long before=(normals==null?20L:32L)*entries.Sum(e=>e.V);
            long after=(12L+(normals==null?0:12)+(solid?0:8))*v.Length;
            PackedBytesSaved+=before-after;
            var mesh=new Mesh {vertices=v};
            if(uv!=null)mesh.uv=uv;
            if(normals!=null) mesh.normals=normals;
            mesh.SetTriangles(idx,0,true);
            return Save(mesh,"Packed",".asset");
        }

        Material LitPacked(Entry source,Mesh mesh)
        {
            var mat=new Material(Shader.Find(Planner.MovingShader));
            CopyUnlit(source.Mat,mat);
            SetBounds(mat,mesh.bounds);
            lighting.Apply(mat);
            return Save(mat,"PackedLV",".mat");
        }

        void Proxy(Batch batch,string name)
        {
            var a=batch.Items;
            if(!container)
            {
                container=new GameObject(follow ? "Teleology | Group" : "Teleology | Fixed").transform;
                if(follow) container.SetParent(follow,false);
                GameObjectUtility.SetStaticEditorFlags(container.gameObject,0);
            }
            var first=a[0].R;
            var b=LocalBox(a[0]);
            foreach(var e in a) b.Encapsulate(LocalBox(e));
            var go=new GameObject(name){layer=first.gameObject.layer};
            go.transform.SetParent(container,false);
            go.transform.localPosition=b.center;
            var filter=go.AddComponent<MeshFilter>();
            var r=go.AddComponent<MeshRenderer>();
            GameObjectUtility.SetStaticEditorFlags(go,0);
            r.renderingLayerMask=first.renderingLayerMask;
            r.allowOcclusionWhenDynamic=baked || first.allowOcclusionWhenDynamic;
            r.receiveShadows=false;
            r.shadowCastingMode=ShadowCastingMode.Off;
            r.lightProbeUsage=lighting!=null ? first.lightProbeUsage : LightProbeUsage.Off;
            if(lighting!=null)
            {
                if(a.Any(e=>e.R.lightProbeUsage!=first.lightProbeUsage || e.R.probeAnchor!=first.probeAnchor))
                    throw new InvalidOperationException("異なる Light Probe 条件は統合できません。");
                r.probeAnchor=first.probeAnchor;
            }
            r.reflectionProbeUsage=ReflectionProbeUsage.Off;
            r.motionVectorGenerationMode=MotionVectorGenerationMode.ForceNoMotion;
            if(batch.Kind==Strategy.Resident || batch.Kind==Strategy.Expansion)
            {
                go.transform.localScale=Extents(b);
                filter.sharedMesh=batch.Expanded ? Points(a[0],a.Length,false) : Template(a[0].Mesh,a.Length);
                r.sharedMaterial=Table(a,b.center,go.transform.localScale,batch.Expanded);
            }
            else
            {
                filter.sharedMesh=Pack(a,b.center);
                r.sharedMaterial=lighting==null ? a[0].Mat : LitPacked(a[0],filter.sharedMesh);
            }
            if(!filter.sharedMesh || !r.sharedMaterial) throw new InvalidOperationException("アセット参照がありません。");
            foreach(var e in a)
            {
                e.R.enabled=false; Record(e.R);
                ClearStatic(e.R.gameObject,StaticEditorFlags.BatchingStatic|StaticEditorFlags.OccludeeStatic);
            }
        }
        static string Cell(string s) => (s.Length>0 && "=+-@".IndexOf(s[0])>=0 ? "'"+s : s).Replace("\t"," ").Replace("\r"," ").Replace("\n"," ");
        static string PathOf(Transform t)
        {
            var names=new Stack<string>();
            while(t) {names.Push(Cell(t.name)+"["+t.GetSiblingIndex()+"]");t=t.parent;}
            return string.Join("/",names);
        }

        public void Run(Plan plan,bool show=true)
        {
            try
            {
                wall=plan.Wall; follow=plan.Follow; baked=plan.BakedOcclusion; lighting=plan.Lighting; stereo=plan.Stereo;
                foreach(var b in plan.Batches)
                    if(b.Kind==Strategy.Resident && !b.Items[0].Solid)
                        texturedTemplates.Add((b.Items[0].Mesh,b.Items.Length));
                int count=0;
                foreach(var b in plan.Batches)
                {
                    if(show && count%8==0 && EditorUtility.DisplayCancelableProgressBar("Teleology",
                        $"描画グループを作成中   {count} / {plan.Batches.Count}",(float)count/plan.Batches.Count))
                        throw new OperationCanceledException();
                    string name=b.Kind+"_"+(++count).ToString("D5");
                    foreach(var e in b.Items)
                    {
                        if(!e.R || !e.R.enabled || !e.Mesh || !e.Mat || e.R.sharedMaterials.Length!=1 ||
                           e.R.sharedMaterial!=e.Mat || !e.R.TryGetComponent<MeshFilter>(out var filter) ||
                           filter.sharedMesh!=e.Mesh || e.R.HasPropertyBlock() || e.R.additionalVertexStreams || e.R.enlightenVertexStream)
                            throw new InvalidOperationException("解析後に描画対象が変更されました。再解析してください。");
                        log.AppendLine($"{name}\t{PathOf(e.R.transform)}\t{Cell(e.Mesh.name)}\t{Cell(e.Mat.name)}\t{e.V}");
                    }
                    if(b.Kind==Strategy.Native) Native(b.Items);
                    else if(b.Live) Moving(b.Items,b.Expanded);
                    else Proxy(b,name);
                }
                if(savedBytes!=plan.Bytes)throw new InvalidOperationException($"生成時のデータ量が変わりました。予測 {plan.Bytes:N0} B / 保存後 {savedBytes:N0} B");
                File.WriteAllText(dir+"/Mapping.tsv",log.ToString(),Encoding.UTF8);
                AssetDatabase.ImportAsset(dir+"/Mapping.tsv");
            }
            finally {if(show) EditorUtility.ClearProgressBar();}
        }
    }
}
#endif
