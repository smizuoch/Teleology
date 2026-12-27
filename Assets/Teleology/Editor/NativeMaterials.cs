#if UNITY_EDITOR && UNITY_6000_0_OR_NEWER
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using Stream = UnityEngine.ParticleSystemVertexStream;

namespace Teleology
{
    internal static class NativeMaterials
    {
        static readonly MethodInfo HasInstancing = typeof(ShaderUtil).GetMethod("HasInstancing",
            BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static, null, new[] {typeof(Shader)}, null);
        static readonly PropertyInfo ParticleSupport = typeof(ParticleSystemRenderer).GetProperty(
            "supportsMeshInstancing", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

        static bool BuiltIn(Shader shader)
        {
            string path = AssetDatabase.GetAssetPath(shader);
            return string.Equals(path, "Resources/unity_builtin_extra", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(path, "Library/unity default resources", StringComparison.OrdinalIgnoreCase);
        }

        static bool Usable(Material m) => SystemInfo.supportsInstancing && m && m.shader &&
            m.shader.isSupported && m.shader.name != "Hidden/InternalErrorShader" && !ShaderUtil.ShaderHasError(m.shader);

        internal static bool Supports(Material m)
        {
            if (!Usable(m) || m.renderQueue > 2500 || m.GetTag("RenderType", false) == "Transparent" ||
                !string.Equals(m.GetTag("DisableBatching", false, "False"), "False", StringComparison.OrdinalIgnoreCase))
                return false;
            Shader shader = m.shader;
            switch (shader.name)
            {
                case "Standard":
                case "Standard (Specular setup)":
                    // The low-LOD subshader does not contain ForwardBase instancing.
                    if ((shader.maximumLOD > 0 && shader.maximumLOD < 300) ||
                        (Shader.globalMaximumLOD > 0 && Shader.globalMaximumLOD < 300) ||
                        (m.HasProperty("_Mode") && m.GetFloat("_Mode") >= 2)) return false;
                    break;
                case "VRChat/Mobile/Toon Lit": // SDK 3.11.0-beta.3 has stereo macros but no instanced ForwardBase.
                case "VRChat/Mobile/Particles/Additive":
                case "VRChat/Mobile/Particles/Multiply":
                case "VRChat/Mobile/Particles/Alpha Blended":
                case "Particles/Standard Surface":
                case "Particles/Standard Unlit":
                    return false;
            }
            if (HasInstancing == null || HasInstancing.ReturnType != typeof(bool)) return false;
            try { return (bool)HasInstancing.Invoke(null, new object[] {shader}); }
            catch (TargetInvocationException) { return false; }
            catch (MemberAccessException) { return false; }
        }

        internal static Material CloneInstanced(Material source)
        {
            if (!Supports(source)) throw new InvalidOperationException("この材質の GPU Instancing を確認できません。");
            var copy = new Material(source);
            try
            {
                copy.enableInstancing = true;
                if (!copy.enableInstancing || copy.shader != source.shader || copy.renderQueue != source.renderQueue ||
                    !new HashSet<string>(source.shaderKeywords).SetEquals(copy.shaderKeywords))
                    throw new InvalidOperationException("材質の設定を維持した複製に失敗しました。");
                return copy;
            }
            catch
            {
                UnityEngine.Object.DestroyImmediate(copy);
                throw;
            }
        }

        // Mirror the stock StandardParticlesShaderGUI layout. GPU flipbook
        // blending uses one frame index instead of the CPU's UV2 + AnimBlend.
        static bool TryStreams(Material m, List<Stream> current, out List<Stream> target)
        {
            target = new List<Stream> { Stream.Position };
            bool lit = m.shader.name == "Particles/Standard Surface";
            if (lit || current.Contains(Stream.Normal)) target.Add(Stream.Normal);
            target.Add(Stream.Color);
            target.Add(Stream.UV);
            if (lit && m.GetTexture("_BumpMap")) target.Add(Stream.Tangent);
            bool blend = m.GetFloat("_FlipbookMode") > 0;
            if (blend != m.IsKeywordEnabled("_REQUIRE_UV2")) return false;
            var cpu = new List<Stream>(target);
            if (blend)
            {
                cpu.Add(Stream.UV2);
                cpu.Add(Stream.AnimBlend);
            }
            target.Add(Stream.AnimFrame);
            return current.SequenceEqual(cpu) || current.SequenceEqual(target);
        }

        static string Inspect(ParticleSystemRenderer renderer, out List<Stream> current, out List<Stream> target, bool verify = false)
        {
            current = target = null;
            if (!renderer || renderer.renderMode != ParticleSystemRenderMode.Mesh) return "Mesh 以外のパーティクル";
            if (renderer.enableGPUInstancing != verify)
                return verify ? "パーティクルの GPU Instancing が未設定" : "パーティクルの GPU Instancing は既に有効";
            if (!renderer.mesh || renderer.meshCount != 1 || renderer.mesh.subMeshCount != 1)
                return "単一メッシュ・単一サブメッシュ以外のパーティクル";
            Material m = renderer.sharedMaterial;
            if (!Usable(m) || SystemInfo.graphicsShaderLevel < 45) return "GPU またはパーティクル材質が未対応";
            if ((m.shader.name != "Particles/Standard Surface" && m.shader.name != "Particles/Standard Unlit") ||
                !BuiltIn(m.shader) || !ShaderUtil.HasProceduralInstancing(m.shader))
                return "標準のパーティクル用 Procedural Instancing なし";
            if (renderer.HasPropertyBlock()) return "PropertyBlock 付きパーティクル";
            if (ParticleSupport == null || ParticleSupport.PropertyType != typeof(bool))
                return "この Editor ではメッシュの対応状況を確認できません";
            try { if (!(bool)ParticleSupport.GetValue(renderer)) return "メッシュがパーティクルの GPU Instancing 非対応"; }
            catch (TargetInvocationException) { return "メッシュの対応状況を取得できません"; }
            catch (MemberAccessException) { return "メッシュの対応状況を取得できません"; }
            ParticleSystem ps = renderer.GetComponent<ParticleSystem>();
            if (!ps) return "ParticleSystem なし";
            var sheet = ps.textureSheetAnimation;
            if (sheet.enabled && (sheet.mode != ParticleSystemAnimationMode.Grid || sheet.uvChannelMask != UnityEngine.Rendering.UVChannelFlags.UV0))
                return "標準の UV0 グリッド以外のテクスチャシート";
            current = new List<Stream>();
            renderer.GetActiveVertexStreams(current);
            if (!TryStreams(m, current, out target)) return "パーティクルのカスタム頂点ストリームまたは設定の不一致";
            return null;
        }

        internal static bool CanEnable(ParticleSystemRenderer renderer, out string reason)
        {
            reason = Inspect(renderer, out _, out _);
            return reason == null;
        }

        // The renderer flag can survive serialization even if a prefab override
        // dropped the instance stream. Require both after reloading the scene.
        internal static bool ValidEnabled(ParticleSystemRenderer renderer) =>
            Inspect(renderer, out var actual, out var target, true) == null && actual.SequenceEqual(target);

        internal static bool Enable(ParticleSystemRenderer renderer)
        {
            if (Inspect(renderer, out var current, out var target) != null) return false;
            bool applied = false;
            try
            {
                renderer.enableGPUInstancing = true;
                renderer.SetActiveVertexStreams(target);
                var actual = new List<Stream>();
                renderer.GetActiveVertexStreams(actual);
                applied = renderer.enableGPUInstancing && actual.SequenceEqual(target);
                return applied;
            }
            finally
            {
                if (!applied)
                {
                    renderer.enableGPUInstancing = false;
                    renderer.SetActiveVertexStreams(current);
                }
            }
        }
    }
}
#endif
