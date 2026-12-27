"""Execute additional archived tests in a disposable copy, without invoking Unity.
Run from package root after Tests/RunTranslated013.sh. Use the same .NET args
as RunChecks013.py. --managed is Unity's Editor/Data/Managed directory.
"""
import argparse
from pathlib import Path
import shutil
import subprocess
import tempfile
import sys

from RunChecks012 import tests, src, toolchain


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--managed", required=True, type=Path)
    parser.add_argument("--gpv", required=True, type=Path)
    parser.add_argument("--variants", required=True, type=Path)
    parser.add_argument("--mesh-out", required=True, type=Path)
    args, dotnet, env, compiler, config, refs = toolchain(parser)
    if args.mesh_out.exists():
        parser.error("--mesh-out must be a new path")
    failures = []
    with tempfile.TemporaryDirectory() as tmp:
        work = Path(tmp)
        atlas = work / "hiz.atlas"
        fixtures = [
            ("Spatial", "Spatial", "", []),
            ("HiZ", "HiZMath", "", [atlas]),
            ("Readback", "", "", []),
            ("ShaderCatalog", "ShaderCatalog", "", []),
            ("NativeMaterials", "NativeMaterials", "TELEOLOGY_NATIVE_TESTS", []),
            ("ParticleMesh", "ParticleMesh", "PARTICLE_MESH_TEST",
             [args.gpv / "Meshes/Dust_10000.asset"]),
            ("SDShaderTrial", "SDMaterialTrial SDVariantRules", "SD_TRIAL13_TEST", []),
            ("SDShader", "ShaderCatalog SDShaderAnalysis SDShaderRules", "SD_SHADER_TEST",
             [args.variants]),
            ("SDQuality", "SDQuality SDPrecision SDAutoSearch SDTrialPolicy Spatial", "", []),
            ("SDRuntimeBoundary", "SDRuntimeMetrics SDTrialPolicy", "", []),
            ("SDMeshFixture", "SDMeshCore", "", [args.mesh_out]),
        ]
        for name, parts, define, inputs in fixtures:
            print(f"== {name} ==", flush=True)
            sources = [src / (p+".cs") for p in parts.split()]
            sources.append(tests / (name+(".cs" if name == "SDMeshFixture" else "Tests.cs")))
            flags = ["-langversion:latest", "-target:exe", "-nostdlib", "-optimize+",
                     "-define:UNITY_EDITOR,UNITY_6000_0_OR_NEWER"+(","+define if define else "")]
            if name == "Readback":
                script = src.parent / "Extras/TeleologyVisibility.cs.txt"
                sources.append(shutil.copyfile(script, work / "TeleologyVisibility.cs"))
            if name == "SDQuality":
                for module in sorted((args.managed / "UnityEngine").glob("Unity*.dll")):
                    if module.name.startswith(("UnityEngine.", "UnityEditor.")):
                        flags.append("-r:"+str(module))
                        shutil.copyfile(module, work / module.name)
            dll = work / (name+".dll")
            dll.with_suffix(".runtimeconfig.json").write_text(config, encoding="utf8")
            flags.append("-out:"+str(dll))
            rsp = dll.with_suffix(".rsp")
            rsp.write_text("".join('"'+str(v)+'"\n' for v in flags+refs+sources), encoding="utf8")
            try:
                subprocess.run([dotnet, compiler, "-noconfig", "-nologo", "@"+str(rsp)], env=env, check=True)
                subprocess.run([dotnet, dll, *inputs], env=env, check=True)
                if name == "HiZ":
                    if atlas.read_bytes() != (tests / "hiz.atlas").read_bytes():
                        raise ValueError("Hi-Z atlas differs from archived fixture")
                    print("PASS Hi-Z atlas byte equality")
            except (ValueError, subprocess.CalledProcessError) as err:
                print(f"{name} failed: {err}", file=sys.stderr, flush=True)
                failures.append(name)
        if failures:
            raise SystemExit("FAILED: "+", ".join(failures))
        print(f"PASS {len(fixtures)} offline checks including mesh fixture generation.")


if __name__ == "__main__":
    main()