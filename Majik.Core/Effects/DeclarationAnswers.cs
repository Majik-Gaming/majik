using Majik.Core.Cards;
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
    // How many of a player's permanents match, counted no further than one past what is needed, and the first of them:
    // enough to answer for any creature, whether or not it leaves itself out.
    private readonly record struct Found(int Count, Card? First);

    private readonly bool _shares;
    private Dictionary<(ObjectFilter Matching, int Needed, Player You), Found>? _found;

    private DeclarationAnswers(bool shares) => _shares = shares;

    public static DeclarationAnswers ForOneOffer() => new(shares: true);

    /// <summary><see cref="LiveDefinition.Picks"/>, counting in <paramref name="reads"/> each time the game is read for
    /// it. A selector whose condition is about the creature itself ("enchanted", "counters on it") is read every
    /// time.</summary>
    public bool Picks(Selector selector, in LiveScope scope, Permanent permanent, ref long reads)
    {
        if (!_shares || selector is not SourceSelector { Filter: var condition } || scope.You is not { } you
            || !LiveDefinition.AsksOnlyWhatYouControl(condition))
        {
            reads++;
            return LiveDefinition.Picks(selector, scope, permanent);
        }

        return ReferenceEquals(permanent, scope.Source) && Holds(condition, scope, permanent, you, ref reads);
    }

    // Only the kinds AsksOnlyWhatYouControl lets through.
    private bool Holds(ObjectFilter condition, in LiveScope scope, Permanent source, Player you, ref long reads)
    {
        switch (condition)
        {
            case ObjectFilter.Not not: return !Holds(not.A, scope, source, you, ref reads);
            case ObjectFilter.And and:
                return Holds(and.A, scope, source, you, ref reads) && Holds(and.B, scope, source, you, ref reads);
            case ObjectFilter.Or or:
                return Holds(or.A, scope, source, you, ref reads) || Holds(or.B, scope, source, you, ref reads);
            case ObjectFilter.YouControlSeveral several:
                return Read(several.Matching, several.Count, scope, you, ref reads).Count >= several.Count;
            default:
                var matching = ((ObjectFilter.YouControlOne)condition).Matching;
                var found = Read(matching, 1, scope, you, ref reads);
                return LiveDefinition.LeavesTheSourceOut(matching)
                    ? found.Count > 1 || found.Count == 1 && !ReferenceEquals(found.First, source)
                    : found.Count > 0;
        }
    }

    // Read with no source, so "another" keeps nothing out: each creature leaves itself out of the answer above.
    private Found Read(ObjectFilter matching, int needed, in LiveScope scope, Player you, ref long reads)
    {
        if (_found is not null && _found.TryGetValue((matching, needed, you), out var known)) return known;
        reads++;
        var count = LiveDefinition.CountControlled(matching, needed + 1, scope with { Source = null }, out var first);
        return (_found ??= [])[(matching, needed, you)] = new(count, first);
    }
}
