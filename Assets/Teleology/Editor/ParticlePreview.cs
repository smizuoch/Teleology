#if UNITY_EDITOR && UNITY_6000_0_OR_NEWER
using System;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object=UnityEngine.Object;

namespace Teleology
{
    internal static class ParticlePreview
    {
        internal const string Dust="a94fe75bd0651fc48a7ea5cb56033429";
        internal const string Glow="68d7d60c001062a48beeb12f62ae6109";
        static GameObject Prefab(string guid)
        {
            var prefab=AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid));
            if(!prefab || !prefab.GetComponent<MeshFilter>() || !prefab.GetComponent<MeshRenderer>())
                throw new InvalidOperationException("公式 GPU Particle Volumes 1.1.0 の Prefab を確認してください。");
            return prefab;
        }

        static bool Compare(GameObject prefab,Camera cam,Texture3D atlas,string dir,StringBuilder log)
        {
            string folder=AssetDatabase.GUIDToAssetPath(AssetDatabase.CreateFolder(dir,prefab.name.Replace(" ","")));
            if(string.IsNullOrEmpty(folder)) throw new IOException("画像の保存先を作成できません。");
            var go=new GameObject("Particle test");
            Material temp=null;
            try
            {
                var mesh=prefab.GetComponent<MeshFilter>().sharedMesh;
                var src=prefab.GetComponent<MeshRenderer>().sharedMaterial;
                if(!mesh || !src) throw new InvalidOperationException("公式のメッシュと材質が必要です。");
                temp=new Material(src);
                // Density .33 masks the undefined ID 0 of the bundled seed mesh.
                temp.SetFloat("_Amplitude",0); temp.SetFloat("_VisibleAmount",.33f);
                temp.SetFloat("_Size",.035f); temp.SetFloat("_DrawDistance",6f);
                temp.SetFloat("_UseLightVolumes",1); temp.EnableKeyword("SNOW_USE_LIGHTVOLUMES");
                go.AddComponent<MeshFilter>().sharedMesh=mesh;
                var r=go.AddComponent<MeshRenderer>();
                r.sharedMaterial=temp; r.shadowCastingMode=ShadowCastingMode.Off;
                r.allowOcclusionWhenDynamic=false;
                var plan=ParticleVolumes.Scan(go.scene,go,null);
                if(plan.Count!=1) throw new InvalidOperationException(plan.Summary);
                SceneManager.MoveGameObjectToScene(go,cam.gameObject.scene);
                Color32[] Capture(string file,bool cut,bool light)
                {
                    var block=LightVolumeTest.Inputs(atlas);
                    var matrices=new Matrix4x4[128];
                    matrices[0]=Matrix4x4.Scale(Vector3.one/6f);
                    matrices[1]=Matrix4x4.TRS(new Vector3(0,0,1.5f),Quaternion.identity,new Vector3(1.6f,1.6f,3f)).inverse;
                    block.SetMatrixArray("_invWorldMatrix",matrices);
                    block.SetInteger("_volumesCount",cut ? 2 : 1);
                    block.SetInteger("_volumesIncludersCount",1);
                    block.SetFloat("_UdonLightVolumeEnabled",light ? 1 : 0);
                    r.SetPropertyBlock(block);
                    return Demo.Capture(cam,folder+"/"+file+".png");
                }
                var before=Capture("Reference",false,true);
                var cut=Capture("ReferenceMask",true,true);
                var off=Capture("ReferenceOff",false,false);
                plan.Apply(folder);
                var after=Capture("Converted",false,true);
                var masked=Capture("ConvertedMask",true,true);
                var unlit=Capture("ConvertedOff",false,false);
                int Diff(Color32[] a,Color32[] b) => Demo.Changed(a,b,2);
                int visible=before.Count(c=>c.r>5 || c.g>5 || c.b>5);
                int maskDiff=Diff(before,cut),lightDiff=Diff(before,off);
                int error=Diff(before,after)+Diff(cut,masked)+Diff(off,unlit);
                bool ok=visible>100 && maskDiff>50 && lightDiff>50 && error<=Math.Max(4,visible/1000);
                log.AppendLine($"{prefab.name}   {(ok ? "PASS" : "要確認")}   差分 {error}   除外効果 {maskDiff}   受光効果 {lightDiff}");
                Demo.ImportImages(folder);
                return ok;
            }
            finally
            {
                Object.DestroyImmediate(go);
                if(temp) Object.DestroyImmediate(temp);
            }
        }
        internal static string Run()
        {
            var src=SceneManager.GetActiveScene();
            var a=Prefab(Dust); var b=Prefab(Glow);
            string dir=DrawWindow.NewFolder("CheckParticles");
            var log=new StringBuilder();
            LightVolumeTest.Preview(src,(c,atlas)=>
            {
                c.orthographic=false;
                c.transform.SetPositionAndRotation(Vector3.zero,Quaternion.identity);
                c.nearClipPlane=.025f; c.fieldOfView=90;
                bool ok=Compare(a,c,atlas,dir,log);
                ok&=Compare(b,c,atlas,dir,log);
                log.Insert(0,"単眼の静止画   "+(ok ? "PASS" : "要確認")+"   差分は RGB で 2 階調を超えた画素数の合計\n");
                log.AppendLine(dir);
                File.WriteAllText(dir+"/Result.txt",log.ToString());
                AssetDatabase.ImportAsset(dir+"/Result.txt");
            });
            return log.ToString();
        }
    }
}
#endif
