"""Inspect fixed public shader revisions. No shader files are redistributed.

Run from the source tree with Python 3.9+:
  python Tests/custom_sources.py --cache .test/catalog > custom.json
  python Tests/custom_sources.py --cache .test/catalog --offline > custom.json

Without --cache, public source files are read into memory. The result records
the URL and content digest of every file. Compare with custom-sources-result.json.
No package code is executed and this is not a Unity or a VRChat runtime test.
"""
import argparse
from collections import Counter
from concurrent.futures import ThreadPoolExecutor
import hashlib
import json
from pathlib import Path
import re
from urllib.parse import quote
from urllib.request import urlopen

from shader_inventory import source


GEN = "Packages/sh.orels.shaders.generator/"
ORL = "Packages/sh.orels.shaders/Runtime/Shaders/"
REVISIONS = {
    "MochiesCode/Mochies-Unity-Shaders": ("8c4ae88590e17f62d46db79afd890c78824228f9", [
        "Mochie/" + p + ".shader" for p in (
            "Glass Shader/Glass", "Glass Shader/Glass Two Pass", "LED Shader/LED Screen",
            "Particle Shader/Particles", "ScreenFX Shader/ScreenFX",
            "Standard Shader/Standard", "Standard Shader/Standard Mobile",
            "Uber Shader/Uber", "Uber Shader/Uber (Outline)", "Water Shader/Water",
            "Water Shader/Water Mobile", "Water Shader/Underwater", "Water Shader/WetnessMap",
        )]),
    "orels1/orels-Unity-Shaders": ("03caf6d28781347a2544bdfd531e6b66c7008ce0", [
        GEN + "Editor/GeneratorProjectSettings.cs", GEN + "Editor/ShaderDefinitionImporter.cs",
        *[GEN + "Runtime/Sources/LightingModels/" + model + ".orlsource"
          for model in ("PBR", "Toon", "Toon_v2", "UI", "VFX")],
        *[GEN + "Runtime/Sources/Templates/" + template + ".orltemplate"
          for template in ("PBR", "Toon", "VFX")],
        *[ORL + p + ".orlshader" for p in (
            "ORL Standard", "ORL Standard Cutout", "ORL Toon", "ORL Toon Transparent",
            "Toon/ORL Toon v2", "UI/ORL UI", "VFX/ORL VFX Clouds",
        )],
    ]),
    "lilxyzw/lilToon": ("e698a2f791bd28dd1aabf227c74f14bedeca3587", [
        "Assets/lilToon/Shader/" + p + ".shader" for p in (
            "lts", "lts_cutout", "lts_o", "lts_trans", "ltsl", "ltsmulti",
            "ltspass_cutout", "ltspass_lite_opaque", "ltspass_opaque", "ltspass_transparent",
        )]),
    "poiyomi/PoiyomiToonShader": ("8fbca591c93c439295d6751508a5c9156f1b6fc7", [
        "_PoiyomiShaders/Shaders/" + v + "/Toon/Poiyomi Toon" + variant + ".shader"
        for v in ("10.0", "9.3") for variant in ("", " World")]),
    "s-ilent/filamented": ("e3a03b4aacb6259cb3cd1bef6f906b44d21c17e7", [
        "Filamented/Standard" + p + ".shader" for p in ("", "Cloth", "Roughness", "Specular")]),
    "whiteflare/Unlit_WF_ShaderSuite": ("bf16758017a61274b68e9866267a9aebb638eeb2", [
        "Shaders/Unlit_WF_" + p + ".shader" for p in (
            "UnToon_Opaque", "UnToon_TransCutout", "UnToon_Transparent",
            "Particle_Addition", "Gem_Opaque", "Water_Surface_Opaque",
        )]),
    "REDSIM/VRCLightVolumes": ("f52e23ebf503c5811f5aaba8ecbcd42850f7d306", [
        "Packages/red.sim.lightvolumes/Shaders/ASE Shaders/Light Volume PBR" + p + ".shader"
        for p in ("", " Cutout", " Transparent")]),
    "Xiexe/Xiexes-Unity-Shaders": ("46d540c2caf7b16b78adce3e4dfdf9140d5a4213", [
        "Main/Shaders/XSToon3.0.shader",
        "Main/Shaders/XSToon3.0_Outlined.shader",
        "Main/Shaders/XSToonStenciler.shader",
    ]),
    "vrm-c/UniVRM": ("0c9d3359e661af860938ec250eec79a0ac92df46", [
        "Packages/UniGLTF/UniUnlit/Shaders/UniUnlit.shader",
        "Packages/VRM/MToon/Shaders/MToon.shader",
        "Packages/VRM10/MToon10/Shaders/vrmc_materials_mtoon.shader",
    ]),
    "s-ilent/SCSS": ("c32f37a368204a6326ad99ed0f752b55668311ba", [
        "Runtime/Shaders/" + p + ".shader" for p in (
            "Crosstone (No Outline)",
            "Crosstone",
            "Flat Lit Toon (No Outline)",
            "Flat Lit Toon",
        )]),
    "unity3d-jp/UnityChanToonShaderVer2_Project": ("add3a5afb97f7cc62393b6d63f91ce2525d3ebbb", [
        "Assets/Toon/Shader/" + p + ".shader" for p in (
            "ToonColor_DoubleShadeWithFeather",
            "ToonColor_DoubleShadeWithFeather_Clipping",
            "ToonColor_ShadingGradeMap",
            "Toon_DoubleShadeWithFeather",
            "Toon_DoubleShadeWithFeather_Clipping",
            "Toon_DoubleShadeWithFeather_Mobile",
            "Toon_DoubleShadeWithFeather_Mobile_Clipping",
            "Toon_ShadingGradeMap",
            "Toon_ShadingGradeMap_Mobile",
        )]),
    "Unity-Technologies/com.unity.toonshader": ("5c39e457710e9932117bd43d610d78e139363169", [
        "com.unity.toonshader/Runtime/Shaders/UnityToon.shader",
        "com.unity.toonshader/Runtime/Shaders/UnityToonTessellation.shader",
    ]),
    # Public legacy fork. The original synqark repository was unavailable.
    "esetomo/Arktoon-Shaders": ("1e6cb292027adf8c702a37891b4730ef7da4e0af", [
        "Assets/arktoon Shaders/Shaders/Cutout.shader",
        "Assets/arktoon Shaders/Shaders/Fade.shader",
        "Assets/arktoon Shaders/Shaders/Opaque.shader",
    ]),
    "TokageItLab/ArktoonPlusT-Shaders": ("68529cd86de5ed78b115d9f8d0ecca1a836b4d52", [
        "Src/ArktoonPlusTShaders/Shaders/" + p + ".shader" for p in (
            "Cutout",
            "EmissiveFreakCutout",
            "EmissiveFreakOpaque",
            "EmissiveWavesCutout",
            "EmissiveWavesOpaque",
            "Fade",
            "Opaque",
        )]),
    "z3y/shaders": ("63141f6f7f27b3991ba0e89f8a207039dfa0a311", [
        "Shaders/Lit/Lit v2/Lit.shader",
        "Shaders/Quest Lite.shader",
    ]),
    "Leviant/ScreenSpace_Ubershader": ("725382a933b9c09612857aaed9992c88476dd607", [
        "ScreenSpace Ubershader.shader",
    ]),
    "netri/Neitri-Unity-Shaders": ("cacf3d8a7cea8abdfa3f2e2a3254a804c06836db", [
        "Avatar Shaders/Opaque + Outline.shader",
        "Avatar Shaders/Opaque.shader",
        "Avatar Shaders/Transparent.shader",
        "GPU Particles/Render.shader",
        "Graffiti Wall/Wall Surface.shader",
        "Neitri Clock/V3/Clock V3.shader",
        "Procedural Space Skybox.shader",
        "Test Grid.shader",
        "Wireframe Fade.shader",
        "Wireframe Overlay.shader",
        "World Cutout Sphere.shader",
        "World Triplanar Mapped.shader",
    ]),
    "llealloo/audiolink": ("dbed1803163113cbdc4ca92e0da398ebe7772900", [
        "Packages/com.llealloo.audiolink/Runtime/Shaders/" + p + ".shader" for p in (
            "AudioLink",
            "AudioLinkExamples_ColorChordLights",
            "AudioLinkExamples_ColorChordStrip",
            "AudioLinkQuickView",
            "AudioLinkSpectrumUI",
            "AudioLinkStandardLit",
            "AudioLinkUI",
            "AudioLinkUnlit",
            "AudioLink_4Band",
            "AudioReactiveSurface",
        )]),
    "AcChosen/VR-Stage-Lighting": ("57e53d5cc5a50db1f9cca4cf3c63c04ff16ffc64", [
        "Packages/com.acchosen.vr-stage-lighting/Runtime/Shaders/" + p + ".shader" for p in (
            "AudioLink/Discoball/VRSL-AudioLink-Discoball",
            "AudioLink/MovingLights/VRSL-AudioLink-BasicLaser",
            "AudioLink/MovingLights/VRSL-AudioLink-StandardMover-FixtureMesh",
            "AudioLink/MovingLights/VRSL-AudioLink-StandardMover-ProjectionMesh",
            "AudioLink/MovingLights/VRSL-AudioLink-StandardMover-VolumetricMesh",
            "AudioLink/StaticLights/VRSL-AudioLink-StaticLight-FixtureMesh",
            "Basic Surface Shaders/VRSL-StandardSurface-AlphaCutout",
            "Basic Surface Shaders/VRSL-StandardSurface-Opaque 12 Channel Bar",
            "Basic Surface Shaders/VRSL-StandardSurface-Opaque",
            "Basic Surface Shaders/VRSL-StandardSurface-Transparent",
            "Discoball/VRSL-Discoball",
            "MovingLights/VRSL-BasicLaser-DMX",
            "MovingLights/VRSL-StandardMover-FixtureMesh",
            "MovingLights/VRSL-StandardMover-ProjectionMesh",
            "MovingLights/VRSL-StandardMover-VolumetricMesh",
            "Other/VRSL-Standard",
            "Other/VRSL-Unlit",
        )]),
}


