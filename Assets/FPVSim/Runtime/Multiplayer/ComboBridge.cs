using System.Collections.Generic;
using FPVSim.Net;

namespace FPVSim
{
    /// <summary>Combat on a race track: the race bridge (track, times) and the combat bridge (rockets) on one session.</summary>
    public class ComboBridge : IModeBridge
    {
        readonly IModeBridge a, b;

        public ComboBridge(IModeBridge race, IModeBridge combat) { a = race; b = combat; }

        public void Begin(NetSession s) { a.Begin(s); b.Begin(s); }
        public void Tick() { a.Tick(); b.Tick(); }
        public void End() { b.End(); a.End(); }

        public IEnumerable<string> Lines()
        {
            foreach (var l in a.Lines()) yield return l;
            bool first = true;
            foreach (var l in b.Lines()) { if (first) { first = false; continue; } yield return l; }   // one header is enough
        }
    }
}
