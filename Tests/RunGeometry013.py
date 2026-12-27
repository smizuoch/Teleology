"""Check the candidate's mock geometry invariants against an unmodified 0.13.0 release.
This is a same-version regression test. RunRuntimeChecks.py remains the 0.12.0 comparison.
"""
import argparse
import hashlib
from pathlib import Path
import subprocess
import tempfile
from zipfile import ZipFile
from RunChecks012 import src, toolchain
from RunRuntimeChecks import extract, runtime


RELEASE = '112de56b72c86cbad74deee7d3aa4047fde67012e38b67cbbff11269e1d9c3a0'


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('release_zip', type=Path)
    args, dotnet, env, compiler, config, references = toolchain(parser)
    if hashlib.sha256(args.release_zip.read_bytes()).hexdigest() != RELEASE:
        parser.error('Requires the original 0.13.0 release ZIP, SHA-256 '+RELEASE)
    with ZipFile(args.release_zip) as z:
        original = z.read('Assets/Teleology/Editor/Builder.cs').decode('utf-8-sig')
        if z.read('Assets/Teleology/Editor/SDMeshCore.cs') != (src/'SDMeshCore.cs').read_bytes():
            raise ValueError('SDMeshCore changed. This test requires identical shared code.')
        expected = z.read('Tests/Runtime/Geometry13-result.txt').decode('utf-8-sig')
    candidate = (src/'Builder.cs').read_text(encoding='utf-8-sig')
    print('0.13.0 vs candidate, same Builder source:', candidate == original, flush=True)
    with tempfile.TemporaryDirectory() as temp:
        planner = (src/'Planner.cs').read_text(encoding='utf-8-sig')
        policy = planner[planner.index('internal const int FacesPerPoint'):
                         planner.index('internal const string MovingShader')]
        storage = 'static class Planner { ' + policy.replace('Builder.ProxyMetrics','After.ProxyMetrics')+'}\n'
        geometry = (src/'SDGeometryTrial.cs').read_text(encoding='utf-8-sig')
        routes = geometry[geometry.index('internal sealed class SDGeometryTrial'):
                          geometry.index('static bool Supported(')]
        routes += ('public void TestEligibility(){if(!competing || cohort!=null)throw new Exception();'
                   'available.UnionWith(Routes);} }\n')
        routes += (runtime/'RouteCheck.cs').read_text(encoding='utf8')
        unit = Path(temp)/'Proxy.cs'
        unit.write_text((runtime/'ProxyMock.cs').read_text(encoding='utf8')+
                        extract(original,'Before')+extract(candidate,'After')+
                        storage+routes+(runtime/'ProxyCheck.cs').read_text(encoding='utf8'), encoding='utf8')
        dll = unit.with_suffix('.dll')
        dll.with_suffix('.runtimeconfig.json').write_text(config, encoding='utf8')
        rsp = unit.with_suffix('.rsp')
        opts = ['-nologo', '-optimize+', '-nostdlib', '-nowarn:0649', '-langversion:latest',
                '-define:UNITY_EDITOR,UNITY_6000_0_OR_NEWER', '-out:'+str(dll), *references,
                str(src/'SDMeshCore.cs'), str(src/'SDTrialPolicy.cs'), str(unit)]
        rsp.write_text(''.join('"'+v+'"\n' for v in opts), encoding='utf8')
        subprocess.run([dotnet, str(compiler), '-noconfig', '@'+str(rsp)], env=env, check=True)
        actual = subprocess.check_output([dotnet, str(dll)], env=env, text=True)
        print(actual)
        if actual.splitlines() != expected.splitlines():
            raise ValueError("Mock geometry results diverge from 0.13.0 Geometry13-result.txt")
        print('PASS same-release regression. No comparison with 0.12.0.')


if __name__ == '__main__':
    main()