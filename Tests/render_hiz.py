"""Exercise Moving and Resident SD_HIZ using a real C# baked atlas and EGL.
Compile Tests/HiZTests.cs with Assets/Teleology/Editor/HiZMath.cs as a .NET 8
console executable and pass Tests/hiz.atlas as its first file argument to regenerate.
Run from archive root: python Tests/render_hiz.py /path/to/CGIncludes [atlas-path]
"""
from pathlib import Path
import sys
from render_common import ATLAS
from render_motion import main

if __name__=="__main__":
    atlas = Path(sys.argv[2]) if len(sys.argv)>2 else ATLAS
    main(atlas.read_bytes())
