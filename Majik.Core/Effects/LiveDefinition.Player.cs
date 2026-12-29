using Majik.Core.Targeting;

namespace Majik.Core.Effects;

internal static partial class LiveDefinition
{
    private static bool TurnCountMeets(ObjectFilter.TurnCountAtLeast count, in LiveScope scope) =>
        scope.You is { IsInGame: true } player && count.Count.For(player) >= count.Minimum;

    private static bool SourceMatches(ObjectFilter condition, in LiveScope scope) =>
        scope.Source is { } source && !scope.SourceHasLeft
        && (condition.ReadsOnlyPlayerFacts && scope is { Effects: { } effects, Roster: null, ProposedSpell: null, Entering: null }
            ? effects.ReadPlayerGuard(condition, scope, source)
            : Matches(condition, scope, source));
}
