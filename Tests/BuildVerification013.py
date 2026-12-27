"""Create a test-only package from the pristine 0.13.0 distribution, retaining all GUIDs."""
import argparse
import copy
import gzip
import hashlib
import io
from pathlib import Path
import tarfile
import time

RELEASE = "e5ab4fe2e7d319523cbf3f651b452e2b2de4c751e7a985dd998baac6fb319295"
ROOT = Path(__file__).resolve().parents[1]


def build(source, dest):
    if hashlib.sha256(source.read_bytes()).hexdigest() != RELEASE:
        raise ValueError("Expected the original 0.13.0 unitypackage")
    stream = io.BytesIO()
    changed = []
    modified = int(time.time())
    with tarfile.open(source, "r:gz") as origin:
        paths = {entry.name.split("/")[0]: origin.extractfile(entry).read().decode()
                 for entry in origin if entry.name.endswith("/pathname")}
        if len(paths) != 106:
            raise ValueError("Unexpected package inventory")
        with tarfile.open(fileobj=stream, mode="w", format=tarfile.USTAR_FORMAT) as output:
            for entry in origin:
                member = copy.copy(entry)
                if member.isdir():
                    output.addfile(member)
                    continue
                data = origin.extractfile(entry).read()
                guid, kind = member.name.split("/")
                if kind == "asset":
                    path = paths[guid]
                    content = (ROOT / path).read_bytes()
                    if data != content:
                        changed.append(path)
                        # Unity may reuse an old compiled assembly if every asset has the same
                        # timestamp as the source release, even when the file bytes change.
                        member.mtime = modified
                    data = content
                member.size = len(data)
                output.addfile(member, io.BytesIO(data))
    # Keep the gzip filename flag clear. A package with the same tar payload
    # but an embedded filename produced a completed import with zero items.
    with dest.open("xb") as raw:
        with gzip.GzipFile(filename="", fileobj=raw, mode="wb", mtime=0) as package:
            package.write(stream.getvalue())
    with tarfile.open(source, "r:gz") as origin, tarfile.open(dest, "r:gz") as candidate:
        if origin.getnames() != candidate.getnames():
            raise ValueError("Package inventory changed")
        for entry in candidate:
            if entry.isdir():
                continue
            guid, kind = entry.name.split("/")
            expected = ((ROOT / paths[guid]).read_bytes() if kind == "asset"
                        else origin.extractfile(entry.name).read())
            if candidate.extractfile(entry).read() != expected:
                raise ValueError(entry.name)
    print(f"Verified {len(paths)} GUIDs, {len(changed)} changed assets")
    print(*changed, sep="\n")
    print("SHA-256", hashlib.sha256(dest.read_bytes()).hexdigest())


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path)
    parser.add_argument("dest", type=Path, help="New local .unitypackage (must not exist)")
    args = parser.parse_args()
    build(args.source, args.dest)
