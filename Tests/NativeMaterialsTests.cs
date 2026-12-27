// Compile with Assets/Teleology/Editor/NativeMaterials.cs in an empty .NET 8
// console project. Define UNITY_EDITOR, UNITY_6000_0_OR_NEWER and TELEOLOGY_NATIVE_TESTS.
#if TELEOLOGY_NATIVE_TESTS
using UnityEngine;
using System;
using System.Linq;
using System.Collections.Generic;
using Teleology;
using V = UnityEngine.ParticleSystemVertexStream;

namespace UnityEngine
{
    public class Object
    {
        public static implicit operator bool (Object o) => o != null;
        public static void DestroyImmediate(Object o)
        {
        }
    }

    public class Shader : Object
    {
        public string name = "Standard", path = "Resources/unity_builtin_extra";
        public bool isSupported = true, bad, instanced = true, procedural = true;
        public int maximumLOD = 1000;
        public static int globalMaximumLOD = 1000;
    }

    public class Material : Object
    {
        public string tag = "Opaque", batch = "False";
        public Shader shader = new Shader();
        public int renderQueue = 2000;
        public bool enableInstancing, flipbook, normalMap, keyword;
        public float mode;
        public string[] shaderKeywords = {"_E", "_C"};
        public Material()
        {
        }

        public Material(Material m)
        {
            tag = m.tag;
            batch = m.batch;
            shader = m.shader;
            renderQueue = m.renderQueue;
            enableInstancing = m.enableInstancing;
            flipbook = m.flipbook;
            shaderKeywords = m.shaderKeywords.ToArray();
            mode = m.mode;
        }

        public string GetTag(string t, bool b, string d = "") => t == "RenderType" ? tag : batch;
        public bool HasProperty(string p) => true;
        public float GetFloat(string p) => p == "_Mode" ? mode : flipbook ? 1 : 0;
        public bool IsKeywordEnabled(string k) => keyword;
        public Object GetTexture(string k) => normalMap ? new Object() : null;
    }

    public static class SystemInfo
    {
        public static bool supportsInstancing = true;
        public static int graphicsShaderLevel = 50;
    }

    public enum ParticleSystemVertexStream
    {
        Position,
        Normal,
        Color,
        UV,
        Tangent,
        UV2,
        AnimBlend,
        AnimFrame,
        Velocity
    }

    public enum ParticleSystemAnimationMode
    {
        Grid,
        Sprites
    }

    public enum ParticleSystemRenderMode
    {
        Mesh,
        Billboard
    }

    public class Mesh : Object
    {
        public int subMeshCount = 1;
    }

    public class ParticleSystem : Object
    {
        public class Sheet
        {
            public bool enabled;
            public ParticleSystemAnimationMode mode;
            public UnityEngine.Rendering.UVChannelFlags uvChannelMask;
        }

        public Sheet textureSheetAnimation = new Sheet();
    }

    public class ParticleSystemRenderer : Object
    {
        public ParticleSystemRenderMode renderMode;
        public Mesh mesh = new Mesh();
        public int meshCount = 1;
        public bool enableGPUInstancing, hasMPB, malfunction;
        public bool supportsMeshInstancing { get; set; } = true;
        public Material sharedMaterial = new Material();
        public ParticleSystem ps = new ParticleSystem();
        public string sort = "orig";
        public List<V> streams = new List<V>{V.Position, V.Normal, V.Color, V.UV};
        public T GetComponent<T>()
            where T : class => ps as T;
        public bool HasPropertyBlock() => hasMPB;
        public void GetActiveVertexStreams(List<V> target) => target.AddRange(streams);
        public void SetActiveVertexStreams(List<V> target) => streams = malfunction && enableGPUInstancing ? new List<V>() : target.ToList();
    }
}

namespace UnityEngine.Rendering
{
    public enum UVChannelFlags
    {
        UV0,
        UV1
    }
}

namespace UnityEditor
{
    public static class AssetDatabase
    {
        public static string GetAssetPath(Shader s) => s.path;
    }

    public static class ShaderUtil
    {
        public static bool ShaderHasError(Shader s) => s.bad;
        public static bool HasProceduralInstancing(Shader s) => s.procedural;
        internal static bool HasInstancing(Shader s) => s.instanced;
    }
}

static class NativeMaterialsTests
{
    static int count;
    static void Check(bool condition, string test)
    {
        if (!condition) throw new Exception(test);
        count++;
    }

