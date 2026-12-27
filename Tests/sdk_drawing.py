"""Check drawing-related strings in an unpacked VRC Worlds SDK. Pass its directory.
Evidence about the exported Udon signatures, not a complete API capability test.
The script neither loads the assemblies nor requires an installed Unity Editor."""
from pathlib import Path
import hashlib, json, sys

root=Path(sys.argv[1])
package=json.loads((root/"package.json").read_text(encoding="utf-8-sig"))
assert package["name"]=="com.vrchat.worlds"
result=dict(package=package["name"],version=package["version"],unity=package["unity"],assemblies={})
tokens=("DrawMeshInstancedIndirect","RenderMeshIndirect","RenderPrimitivesIndirect","DrawProcedural",
        "GraphicsBuffer","ComputeBuffer","ComputeShader","IndirectArguments","BatchRendererGroup",
        "CommandBuffer","CopyCount","SetRandomWriteTarget")
for name in ["Editor/Udon/External/VRC.Udon.VRCGraphModules.dll",
             "Runtime/Udon/External/VRC.Udon.VRCWrapperModules.dll",
             "Runtime/Udon/External/VRC.Udon.Wrapper.dll"]:
    data=(root/name).read_bytes()
    def occurrences(token):
        return data.count(token.encode("utf-16-le"))
    result["assemblies"][name]={"sha256":hashlib.sha256(data).hexdigest(),
        "DrawMeshInstanced":occurrences("__DrawMeshInstanced__"),
        "Blit":occurrences("__Blit__"),
        "other_tokens_found":{k:occurrences(k) for k in tokens if occurrences(k)}}
print(json.dumps(result,indent=2))
