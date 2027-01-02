using System.Collections.Immutable;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>Null passes the question on. An empty answer deliberately chooses no targets.</summary>
internal abstract class TargetChoice(int engine, int client = 0, int strategy = 0, int ranked = 0)
    : DecisionPolicy(engine, client, strategy)
{
    internal int RankedOrder => ranked;
    internal sealed override bool FirstAnswerWins => true;

    internal abstract IReadOnlyList<object>? Pick(GameContext game, Player self, TargetRequest request,
        ref object? aim, IEnumerable<object>? ranked);

    internal static IReadOnlyList<object>? First(
        ImmutableArray<TargetChoice> rules, GameContext game, Player self, TargetRequest request,
        ref object? aim, IEnumerable<object>? ranked = null)
    {
        for (var i = 0; i < rules.Length; i++)
            if (rules[i].Pick(game, self, request, ref aim, ranked) is { } picks)
                return picks;
        return null;
    }

    internal static IReadOnlyList<object>? ForRanked(GameContext game, TargetRequest request, IEnumerable<object> ranked)
    {
        object? aim = null;
        return First(CoreBotPolicies.TargetChoiceList.Ranked, game, game.Self, request, ref aim, ranked);
    }

    internal static TargetRequest Prepare(GameContext game, TargetRequest request, IReadOnlyList<Permanent> sacrificed) =>
        StandingDamageForecast.ForTargetRanking(game, HoldOwnSourceSacrificeCast.AvoidOwnFragileTargets(game,
            WardPricePolicy.Constrain(game, ExiledCastActivationPolicy.Constrain(AimedByXPolicy.Constrain(game,
                ConditionalTargetPolicy.Constrain(game, TargetPoolDefaults.WithoutSacrificed(request, sacrificed)))))));

    internal static object? CommittedAim(GameContext game, PriorityAction action, bool activation) =>
        CreatureSacrificeActivationPolicy.AimOf(action, game)
        ?? (activation ? TargetedDamageActivationPolicy.AimOf(action, game) : null)
        ?? (action is PriorityAction.ActivateAbility { Ability: ActivatedAbility delay }
            ? EndStepActivationWorth.Best(delay, game)?.Aim : null)
        ?? (action is PriorityAction.ActivateAbility
            { Ability: ActivatedAbility { Definition: ActivatedAbilityDef { Effect: EffectDef.PreventDamage or EffectDef.PreventAllDamageThisTurn } } shield }
            ? InstructionWorth.OfActivation(shield, game)?.Aim : null);

    internal static IEnumerable<Permanent> LostBeforeTargets(GameContext game, IActivatedAbility ability) =>
        CreatureSacrificeActivationPolicy.NoTargetFor(ability, game);
}
