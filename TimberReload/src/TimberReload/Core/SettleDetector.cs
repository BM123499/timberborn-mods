using System.Collections.Generic;
using System.Linq;

namespace TimberReload.Core
{
    /// <summary>True once two observations in a row agree, so a build caught halfway is not applied.</summary>
    public sealed class SettleDetector
    {
        private IReadOnlyDictionary<string, string> _last;

        public bool Observe(IReadOnlyDictionary<string, string> snapshot)
        {
            var settled = snapshot != null && _last != null && snapshot.Count == _last.Count
                && snapshot.All(f => _last.TryGetValue(f.Key, out var hash) && hash == f.Value);
            _last = snapshot;
            return settled;
        }
    }
}
