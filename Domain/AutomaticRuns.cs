using System.Collections.Generic;

namespace SoundCalcs.Domain
{
    /// <summary>
    /// Which calculations "Calculate again after every change" may start: one for each state of an area's inputs. A run the user stopped, or
    /// one that failed, is not started again before something changes, and results that cannot be stored do not start runs forever.
    /// </summary>
    public class AutomaticRuns
    {
        // The AreaFingerprint of the inputs last started, by area
        private readonly Dictionary<string, string> _started = new Dictionary<string, string>();

        /// <summary>Whether the area has not been started with inputs of this <see cref="AreaFingerprint"/> yet.</summary>
        public bool MayStart(string areaId, string fingerprint) =>
            !_started.TryGetValue(areaId, out string last) || last != fingerprint;

        /// <summary>A run with these inputs was started, by the user or by itself.</summary>
        public void Started(string areaId, string fingerprint) => _started[areaId] = fingerprint;

        /// <summary>The last run was ended because something changed, not by the user: the same inputs may run again.</summary>
        public void Superseded(string areaId) => _started.Remove(areaId);

        public void Clear() => _started.Clear();
    }
}