def fetch(opts, item):
    repo, commit, path = item
    url = f"https://raw.githubusercontent.com/{repo}/{commit}/{quote(path)}"
    local = opts.cache / commit / path if opts.cache else None
    if local and local.is_file():
        data = local.read_bytes()
    elif opts.offline:
        raise FileNotFoundError(local)
    else:
        with urlopen(url, timeout=60) as stream:
            data = stream.read()
        if local:
            local.parent.mkdir(parents=True, exist_ok=True)
            local.write_bytes(data)
    return path, ({"url": url, "sha256": hashlib.sha256(data).hexdigest()}, source(data))


def pragmas(text):
    pattern = r"^[ \t]*#\s*pragma[ \t]+((?:multi_compile_instancing|instancing_options|surface)\b[^\n\r]*)"
    return dict(Counter(p.strip() for p in re.findall(pattern, text, re.M)))


def generated_models(files):
    settings = files[GEN + "Editor/GeneratorProjectSettings.cs"][1]
    importer = files[GEN + "Editor/ShaderDefinitionImporter.cs"][1]
    if "DefaultLightingModel" not in importer:
        raise ValueError("Unexpected generator settings")
    default = re.search(r'defaultLightingModel\s*=\s*"@/LightingModels/(\w+)"', settings)[1]
    templates = {}
    for path, (_, text) in files.items():
        if path.endswith(".orlsource"):
            templates[Path(path).stem] = re.search(r'%Template\("@/Templates/(\w+)"\)', text)[1]
    return default, templates


