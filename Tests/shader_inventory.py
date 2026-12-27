"""Check 22 exact ShaderLab names and their source declarations without Unity.

python Tests/shader_inventory.py BUILTIN_DIR VRC_BASE_DIR [TMP] > inventory.json

Reproduction inputs for shader-inventory-result.json:
* https://download.unity3d.com/download_unity/78a1c2bbeb6a/builtin_shaders-6000.0.67f1.zip
  Extract the nested build/BuiltinShaders/builtin_shaders.zip as BUILTIN_DIR.
* https://github.com/vrchat/packages/releases/download/3.11.0-beta.3/com.vrchat.base-3.11.0-beta.3.zip
  Unzip as VRC_BASE_DIR.
* https://raw.githubusercontent.com/Unity-Technologies/uGUI/e49e6203b51cc138958993ea98664bfbe934201b/com.unity.ugui/Package%20Resources/TMP%20Essential%20Resources.unitypackage
  This is identical in the 6000.0.66f1 and 6000.0.69f1 uGUI mirrors. TMP can
  also be a directory containing the already imported TextMesh Pro shaders.
  Omitting it explicitly skips those two names.

A missing or ambiguous declaration in a supplied source fails the check.
No claim is made about variant stripping, a specific pass, includes, generated
code, the target GPU, stereo output, or runtime availability in a world.
"""
import argparse
import hashlib
import json
from pathlib import Path
import re
import tarfile

NAMES = {
    "builtin": (
        "Standard", "Standard (Specular setup)",
        "Unlit/Color", "Unlit/Texture", "Unlit/Transparent", "Unlit/Transparent Cutout",
        "Particles/Standard Unlit", "Particles/Standard Surface",
        "Skybox/6 Sided", "Skybox/Cubemap", "Skybox/Panoramic", "Skybox/Procedural",
        "UI/Default", "Sprites/Default",
    ),
    "tmp": ("TextMeshPro/Distance Field", "TextMeshPro/Bitmap"),
    "vrc": (
        "VRChat/Mobile/Standard Lite", "VRChat/Mobile/Toon Lit", "VRChat/Mobile/MatCap Lit",
        "VRChat/Mobile/Particles/Additive", "VRChat/Mobile/Particles/Multiply",
        "VRChat/Mobile/Particles/Alpha Blended",
    ),
}

def shaders(root):
    if root.is_dir():
        for path in sorted(root.rglob("*.shader")):
            yield path.relative_to(root).as_posix(), path.read_bytes()
        return
    with tarfile.open(root) as archive:
        for item in archive:
            if not item.isfile() or not item.name.endswith("/pathname"):
                continue
            path = archive.extractfile(item).read().decode("utf-8-sig").strip()
            if path.endswith(".shader"):
                asset = archive.getmember(item.name[:-8] + "asset")
                if not asset.isfile():
                    raise ValueError("Not a regular file: " + path)
                yield path, archive.extractfile(asset).read()

def source(data):
    # Keep strings intact. In particular Standard Lite comments out an
    # instancing_options directive that cannot be treated as active.
    return re.sub(r'"(?:\\.|[^"\\])*"|/\*.*?\*/|//[^\n]*',
                  lambda m: m[0] if m[0].startswith('"') else " ",
                  data.decode("utf-8-sig"), flags=re.S)

def shader_info(path, data, text):
    def distinct(pattern):
        return list(dict.fromkeys(s.strip() for s in re.findall(pattern, text, re.M)))

    pragmas = distinct(r"^\s*#\s*pragma[ \t]+((?:surface|instancing_options|multi_compile_instancing)\b[^\r\n]*)")
    if any("procedural:" in p for p in pragmas):
        mode = "procedural"
    elif "multi_compile_instancing" in pragmas:
        mode = "explicit"
    elif any(p.startswith("surface ") and "noinstancing" not in p.split() for p in pragmas):
        mode = "surface-generated candidate"
    else:
        mode = "none declared"
    return {
        "path": path, "sha256": hashlib.sha256(data).hexdigest(),
        "render_type_tags": distinct(r'"RenderType"\s*=\s*"([^"]+)"'),
        "queue_tags": distinct(r'"Queue"\s*=\s*"([^"]+)"'),
        "blend_directives": distinct(r"^\s*Blend[ \t]+([^\r\n{}]+)"),
        "instancing_source": mode, "instancing_pragmas": pragmas,
    }

def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("builtin", type=Path)
    parser.add_argument("vrc", type=Path)
    parser.add_argument("tmp", type=Path, nargs="?")
    args = parser.parse_args()
    if (args.vrc / "base/package.json").exists():
        args.vrc /= "base"
    package = json.loads((args.vrc / "package.json").read_text(encoding="utf-8-sig"))
    if package["name"] != "com.vrchat.base":
        parser.error("The VRChat source must contain com.vrchat.base.")

    validation = args.vrc / "Runtime/VRCSDK/Dependencies/VRChat/Scripts/Validation/WorldValidation.cs"
    allowed = None
    if validation.exists():
        match = re.search(r"\bShaderWhiteList\s*=[^{]+\{([^}]+)\}", source(validation.read_bytes()))
        if match:
            allowed = set(re.findall(r'"([^"]+)"', match[1]))

    result = {
        "scope": "ShaderLab source only. Mobile world list membership is not a runtime compatibility test.",
        "sdk": package["name"], "version": package["version"], "unity": package["unity"],
        "requested": sum(map(len, NAMES.values())), "skipped": [], "errors": {},
    }
    if args.tmp and args.tmp.is_file():
        result["tmp_unitypackage_sha256"] = hashlib.sha256(args.tmp.read_bytes()).hexdigest()
    entries = {}
    for group, names in NAMES.items():
        root = getattr(args, group)
        if root is None:
            result["skipped"].extend(names)
            continue
        matches = {name: [] for name in names}
        for path, data in shaders(root):
            text = source(data)
            declaration = re.search(r'\bShader\s*"([^"]+)"', text)
            if declaration and declaration[1] in matches:
                matches[declaration[1]].append(shader_info(path, data, text))
        for name, found in matches.items():
            if len(found) != 1:
                result["errors"][name] = {"matching_paths": [m["path"] for m in found]}
                continue
            entries[name] = {"source": group, **found[0],
                             "in_mobile_world_shader_list": None if allowed is None else name in allowed}
    result.update(exact_unique_matches=len(entries), shaders=entries)
    print(json.dumps(result, indent=2))
    return 1 if result["errors"] else 0

if __name__ == "__main__":
    raise SystemExit(main())
