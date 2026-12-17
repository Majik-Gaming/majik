using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Players;
using Majik.Core.Targeting;

namespace Majik.Core.Effects;

/// <summary>
/// CR 508.1c, 509.1b — what one offer of a declaration has already read of what its players control. A condition that
/// asks only that ("you control a Vampire", "you control another Giant") reads the permanents once for each player,
/// however many creatures carry it; "another" is then answered for each creature from what was read (CR 109.5). It is a
/// local of whoever makes the offer, passed down by reference; nothing of the game holds it, so it can't outlive the
/// state it was read from. The default shares nothing and allocates nothing: a single question is read as it is asked.
/// </summary>
internal struct DeclarationAnswers
{
    private readonly bool _shares;
    private Counts? _counts;
    private Dictionary<(Player Seat, ContinuousEffectsService Effects), uint>? _landwalkLands;

    public uint LandsForLandwalk(Player defender, ContinuousEffectsService? effects)
    {
        if (!_shares || effects is null) return LandwalkEvasion.LandsOf(defender, effects);

        // CR 802.2: each attack has its own defending seat. Share the scan only for that seat and layer service.
        var lands = _landwalkLands ??= [];
        var key = (defender, effects);
        if (!lands.TryGetValue(key, out var matches))
        {
            matches = LandwalkEvasion.LandsOf(defender, effects);
            lands.Add(key, matches);
        }
        return matches;
    }

    private DeclarationAnswers(bool shares) => _shares = shares;

    public static DeclarationAnswers ForOneOffer() => new(shares: true);

    public bool Picks(Selector selector, in LiveScope scope, Permanent permanent, ref long reads)
    {
        if (!_shares || selector is not SourceSelector { Filter: var condition } || scope.You is null
            || !LiveDefinition.AsksOnlyWhatYouControl(condition))
        {
            reads++;
            return LiveDefinition.Picks(selector, scope, permanent);
        }

        var counts = _counts ??= new Counts();
        var before = counts.Reads;
        var picked = LiveDefinition.Picks(selector, scope, permanent, counts);
        reads += counts.Reads - before;
        return picked;
    }

    // Cache only the battlefield scan. LiveDefinition.Matches still evaluates every condition and threshold.
    internal sealed class Counts
    {
        private readonly Dictionary<(ObjectFilter Matching, int Needed, Player You), (int Count, Card? First)> _found = [];

        internal int Reads => _found.Count;

        internal int CountControlled(ObjectFilter matching, int needed, in LiveScope scope)
        {
            // "Another" is shared only for an existence check. Count up to two with the source included.
            // With two hits there is always another. With one, its identity decides for each source.
            var other = LiveDefinition.LeavesTheSourceOut(matching);
            var key = (matching, needed, scope.You!);
            if (!_found.TryGetValue(key, out var found))
            {
                var count = LiveDefinition.CountControlled(matching, other ? 2 : needed, scope with { Source = null }, out var first);
                _found.Add(key, found = (count, first));
            }
            return other && found.Count == 1 && ReferenceEquals(found.First, scope.Source) ? 0 : found.Count;
        }
    }
}
