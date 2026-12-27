"""Compare CPU outputs and timings with the previous Teleology 0.12.0 fix release.
Usage with .NET 8 SDK and Python 3: python Tests/RunPerformance.py path/to/baseline.zip
"""
import argparse
import hashlib
import subprocess
import tempfile
import zipfile
from pathlib import Path
from RunChecks012 import toolchain, tests, src

baseline='456ef4c41dff0a814e19ec4c41b3e4aa4474be3692d08bb650136f0a0b4e2023'
suites={
    'Visibility':'HiZMath SDOccMath',
    'Mesh':'SDMeshCore SDMeshPartition Spatial',
    'Search':'SDLayoutCosts SDLayoutEvolution SDPortfolio SDSearchLoop SDTrialPolicy SDSurrogate Spatial'
}

def compare():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('baseline',type=Path)
    parser.add_argument('--only',choices=suites)
    args,dotnet,env,compiler,config,references=toolchain(parser)
    env['DOTNET_TieredCompilation']='0'
    if hashlib.sha256(args.baseline.read_bytes()).hexdigest()!=baseline:
        parser.error('Requires the unmodified 0.12.0 fix ZIP, SHA-256 '+baseline)
    bench=tests/'Performance'
    with tempfile.TemporaryDirectory() as temp, zipfile.ZipFile(args.baseline) as old:
        work=Path(temp)
        for suite,units in suites.items():
            if args.only and args.only!=suite:
                continue
            print(suite,flush=True)
            files=[bench/(suite+'.cs')]
            search=suite=='Search'
            for previous,tag in [(True,'Before' if search else 'Prior'),(False,'After' if search else 'Teleology')]:
                for name in units.split()+(['SearchInput'] if search else []):
                    filename=name+'.cs'
                    if name=='SearchInput':
                        code=(bench/filename).read_text(encoding='utf-8')
                    elif previous or (search and name=='Spatial'):
                        code=old.read('Assets/Teleology/Editor/'+filename).decode('utf-8')
                    else:
                        code=(src/filename).read_text(encoding='utf-8')
                    path=work/(tag+filename)
                    path.write_text(code.replace('Teleology',tag),encoding='utf-8')
                    files.append(path)
            dll=work/(suite+'.dll')
            dll.with_suffix('.runtimeconfig.json').write_text(config,encoding='utf-8')
            flags=['-langversion:9','-target:exe','-nostdlib','-optimize+','-nowarn:0649',
                   '-define:UNITY_EDITOR,UNITY_6000_0_OR_NEWER','-out:'+str(dll)]
            rsp=work/'build.rsp'
            rsp.write_text('\n'.join('"'+str(v)+'"' for v in flags+references+files),encoding='utf-8')
            subprocess.run([dotnet,str(compiler),'-noconfig','-nologo','@'+str(rsp)],env=env,check=True)
            subprocess.run([dotnet,str(dll)],env=env,check=True)

if __name__=='__main__':
    compare()