def inspect(files):
    default, templates = generated_models(files)
    declarations, helpers = {}, {}
    for path, (meta, text) in files.items():
        row = {**meta}
        tokens = pragmas(text)
        if tokens:
            row["pragmas"] = tokens
        if not path.endswith((".shader", ".orlshader")):
            helpers[Path(path).name] = row
            continue
        name = re.search(r'(?:^\s*Shader\s*|^\s*%ShaderName\(\s*)"([^"]+)"', text, re.M)[1]
        if name in declarations:
            raise ValueError("Duplicate declaration " + name)
        row["grab_pass"] = bool(re.search(r"\bGrabPass\s*\{", text))
        passes = re.findall(r'^\s*UsePass\s+"([^"]+)"', text, re.M)
        if passes:
            row["use_pass"] = passes
        if path.endswith(".orlshader"):
            # The sampled variants may include a base ORL declaration. Follow
            # only explicit shader includes. Modules and user overrides are not expanded.
            inherited = re.search(r'"@/Shaders/([^"]+)"', text)
            if inherited:
                parent = ORL + inherited[1] + ".orlshader"
                row["includes"] = Path(parent).name
                text += "\n" + files[parent][1]
            lighting = re.search(r'%LightingModel\("@/LightingModels/(\w+)"\)', text)
            model = lighting[1] if lighting else default
            row["lighting_model"] = model
            row["template"] = templates[model] + ".orltemplate"
        declarations[name] = row

    for row in declarations.values():
        tokens = row.get("pragmas", {})
        refs = {p.rsplit("/", 1)[0] for p in row.get("use_pass", ())}
        providers = sorted(name for name in refs
                           if declarations.get(name, {}).get("pragmas", {}).get("multi_compile_instancing"))
        if any("procedural:" in p for p in tokens):
            evidence = "procedural"
        elif tokens.get("multi_compile_instancing"):
            evidence = "explicit"
        elif providers:
            row["providers_with_instancing_pragma"] = providers
            evidence = "UsePass provider"
        elif "template" in row and helpers[row["template"]]["pragmas"].get("multi_compile_instancing"):
            evidence = "generator template"
        elif any(p.startswith("surface ") and "noinstancing" not in p.split() for p in tokens):
            evidence = "surface-generated candidate"
        else:
            evidence = "none observed"
        row["instancing_source"] = evidence
    return {
        "scope": "Static source declarations, including hidden shaders and pass providers. "
                 "UsePass and generator results identify evidence in the provider file. "
                 "A pragma may occur only in a non-Built-in subshader. This does not establish a compiled variant, runtime batching or visual parity.",
        "repositories": len(REVISIONS), "source_files": len(files),
        "shader_declarations": len(declarations),
        "by_evidence": dict(Counter(r["instancing_source"] for r in declarations.values())),
        "grab_pass_declarations": sum(r["grab_pass"] for r in declarations.values()),
        "shaders": declarations, "generator_default_model": default,
        "generator_templates_by_model": templates, "generator_sources": helpers,
    }


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--cache", type=Path)
    parser.add_argument("--offline", action="store_true")
    opts = parser.parse_args()
    if opts.offline and not opts.cache:
        parser.error("--offline requires --cache")
    inputs = [(repo, commit, path) for repo, (commit, paths) in REVISIONS.items() for path in paths]
    with ThreadPoolExecutor(max_workers=6) as pool:
        files = dict(pool.map(lambda item: fetch(opts, item), inputs))
    if len(files) != len(inputs):
        raise ValueError("Non-unique source filenames")
    print(json.dumps(inspect(files), indent=2))


if __name__ == "__main__":
    main()
