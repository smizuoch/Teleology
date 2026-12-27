#if UNITY_EDITOR && UNITY_6000_0_OR_NEWER
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Teleology
{
    internal static class SDShaderRules
    {
        const RegexOptions Flags=RegexOptions.CultureInvariant|RegexOptions.IgnoreCase|RegexOptions.Multiline;
        static Regex Pattern(string expression) => new Regex(expression,Flags,TimeSpan.FromMilliseconds(300));
        static readonly Regex NonCode=Pattern(@"/\*[\s\S]*?(?:\*/|\z)|//[^\r\n]*|""(?:[^""\\]|\\.)*""");
        static readonly Regex Import=Pattern(@"^[ \t]*#[ \t]*include(?:_with_pragmas)?\b[ \t]*(?:""([^""\r\n]+)""|<([^>\r\n]+)>)?");
        internal static IEnumerable<string> Includes(string source)
        {
            string code=NonCode.Replace(source,m=>m.Value.StartsWith("\"",StringComparison.Ordinal)?m.Value:" ");
            foreach(Match m in Import.Matches(code))
                yield return m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
        }
        static readonly Regex Ordered=Pattern(@"\b(?:GrabPass|UsePass|Stencil|BlendOp|ColorMask|AlphaToMask|ZClip|Conservative|AlphaTest)\b|\bBlend\s+(?!Off\b|One\s+Zero\b(?!\s*,(?!\s*One\s+Zero\b)))|\bZWrite\s+(?!On\b)|\bZTest\s+(?!L[Ee]qual\b)|\bOffset\s+(?=[+-]?[.0-9]|\[)");
        static readonly Regex SpecialStages=Pattern(@"#\s*pragma\s+(?:geometry|hull|domain|raytracing|instancing_options[^\r\n]*procedural\s*:)|\b(?:SV_PrimitiveID|SV_Depth\w*|SV_Coverage|SV_SampleIndex|RW\w*(?:Buffer|Texture)\w*|AppendStructuredBuffer|ConsumeStructuredBuffer|Interlocked\w+)\b");
        static readonly Regex Dynamic=Pattern(@"\b(?:_Time|_SinTime|_CosTime|unity_DeltaTime|_CameraDepthTexture|_GrabTexture|_CameraOpaqueTexture|_CameraDepthNormalsTexture|_AudioTexture|_VideoTexture|_VRChat\w+|[\w]*AudioLink\w*|\w*LTCGI\w*|\w*Billboard\w*|\w*Dissolve\w*|\w*Refraction\w*|\w*Displace\w*|\w*Outline\w*|\w*Wind(?:Speed|Power|Strength|Direction|Amount)?)\b");
        static readonly Regex VertexIdentity=Pattern(@"\b(?:SV_VertexID|SV_PrimitiveID|VERTEXID|PRIMITIVEID|SV_Barycentrics)\b");
        static readonly Regex InstanceIdentity=Pattern(@"\b(?:SV_InstanceID|unity_InstanceID|UNITY_GET_INSTANCE_ID|UNITY_INSTANCING_PROCEDURAL_FUNC|PROCEDURAL_INSTANCING_ON|INSTANCING_ON|UNITY_INSTANCING_ENABLED|UNITY_ANY_INSTANCING_ENABLED)\b|\.\s*instanceID\b|#\s*pragma\s+instancing_options[^\r\n]*\b(?:assumeuniformscaling|nolightmap|nolightprobe|nolodfade)\b");
        static readonly Regex VertexMove=Pattern(@"\b\w+\s*\.\s*(?:vertex|position|pos|posOS|positionOS)(?:\s*\.\s*\w+)?\s*(?:[+*/-]=|=(?!=|\s*UnityObjectToClipPos\s*\())|\b(?:tex2Dlod|tex3Dlod|clip|discard|ddx|ddy|fwidth)\b|#\s*pragma\s+surface[^\r\n]*\bvertex\s*:");
        static readonly Regex ClipDirect=Pattern(@"\bUnityObjectToClipPos\s*\(\s*\w+\s*\.\s*(?:vertex|position|pos|positionOS)(?:\s*\.\s*xyz)?\s*\)\s*;");
        static readonly Regex InstancePragma=Pattern(@"#\s*pragma\s+multi_compile_instancing\b");
        static readonly Regex SetupMacro=Pattern(@"\bUNITY_SETUP_INSTANCE_ID\s*\(");
        static readonly Regex StereoMacro=Pattern(@"\bUNITY_INITIALIZE_VERTEX_OUTPUT_STEREO\s*\(");
        static readonly Regex TransferMacro=Pattern(@"\bUNITY_TRANSFER_INSTANCE_ID\s*\(");
        static readonly Regex Setup=Pattern(@"\bUnitySetupInstanceID\s*\(");
        static readonly Regex Stereo=Pattern(@"\bSV_RenderTargetArrayIndex\b");
        static readonly Regex InstanceInput=Pattern(@"\bSV_InstanceID\b");
        static readonly Regex InstanceData=Pattern(@"\bUnityInstancing_PerDraw0\b");

        internal sealed class Features
        {
            internal bool IndexDependent, DirectPosition, RawInstanceID, Declared, Stereo, Transfer;
            internal string Exclusion;
        }
        internal static Features Source(string source)
        {
            if(string.IsNullOrWhiteSpace(source) || source.Length>2097152) return new Features{Exclusion="ソースが空または解析上限外"};
            string code=NonCode.Replace(source," ");
            var info=new Features();
            if(Ordered.IsMatch(code)) info.Exclusion="画面取得・描画順・他パス・深度設定を保護";
            else if(SpecialStages.IsMatch(code)) info.Exclusion="特殊ステージ・プリミティブ ID・書き込み処理を保護";
            else if(Dynamic.IsMatch(code)) info.Exclusion="時間・カメラ・特殊効果に依存";
            else
            {
                info.IndexDependent=VertexIdentity.IsMatch(code);
                info.DirectPosition=ClipDirect.IsMatch(code) && !VertexMove.IsMatch(code);
                info.RawInstanceID=InstanceIdentity.IsMatch(code);
                info.Declared=InstancePragma.IsMatch(code);
                // UnityCG itself has a stereo helper. Its expanded declarations do
                // not establish that the author initializes the actual output.
                info.Stereo=SetupMacro.IsMatch(code) && StereoMacro.IsMatch(code);
                info.Transfer=TransferMacro.IsMatch(code) && SetupMacro.Matches(code).Count>=2;
            }
            return info;
        }
        internal static bool HasIndex(string expanded) => VertexIdentity.IsMatch(expanded);
        internal static bool HasSideEffects(string expanded) => SpecialStages.IsMatch(expanded);
        internal static bool StereoOutput(string expanded) => Stereo.IsMatch(expanded);
        internal static bool InstanceTransform(string expanded,bool hasBuffer)
        {
            // A declaration alone is not a call. UnityCG exposes a helper definition
            // and UNITY_SETUP_INSTANCE_ID must expand to at least one invocation.
            return hasBuffer && InstanceInput.IsMatch(expanded) && InstanceData.IsMatch(expanded) && Setup.Matches(expanded).Count>=2;
        }
        internal static bool FragmentSetup(string expanded) => Setup.Matches(expanded).Count>=3;
        internal static string Mode(string mode)
        {
            switch((mode??"").ToLowerInvariant())
            {
                case "": case "forwardbase": case "always": return "Base";
                case "forwardadd": case "shadowcaster": case "meta": case "deferred": return "Aux";
                default: return "Other";
            }
        }
        internal static string[] Keywords(IEnumerable<string> material,ISet<string> supported,string pass,bool instance,bool stereo)
        {
            var result=new SortedSet<string>(StringComparer.Ordinal);
            foreach(var k in material)
            {
                if(k=="INSTANCING_ON" || k=="STEREO_INSTANCING_ON" || k=="STEREO_MULTIVIEW_ON" ||
                    k=="UNITY_SINGLE_PASS_STEREO" || k=="DOTS_INSTANCING_ON" || k=="PROCEDURAL_INSTANCING_ON") continue;
                if(supported.Contains(k)) result.Add(k);
            }
            if(supported.Contains("DIRECTIONAL") && !result.Contains("POINT") && !result.Contains("SPOT") &&
               !result.Contains("POINT_COOKIE") && !result.Contains("DIRECTIONAL_COOKIE")) result.Add("DIRECTIONAL");
            if(string.Equals(pass,"ShadowCaster",StringComparison.OrdinalIgnoreCase) && supported.Contains("SHADOWS_DEPTH") && !result.Contains("SHADOWS_CUBE")) result.Add("SHADOWS_DEPTH");
            if(instance) result.Add("INSTANCING_ON");
            if(stereo) result.Add("STEREO_INSTANCING_ON");
            var a=new string[result.Count]; result.CopyTo(a); return a;
        }
    }
}
#endif
