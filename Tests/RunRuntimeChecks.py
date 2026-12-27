"""Compare the two Builder implementations with mock mesh storage. Requires a .NET 8 toolchain."""
import argparse
import hashlib
from pathlib import Path
import subprocess
import tempfile
from zipfile import ZipFile
from RunChecks012 import src, tests, toolchain

previous = '1c6b64944bd4a3239e886e81930b15f074fe22eeb8a58bc05034c1fda4bfafdd'
compact = 'e5125492d2d5cf81ab0cf81b59f8e7d6d37b72cf49d4d5ecb064392b20b63016'
runtime = tests / 'Runtime'


def extract(source, name):
    def section(start, end):
        i = source.index(start)
        return source[i:source.index(end, i)]

    block = 'class '+name+' { public object lighting;\n'
    block += section('readonly Dictionary<(Mesh,int,int),Mesh> templates', 'readonly Dictionary<Mesh,Texture2D> faces')
    block += section('readonly Dictionary<Mesh,Source> cache', 'readonly StringBuilder log')
    block += section('sealed class Source', 'T Save<T>')
    block += 'Mesh Save(Mesh m,string label,string ext)=>m; M Matrix(Entry e)=>e.matrix;\n'
    block += 'public '+section('Mesh Template(', 'static Vector3 Extents(')
    block += 'public '+section('Mesh Pack(', 'Material LitPacked(')
    block += 'public void Setup(Plan plan){'
    if 'texturedTemplates' in source:
        block += section('foreach(var b in plan.Batches)', 'int count=0;')
    return block+'}}\n'


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('baseline', type=Path)
    args, dotnet, env, compiler, config, references = toolchain(parser)
    if hashlib.sha256(args.baseline.read_bytes()).hexdigest() not in {previous,compact}:
        parser.error('Expected the previous Teleology 0.12.0 ZIP with SHA-256 '+previous+' or '+compact)
    with ZipFile(args.baseline) as z:
        old = z.read('Assets/Teleology/Editor/Builder.cs').decode('utf-8-sig')
        if z.read('Assets/Teleology/Editor/SDMeshCore.cs') != (src/'SDMeshCore.cs').read_bytes():
            raise ValueError('SDMeshCore changed. This test requires identical shared code.')
    with tempfile.TemporaryDirectory() as temp:
        planner = (src/'Planner.cs').read_text(encoding='utf-8-sig')
        storage = 'static class Planner { ' + planner[planner.index('internal const int FacesPerPoint'):planner.index('internal const string MovingShader')].replace('Builder.ProxyMetrics','After.ProxyMetrics')+'}\n'
        geometry = (src/'SDGeometryTrial.cs').read_text(encoding='utf-8-sig')
        routes = geometry[geometry.index('internal sealed class SDGeometryTrial'):geometry.index('static bool Supported(')]
        routes += 'public void TestEligibility(){if(!competing || cohort!=null)throw new Exception(); available.UnionWith(Routes);} }\n'
        routes += (runtime/'RouteCheck.cs').read_text(encoding='utf8')
        unit = Path(temp)/'Proxy.cs'
        unit.write_text((runtime/'ProxyMock.cs').read_text(encoding='utf8')+extract(old, 'Before')+
                        extract((src/'Builder.cs').read_text(encoding='utf-8-sig'), 'After')+
                        storage+routes+(runtime/'ProxyCheck.cs').read_text(encoding='utf8'), encoding='utf8')
        dll = unit.with_suffix('.dll')
        dll.with_suffix('.runtimeconfig.json').write_text(config, encoding='utf8')
        rsp = unit.with_suffix('.rsp')
        opts = ['-nologo', '-optimize+', '-nostdlib', '-nowarn:0649', '-langversion:latest',
                '-define:UNITY_EDITOR,UNITY_6000_0_OR_NEWER', '-out:'+str(dll), *references,
                str(src/'SDMeshCore.cs'), str(src/'SDTrialPolicy.cs'), str(unit)]
        rsp.write_text(''.join('"'+v+'"\n' for v in opts), encoding='utf8')
        subprocess.run([dotnet, str(compiler), '@'+str(rsp)], env=env, check=True)
        subprocess.run([dotnet, str(dll)], env=env, check=True)


if __name__ == '__main__':
    main()
