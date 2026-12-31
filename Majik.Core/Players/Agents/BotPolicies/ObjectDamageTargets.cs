using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class ObjectDamageTargets() : TargetChoice(83, 63, 63, 63)
{
    internal override IReadOnlyList<object>? Pick(GameContext game, Player self, TargetRequest request,
        ref object? aim, IEnumerable<object>? ranked)
    {
        if (request is ObjectDamageAmountTargetRequest counted)
            return PickCounted(game, self, counted);
        if (request is not ObjectDamageTargetRequest damage) return null;
        if (damage.Dealer is { } picked)
            return CountedDamageWorth.Best(self, picked, picked.GetEffectivePower(), request.LegalCandidates) is { } hit
                ? [hit] : null;

        return ObjectAmountWorth.BestDealer(self, request.LegalCandidates, damage.Recipients, damage.MustBeAnother)
            is { } dealer ? [dealer] : null;
    }

    private static IReadOnlyList<object>? PickCounted(GameContext game, Player self, ObjectDamageAmountTargetRequest request)
    {
        var canRepeat = request.Effect is EffectDef.DealDamage
            { Amount: QuantityDef.TriggeringEventAmount { Kind: CardText.Families.TriggerAmountKind.DamageReceived } };
        if (CountedDamageWorth.Best(self, request.Dealer, request.Amount, request.LegalCandidates,
                sourceInfo: request.Traits) is { } target) return [target];
        if (request.MinTargets == 0) return [];
        if (!canRepeat) return null;

        // Sending damage to a nonrepeating permanent ends the chain without costing life (CR 733.3).
        foreach (var opponent in OpponentThreat.Rank(game, self))
            if (request.LegalCandidates.Contains(opponent.Opponent)) return [opponent.Opponent];
        foreach (var candidate in request.LegalCandidates)
            if (candidate is Permanent permanent && !ReferenceEquals(permanent, request.Dealer)
                && !permanent.EffectiveAbilities.OfType<TriggeredAbility>().Any(RepeatsOnNoncombatDamage))
                return [permanent];
        if (request.LegalCandidates.Contains(self)) return [self];
        return request.LegalCandidates.FirstOrDefault(candidate => !ReferenceEquals(candidate, request.Dealer)) is { } other
            ? [other] : null;
    }

    private static bool RepeatsOnNoncombatDamage(TriggeredAbility ability) => ability.Definition is
        { When: TriggerDef.DamageReceivedSelf { CombatOnly: false }, Effect: var effect }
        && effect.IncludesDamage(static _ => true);
}

internal sealed record ObjectDamageAmountTargetRequest : TargetRequest
{
    internal ObjectDamageAmountTargetRequest(TargetRequest request, Card dealer, DamageSourceInfo traits, int amount)
        : base(request) => (Dealer, Traits, Amount) = (dealer, traits, amount);

    internal Card Dealer { get; }
    internal DamageSourceInfo Traits { get; }
    internal int Amount { get; }
}

internal sealed record ObjectDamageTargetRequest : TargetRequest
{
    internal ObjectDamageTargetRequest(TargetRequest request, Permanent? dealer, IReadOnlyList<object> recipients,
        bool mustBeAnother) : base(request) => (Dealer, Recipients, MustBeAnother) = (dealer, recipients, mustBeAnother);

    internal Permanent? Dealer { get; }
    internal IReadOnlyList<object> Recipients { get; }
    internal bool MustBeAnother { get; }
}