    static void CheckMeshVariants()
    {
        string[] meshes = {
            "Standard", "Standard (Specular setup)", "VRChat/Mobile/Standard Lite",
            "VRChat/Mobile/MatCap Lit", "Custom/ThirdParty"
        };
        foreach (string shader in meshes)
        {
            var m = new Material { renderQueue = 2450, mode = 1 };
            m.shader.name = shader;
            Check(NativeMaterials.Supports(m), shader + " cutout");
            var copy = NativeMaterials.CloneInstanced(m);
            Check(copy != m && !m.enableInstancing && copy.enableInstancing && copy.shader == m.shader &&
                  copy.renderQueue == m.renderQueue && copy.shaderKeywords.SequenceEqual(m.shaderKeywords),
                  shader + " clone");
            m.enableInstancing = true;
            m.shader.instanced = false;
            Check(!NativeMaterials.Supports(m), shader + " stale material flag");
            m.shader.instanced = true;
            m.tag = "Transparent";
            Check(!NativeMaterials.Supports(m), shader + " tag");
            m.tag = "Opaque";
            m.renderQueue = 3000;
            Check(!NativeMaterials.Supports(m), shader + " sorting");
            m.renderQueue = 2000;
            m.shader.bad = true;
            Check(!NativeMaterials.Supports(m), shader + " shader error");
        }

        string[] excluded = {
            "VRChat/Mobile/Toon Lit", "VRChat/Mobile/Particles/Additive", "VRChat/Mobile/Particles/Multiply",
            "VRChat/Mobile/Particles/Alpha Blended", "Particles/Standard Unlit", "Particles/Standard Surface"
        };
        foreach (string shader in excluded)
        {
            var m = new Material();
            m.shader.name = shader;
            Check(!NativeMaterials.Supports(m), shader + " guard");
        }

        var standard = new Material();
        standard.shader.maximumLOD = 150;
        Check(!NativeMaterials.Supports(standard), "low LOD");
        standard.shader.maximumLOD = 300;
        standard.mode = 2;
        Check(!NativeMaterials.Supports(standard), "fade");
        Check(!NativeMaterials.Supports(new Material {batch = "True"}), "DisableBatching");
        Check(!NativeMaterials.Supports(null), "missing material");
        SystemInfo.supportsInstancing = false;
        Check(!NativeMaterials.Supports(new Material()), "unsupported platform");
        SystemInfo.supportsInstancing = true;
    }

    static void CheckParticle(string shader, bool blend, bool alternateLayout)
    {
        var r = new ParticleSystemRenderer();
        var m = r.sharedMaterial;
        m.shader.name = shader;
        m.renderQueue = 3100;
        m.tag = "Transparent";
        m.keyword = m.flipbook = blend;
        if (alternateLayout && shader.EndsWith("Surface"))
        {
            m.normalMap = true;
            r.streams.Add(V.Tangent);
        }
        if (alternateLayout && shader.EndsWith("Unlit")) r.streams.Remove(V.Normal);
        var want = r.streams.ToList();
        want.Add(V.AnimFrame);
        if (blend)
        {
            r.streams.Add(V.UV2);
            r.streams.Add(V.AnimBlend);
        }

        var before = r.streams.ToList();
        string label = $"{shader}, blend={blend}, alternate={alternateLayout} ";
        Check(NativeMaterials.CanEnable(r, out var reason) && reason == null &&
              !r.enableGPUInstancing && r.streams.SequenceEqual(before), label + "dry run");
        Check(!NativeMaterials.ValidEnabled(r), label + "unapplied");
        r.malfunction = true;
        Check(!NativeMaterials.Enable(r) && !r.enableGPUInstancing && r.streams.SequenceEqual(before), label + "rollback");
        r.malfunction = false;
        Check(NativeMaterials.Enable(r) && r.enableGPUInstancing && !m.enableInstancing &&
              r.sharedMaterial == m && r.sort == "orig" && r.streams.SequenceEqual(want), label + "apply");
        Check(!NativeMaterials.CanEnable(r, out _) && !NativeMaterials.Enable(r) &&
              r.streams.SequenceEqual(want), label + "idempotence");
        Check(NativeMaterials.ValidEnabled(r), label + "valid layout");
        r.streams = before;
        Check(!NativeMaterials.ValidEnabled(r), label + "lost stream override");
        r.streams = want;
        r.sharedMaterial.shader.procedural = false;
        Check(!NativeMaterials.ValidEnabled(r), label + "missing variant after reload");
    }

    static void Reject(string name, Action<ParticleSystemRenderer> change)
    {
        var r = new ParticleSystemRenderer();
        r.sharedMaterial.shader.name = "Particles/Standard Surface";
        change(r);
        var before = r.streams.ToList();
        Check(!NativeMaterials.CanEnable(r, out var reason) && reason != null && !NativeMaterials.Enable(r) &&
              !r.enableGPUInstancing && r.streams.SequenceEqual(before), "reject " + name);
    }

    public static void Main()
    {
        CheckMeshVariants();
        foreach (string shader in new[] {"Particles/Standard Surface", "Particles/Standard Unlit"})
            foreach (bool blend in new[] {false, true})
                foreach (bool alternate in new[] {false, true})
                    CheckParticle(shader, blend, alternate);

        Reject("missing mesh", r => r.mesh = null);
        Reject("billboard", r => r.renderMode = ParticleSystemRenderMode.Billboard);
        Reject("multiple meshes", r => r.meshCount = 2);
        Reject("renderer capability", r => r.supportsMeshInstancing = false);
        Reject("missing particle system", r => r.ps = null);
        Reject("missing material", r => r.sharedMaterial = null);
        Reject("missing procedural variant", r => r.sharedMaterial.shader.procedural = false);
        Reject("same-name custom shader", r => r.sharedMaterial.shader.path = "Assets/Shader.shader");
        Reject("extra stream", r => r.streams.Add(V.Velocity));
        Reject("mobile particles", r => r.sharedMaterial.shader.name = "VRChat/Mobile/Particles/Additive");
        Reject("property block", r => r.hasMPB = true);
        Reject("flipbook keyword mismatch", r => r.sharedMaterial.keyword = true);
        Reject("sprite sheets", r => {
            r.ps.textureSheetAnimation.enabled = true;
            r.ps.textureSheetAnimation.mode = ParticleSystemAnimationMode.Sprites;
        });
        Console.WriteLine(count + " native material checks passed");
    }
}
#endif
