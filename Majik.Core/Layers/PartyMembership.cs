using System.Numerics;

namespace Majik.Core.Layers;

/// <summary>CR 700.8. Each creature adds at most one distinct role to the set of possible parties.</summary>
internal struct PartyMembership()
{
    // Bit n says the set of roles encoded by n is achievable.
    private int _reachable = 1;

    internal bool Include(bool cleric, bool rogue, bool warrior, bool wizard)
    {
        var before = _reachable;
        if (cleric) _reachable |= (before & 0x5555) << 1;
        if (rogue) _reachable |= (before & 0x3333) << 2;
        if (warrior) _reachable |= (before & 0x0f0f) << 4;
        if (wizard) _reachable |= (before & 0x00ff) << 8;
        return (_reachable & 0x8000) != 0;
    }

    internal readonly int Size
    {
        get
        {
            var best = 0;
            for (uint roles = 1; roles < 16; roles++)
                if ((_reachable & (1 << (int)roles)) != 0) best = Math.Max(best, BitOperations.PopCount(roles));
            return best;
        }
    }
}
