using System.Collections.Immutable;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>Null passes the question on. An empty answer deliberately chooses no targets.</summary>
internal abstract class TargetChoice(int engine, int client = 0, int strategy = 0) : DecisionPolicy(engine, client, strategy)
{
    internal abstract IReadOnlyList<object>? Pick(GameContext game, Player self, TargetRequest request, ref object? aim);

    internal static IReadOnlyList<object>? First(
        ImmutableArray<TargetChoice> rules, GameContext game, Player self, TargetRequest request, ref object? aim)
    {
        for (var i = 0; i < rules.Length; i++)
            if (rules[i].Pick(game, self, request, ref aim) is { } picks)
                return picks;
        return null;
    }

    internal static TargetRequest Prepare(GameContext game, TargetRequest request, IReadOnlyList<Permanent> sacrificed) =>
        WardPricePolicy.Constrain(game, ExiledCastActivationPolicy.Constrain(AimedByXPolicy.Constrain(game,
            TargetPoolDefaults.WithoutSacrificed(request, sacrificed))));

    internal static object? CommittedAim(GameContext game, PriorityAction action, bool activation) =>
        CreatureSacrificeActivationPolicy.AimOf(action, game)
        ?? (activation ? TargetedDamageActivationPolicy.AimOf(action, game) : null);

    internal static IEnumerable<Permanent> LostBeforeTargets(GameContext game, IActivatedAbility ability) =>
        CreatureSacrificeActivationPolicy.NoTargetFor(ability, game);
}
