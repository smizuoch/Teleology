"""Re-run both sets of translated shader tests, comparing their raw render buffers."""
import argparse
import hashlib
import json
import linecache
from pathlib import Path
import runpy
import subprocess
import sys
import tempfile
from zipfile import ZipFile
from RunRuntimeChecks import tests
previous = 'e5125492d2d5cf81ab0cf81b59f8e7d6d37b72cf49d4d5ecb064392b20b63016'

suites = ('render_shader', 'render_motion', 'render_hiz', 'render_live', 'render_layers',
          'render_expansion', 'render_pair', 'render_lv_geometry', 'render_vrclv',
          'shared_lighting', 'particle_occlusion', 'particle_render')


def capture(target, suite, *args):
    import numpy as np
    original = np.frombuffer
    rows = []
    script = Path('Tests') / (suite+'.py')
    sys.argv = [str(script), *args]
    sys.path.insert(0, str(script.parent.resolve()))

    def record(*a, **kw):
        data = original(*a, **kw)
        caller = sys._getframe(1)
        path = Path(caller.f_code.co_filename)
        if path.parent.name == 'Tests' and data.dtype in ('float32', 'uint8'):
            line = linecache.getline(str(path), caller.f_lineno).strip()
            name = line.partition('=')[0].strip()
            if (name in ('color', 'img', 'v', 'rendered', 'data', 'actual', 'result', 'pixels') or
                    line.startswith('return np.frombuffer(')) and 'np.frombuffer(' in line:
                if data.size % 4:
                    raise ValueError('Not an RGBA buffer')
                rows.append([path.name, str(data.dtype), data.size//4, hashlib.sha256(data.tobytes()).hexdigest()])
        return data

    np.frombuffer = record
    runpy.run_path(str(script), run_name='__main__')
    if not rows:
        raise ValueError('No captured buffers for '+suite)
    Path(target).write_text(json.dumps(rows), encoding='utf8')


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('baseline', type=Path)
    p.add_argument('includes', type=Path)
    p.add_argument('--gpv', type=Path)
    p.add_argument('--only', nargs='+', choices=suites)
    a = p.parse_args()
    if hashlib.sha256(a.baseline.read_bytes()).hexdigest() != previous:
        p.error('Expected previous ZIP with SHA-256 '+previous)
    if a.only and 'particle_render' in a.only and not a.gpv:
        p.error('particle_render requires --gpv')
    with tempfile.TemporaryDirectory() as tmp:
        root = Path(tmp).resolve()
        with ZipFile(a.baseline) as z:
            z.extractall(root)
        for name in a.only or suites:
            args = [str(a.includes.resolve())]
            if name == 'particle_render':
                if not a.gpv:
                    print('Skipped particle_render. Supply --gpv to include it.')
                    continue
                args.append(str(a.gpv.resolve()))
            def run(cwd):
                out = root/'capture.json'
                out.unlink(missing_ok=True)
                subprocess.run([sys.executable, '-B', str(Path(__file__).resolve()), '--capture',
                                str(out), name, *args], cwd=cwd, stdout=subprocess.DEVNULL, check=True)
                return json.loads(out.read_text())
            before, after = run(root), run(tests.parent)
            if before != after:
                raise ValueError('Render buffer mismatch in '+name)
            print(name, len(after), sum(r[2] for r in after), 'match', flush=True)


if __name__ == '__main__':
    if sys.argv[1:2] == ['--capture']:
        capture(*sys.argv[2:])
    else:
        main()
