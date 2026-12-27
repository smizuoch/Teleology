#if UNITY_EDITOR && UNITY_6000_0_OR_NEWER
using System;

namespace Teleology
{
    internal static class ShaderCatalog
    {
        internal static readonly string[] Stock={
            "Standard","Standard (Specular setup)","Unlit/Color","Unlit/Texture",
            "Unlit/Transparent","Unlit/Transparent Cutout",
            "Particles/Standard Unlit","Particles/Standard Surface",
            "Skybox/6 Sided","Skybox/Cubemap","Skybox/Panoramic","Skybox/Procedural",
            "UI/Default","Sprites/Default","TextMeshPro/Distance Field","TextMeshPro/Bitmap",
            "VRChat/Mobile/Standard Lite","VRChat/Mobile/Toon Lit","VRChat/Mobile/MatCap Lit",
            "VRChat/Mobile/Particles/Additive","VRChat/Mobile/Particles/Multiply","VRChat/Mobile/Particles/Alpha Blended"
        };
        internal const string Alpha="Teleology/Unlit Transparent", Clip=Alpha+" Cutout";
        internal static bool IsAlpha(string name) => name==Alpha || name==Clip;
        internal static bool IsBuiltIn(string path) =>
            string.Equals(path,"Resources/unity_builtin_extra",StringComparison.OrdinalIgnoreCase) ||
            string.Equals(path,"Library/unity default resources",StringComparison.OrdinalIgnoreCase);
        internal static string Family(string name)
        {
            int index=Array.IndexOf(Stock,name);
            if(index>=0) return index>=16 ? "VRChat Mobile" : index>=14 ? "TextMeshPro" : "Unity";
            string s=(name??"").ToLowerInvariant();
            if(s.Contains("ltcgi") || s.Contains("poiyomi pro") || s.Contains("poiyomipro") || s.Contains("patreon")) return "対象外";
            if(s.StartsWith("teleology/")) return "Teleology";
            if(s.Contains("ltspass_") || s.Contains("liltoon") || s.StartsWith("_lil/")) return "lilToon";
            if(s.Contains("poiyomi")) return "Poiyomi";
            if(s.Contains("mochie")) return "Mochie";
            if(s.StartsWith("orl/") || s.Contains("orels1") || s.Contains("/orl/")) return "orels1";
            if(s.Contains("filamented") || s.StartsWith("filament/")) return "Filamented";
            if(s.Contains("unlitwf") || s.Contains("wf_unlit")) return "UnlitWF";
            if(s.Contains("light volume") || s.Contains("vrclv")) return "VRC Light Volumes";
            if(s.Contains("particle volume") || s.Contains("red_sim") || s.Contains("redsim")) return "RED_SIM";
            if(s.Contains("vrsl")) return "VRSL";
            if(s.Contains("audiolink")) return "AudioLink";
            if(s.Contains("arktoon") || s.Contains("emissivefreak")) return "Arktoon";
            if(s.Contains("sunao")) return "Sunao";
            if(s.StartsWith("toon/toon") || s.Contains("unitychan") || s.Contains("unity-chan") || s.Contains("uts2")) return "UTS";
            if(s.Contains("mtoon")) return "MToon";
            if(s.Contains("xstoon") || s.StartsWith("xiexe/toon")) return "XSToon";
            if(s.Contains("scss") || s.Contains("silent's cel")) return "SCSS";
            if(s.StartsWith("lit variants/") || s=="mobile/quest lite" || s.Contains("graphlit") || s.Contains("z3y")) return "Graphlit / z3y";
            if(s.Contains("neitri")) return "Neitri";
            if(s.Contains("leviant")) return "Leviant";
            if(s.StartsWith("textmeshpro/")) return "TextMeshPro";
            if(s.StartsWith("skybox/")) return "Skybox";
            if(s.StartsWith("ui/")) return "UI";
            return "Custom";
        }
        internal static bool NativeBase(string n)
        {
            switch(n)
            {
                case "Standard": case "Standard (Specular setup)":
                case "VRChat/Mobile/Standard Lite": case "VRChat/Mobile/MatCap Lit":
                case "Light Volume Samples/Light Volume PBR": case "Light Volume Samples/Light Volume PBR Cutout":
                case "Mochie/Standard": case "Mochie/Standard Mobile":
                case "orels1/Standard": case "orels1/Toon/Main": case "orels1/Toon/v2/Main":
                case "lilToon": case "Hidden/lilToonCutout": case "Hidden/lilToonLite":
                case ".poiyomi/Poiyomi Toon": case ".poiyomi/Poiyomi Toon World":
                case ".poiyomi/Old Versions/9.3/Poiyomi Toon": case ".poiyomi/Old Versions/9.3/Poiyomi Toon World":
                case "Silent/Filamented": case "Silent/Filamented (Cloth setup)":
                case "Silent/Filamented (Roughness setup)": case "Silent/Filamented (Specular setup)":
                case "VRM10/MToon10":
                case "Silent's Cel Shading/Crosstone": case "Silent's Cel Shading/Lightramp":
                case "Lit Variants/Old/Lit v2": case "Mobile/Quest Lite":
                case "Neitri/Test Grid":
                case "UnlitWF/WF_UnToon_Opaque": case "UnlitWF/WF_UnToon_TransCutout":
                    return true;
                default: return false;
            }
        }
        internal static bool Special(string keyword)
        {
            string k=(keyword??"").ToUpperInvariant();
            return k.Contains("LTCGI") || k.Contains("FUR") || k.Contains("OUTLINE") ||
                k.Contains("REFRACT") || k.Contains("DISTORT") || k.Contains("DISSOLVE") ||
                k.Contains("GRABPASS") || k.Contains("WIND") || k.Contains("TESSELL") ||
                k.Contains("DISPLACE") || k.Contains("VERTEXANIM") || k.Contains("AUDIOLINK") ||
                k.Contains("BILLBOARD") || k.Contains("GEOMETRY") || k.Contains("STENCIL") || k.Contains("SCREENSPACE");
        }
    }
}
#endif
