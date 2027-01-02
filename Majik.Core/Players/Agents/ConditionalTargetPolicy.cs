using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents;

/// <summary>"... if it's blue" and "... if its mana value is 2 or less" are no targeting restriction, so a person may aim at anything (CR 115.1, 608.2c). A bot aims only
/// at what the instruction would act on. Both bots narrow their request with this.</summary>
internal static class ConditionalTargetPolicy
{
    internal static TargetRequest Constrain(GameContext game, TargetRequest request)
    {
        if (game.Stack.BeingCast.LastOrDefault(c => ReferenceEquals(c.Caster, game.Self)) is not { } cast) return request;
        var (instruction, _) = TargetEffect.InstructionOf(
            request.Effect ?? cast.Definition?.Effect ?? game.SpellDefinitions?.Invoke(cast.Card, game.Self)?.Effect,
            request, request.RequirementIndex);
        return Passing(game, instruction, request.LegalCandidates) is { } passing && passing.Count >= request.MinTargets
            ? request.WithCandidates(passing) : request;
    }

    /// <summary>The candidates <paramref name="instruction"/> would act on as the board is now; null when it checks nothing.</summary>
    internal static List<object>? Passing(GameContext game, EffectDef? instruction, IEnumerable<object> candidates)
    {
        if (instruction is EffectDef.Conditional { Condition: ConditionDef.TargetIs test }) return Passing(game, test, candidates);
        return instruction is EffectDef.Destroy { Who: Affected.Target, OnlyWithManaValue: { Value.Printed: { } value } only }
            ? [.. candidates.Where(candidate => candidate is Permanent permanent && only.Admits(permanent.GetEffectiveManaValue(), value))]
            : null;
    }

    /// <summary>The candidates <paramref name="test"/> admits as the board is now.</summary>
    internal static List<object> Passing(GameContext game, ConditionDef.TargetIs test, IEnumerable<object> candidates)
    {
        var scope = new LiveScope(null, game.Self, game.Self.Game?.Services.Effects);
        return [.. candidates.Where(candidate => test.Admits(candidate, scope, game.Self))];
    }
}
