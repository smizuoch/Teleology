#if UNITY_EDITOR && UNITY_6000_0_OR_NEWER
using System;
using System.IO;
using System.Text;
using UnityEngine;

namespace Teleology
{
    internal static class SDLocalHistory
    {
        static string Current(string scope)
        {
            string signature=string.Join("|",Application.unityVersion,SystemInfo.graphicsDeviceName,
                    SystemInfo.graphicsDeviceType,SystemInfo.graphicsDeviceVersion,QualitySettings.activeColorSpace,
                    QualitySettings.GetQualityLevel(),QualitySettings.antiAliasing,scope);
            return Path.Combine(Application.dataPath,"..","Library","Teleology",
                    "search-013-submit-v2-"+Hash128.Compute(signature)+".txt");
        }
        internal static void Clear(string scope="")
        {
            string path=Current(scope);
            if(File.Exists(path))File.Delete(path);
        }
        internal static string Load(SDSearchLoop loop,string scope="")
        {
            try
            {
                string path=Current(scope);
                if(!File.Exists(path))return "新規学習";
                if(new FileInfo(path).Length<=131072 && loop.Load(File.ReadAllText(path,Encoding.ASCII)))
                    return "ローカル学習を継続   既存の観測 "+loop.Learned+" 件";
            }
            catch(Exception ex){return "履歴の読込を見送り、新規学習   "+ex.Message;}
            return "履歴の形式を確認できないため新規学習";
        }
        internal static string Save(SDSearchLoop loop,string scope="")
        {
            string temp=null;
            try
            {
                string path=Current(scope);
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
                File.WriteAllText(temp,loop.Export(),Encoding.ASCII);
                if(File.Exists(path))File.Replace(temp,path,null);
                else File.Move(temp,path);
                return "ローカル学習を保存   観測 "+loop.Learned+" 件";
            }
            catch(Exception ex){return "ローカル学習の保存を見送り   "+ex.Message;}
            finally{try{if(temp!=null && File.Exists(temp))File.Delete(temp);}catch(IOException){}catch(UnauthorizedAccessException){}}
        }
    }
}
#endif
