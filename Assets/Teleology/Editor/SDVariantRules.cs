#if UNITY_EDITOR && UNITY_6000_0_OR_NEWER
using System;
using System.Linq;
using System.Collections.Generic;

namespace Teleology
{
    internal sealed class SDVariantRules
    {
        readonly HashSet<string> supported;
        readonly Dictionary<string,HashSet<string>> needs=new Dictionary<string,HashSet<string>>(StringComparer.Ordinal);
        internal bool Seen { get; private set; }
        internal bool Observed { get; private set; }
        internal SDVariantRules(IEnumerable<string> keys)
        {
            supported=new HashSet<string>(keys,StringComparer.Ordinal);
        }
        internal string Key(IEnumerable<string> names)=>string.Join(" ",names.Where(supported.Contains)
            .Distinct(StringComparer.Ordinal).OrderBy(k=>k,StringComparer.Ordinal));
        internal string Add(IEnumerable<string> names)
        {
            string key=Key(names);
            if(!needs.ContainsKey(key))needs.Add(key,new HashSet<string>(StringComparer.Ordinal));
            return key;
        }
        internal void Begin()=>Seen=true;
        internal void Observe(IEnumerable<string> names,string tier)
        {
            Seen=Observed=true;
            if(needs.TryGetValue(Key(names),out var found))found.Add(tier);
        }
        internal string Status(string key)=>!Seen?"NO_CALLBACK":!Observed?"NO_D3D_DATA":
            needs[key].Count==0?"NOT_OBSERVED":"OBSERVED "+string.Join(",",needs[key].OrderBy(x=>x,StringComparer.Ordinal));
    }
}
#endif
