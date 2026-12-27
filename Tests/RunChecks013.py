"""Teleology 0.13.0 logic regression suite. Same .NET 8 options as RunChecks012.py."""
from pathlib import Path
from RunChecks012 import run, src, suites, layout

def audit(tmp):
    source=(src/'SDSceneAudit.cs').read_text(encoding='utf-8')
    method=source[source.index('internal static (int count,'):source.index('internal static void Append(')]
    path=Path(tmp)/'Geometry.cs'
    path.write_text('using System.Collections.Generic;namespace Teleology { static class SDSceneAudit { '+method+'}}',encoding='utf-8')
    return [path]

def scenario(tmp):
    source=(src/'SDScenarioSuite.cs').read_text(encoding='utf-8')
    body=source[source.index('sealed class Pass'):source.index('internal static SDScenarioSuite Capture(')]
    verify=source[source.index('internal bool Verify('):source.index('#endif')]
    path=Path(tmp)/'Scenarios.cs'
    path.write_text("""using System; using System.Text; using System.Collections.Generic;
using System.Runtime.InteropServices; using System.Security.Cryptography;
namespace Teleology { sealed class SDScenarioSuite { """+body+"""
public void Fixture(SDQuality q) {
  var p=new Pass{Label="case",Quality=q,A=new double[]{10,10},A2=new double[]{10,10}};
  p.Reference=p.Signature(); passes.Add(p); checkTiming=true;
}
"""+verify,encoding='utf-8')
    return [path]

if __name__=='__main__':
    run(dict(suites,SDGeometry13=layout,SDVisibilityCore='SDVisibilityCore HiZMath',
             SDRuntimeMetrics='SDRuntimeMetrics SDTrialPolicy',SDSceneAudit='',SDScenario='SDTrialPolicy SDPrecision'),
        __doc__,True,{'SDSceneAudit':audit,'SDScenario':scenario})
