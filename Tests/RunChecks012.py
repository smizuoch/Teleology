"""Run the standalone C# tests without Unity. Requires a .NET 8 runtime and Roslyn 4.8+.
With a .NET 8 SDK installed: python Tests/RunChecks012.py
For a separate compiler add --dotnet path/to/dotnet --csc path/to/csc.dll.
No packages are installed. Writes temporary executables outside the source tree.
"""
import argparse, json, os, re, shutil, subprocess, tempfile
from pathlib import Path

tests = Path(__file__).resolve().parent
src = tests.parent/'Assets'/'Teleology'/'Editor'
layout = 'SDLayoutCosts SDPortfolio Spatial SDLayoutEvolution'
mesh = 'SDMeshPartition SDMeshCore'
suites = {
    'SDTiming':'SDTimingCore',
    'SDTimingWindow':'SDTimingCore SDFrameProfile TimingWindow',
    'SDLayoutCosts':layout,
    'SDLayoutEvolution':layout,
    'SDHoldout':'SDFinalChecks SDPrecision',
    'SDSurrogate':'SDSurrogate',
    'SDSearchLoop':'SDSearchLoop SDTrialPolicy SDSurrogate',
    'SDVertexSearch':'SDMeshCore SDMeshPartition',
    'SDIntegration':'SDSearchLoop SDSurrogate SDTrialPolicy SDLayoutEvolution SDLayoutCosts SDPortfolio Spatial SDLocalHistory',
    'SDPortfolio':'SDPortfolio',
    'SDTrialPolicy':'SDTrialPolicy',
    'SDPrecision':'SDPrecision',
    'SDSplit':mesh,
    'SDMesh':mesh,
    'SDAutoSearch':'SDAutoSearch Spatial',
    'SDOcc':'SDOccMath'
}
def toolchain(args):
    args.add_argument('--dotnet',default=shutil.which('dotnet'))
    args.add_argument('--csc',type=Path)
    a=args.parse_args()
    if not a.dotnet: args.error("Specify --dotnet")
    dotnet=str(Path(shutil.which(a.dotnet) or a.dotnet).resolve())
    env=dict(os.environ,DOTNET_ROOT=str(Path(dotnet).parent),DOTNET_ROLL_FORWARD='Major',DOTNET_CLI_TELEMETRY_OPTOUT='1')
    def listing(flag):
        return subprocess.check_output([dotnet,flag],text=True,env=env)
    runtimes=re.findall(r'Microsoft\.NETCore\.App (8\.0\.\d+) \[([^\]]+)\]',listing('--list-runtimes'))
    if not runtimes: args.error("Requires .NET 8 runtime")
    version,base=runtimes[-1]
    runtime=Path(base)/version
    compiler=a.csc
    if not compiler:
        sdks=re.findall(r'^(8\.0\.\d+) \[([^\]]+)\]',listing('--list-sdks'),re.M)
        if not sdks: args.error("Specify --csc or install .NET 8 SDK")
        sdk,folder=sdks[-1]
        compiler=Path(folder)/sdk/'Roslyn'/'bincore'/'csc.dll'
    runtime_config=json.dumps({'runtimeOptions':{'tfm':'net8.0','framework':
        {'name':'Microsoft.NETCore.App','version':version}}})
    references=['-r:'+str(lib) for lib in sorted(runtime.glob('*.dll'))
                if '.Native.' not in lib.name and lib.name.startswith(('System.','Microsoft.','WindowsBase.','mscorlib.','netstandard.'))]
    return a,dotnet,env,compiler,runtime_config,references

def run(suites, description, strict, fixtures=None):
    _,dotnet,env,compiler,runtime_config,references=toolchain(argparse.ArgumentParser(description=description))
    with tempfile.TemporaryDirectory() as temp:
        rsp=Path(temp)/'build.rsp'
        sample=Path(temp)/'Example012.tsv'
        for name,parts in suites.items():
            dll=Path(temp)/(name+'.dll')
            dll.with_suffix('.runtimeconfig.json').write_text(runtime_config)
            defines='UNITY_EDITOR,UNITY_6000_0_OR_NEWER'+(',SD_TIMING_TEST' if name=='SDTimingWindow' else '')
            files=[src/(f+'.cs') for f in parts.split()]+[tests/(name+'Tests.cs')]
            if fixtures and name in fixtures: files+=fixtures[name](temp)
            flags=['-langversion:9','-target:exe','-nostdlib','-optimize+','-define:'+defines,'-out:'+str(dll)]
            if name in {'SDSplit','SDVertexSearch','SDIntegration','SDGeometry13'}:flags+=['-nowarn:0649']
            rsp.write_text('\n'.join('"'+str(v)+'"' for v in flags+references+files),encoding='utf-8')
            subprocess.run([dotnet,str(compiler),'-noconfig','-nologo','@'+str(rsp)],check=True,env=env)
            out=subprocess.check_output([dotnet,str(dll)]+([str(sample)] if name=='SDIntegration' else []),text=True,env=env)
            if name=='SDIntegration' and sample.read_text(encoding='utf-8')!=(tests/'Example012.tsv').read_text(encoding='utf-8'):
                raise ValueError('Search trace differs from fixture')
            if 'PASS' not in out: raise RuntimeError(name+" returned no result")
            print(name,next(x for x in reversed(out.splitlines()) if 'PASS' in x),flush=True)
            logname='SDOccTests' if name=='SDOcc' else name
            if out.strip()!=(tests/(logname+'-result.txt')).read_text(encoding='utf-8').strip():
                if strict: raise RuntimeError(name+' output differs from saved log. Check locale or runtime version.\n'+out)
                print('Output text differs from saved log. Check locale or runtime version.')
                print(out)
    print('PASS',len(suites),'standalone suites. No Unity Editor or VRChat client executed.')

def main():
    run(suites, __doc__, strict=True)

if __name__=='__main__': main()
