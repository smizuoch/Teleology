"""Run the standalone C# tests without Unity. Requires a .NET 8 runtime and Roslyn 4.8+.
With a .NET 8 SDK installed: python Tests/RunChecks011.py
For a separate compiler add --dotnet path/to/dotnet --csc path/to/csc.dll.
No packages are installed. Writes temporary executables outside the source tree.
"""
if __package__:
    from . import RunChecks012 as checks
else:
    import RunChecks012 as checks

suites = {name: checks.suites[name] for name in (
    'SDTiming', 'SDTimingWindow', 'SDLayoutCosts', 'SDPortfolio', 'SDTrialPolicy',
    'SDPrecision', 'SDSplit', 'SDMesh', 'SDAutoSearch', 'SDOcc'
)}

def main():
    checks.run(suites, __doc__, strict=False)

if __name__=='__main__': main()
