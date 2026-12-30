using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class ObjectDamageTargets() : TargetChoice(83, 63, 63, 63)
{
    internal override IReadOnlyList<object>? Pick(GameContext game, Player self, TargetRequest request,
        ref object? aim, IEnumerable<object>? ranked)
    {
        if (request is ObjectDamageAmountTargetRequest counted)
            return CountedDamageWorth.Best(self, counted.Dealer, counted.Amount, request.LegalCandidates,
                sourceInfo: counted.Traits) is { } target ? [target] : request.MinTargets == 0 ? [] : null;
        if (request is not ObjectDamageTargetRequest damage) return null;
        if (damage.Dealer is { } picked)
            return CountedDamageWorth.Best(self, picked, picked.GetEffectivePower(), request.LegalCandidates) is { } hit
                ? [hit] : null;

        return ObjectAmountWorth.BestDealer(self, request.LegalCandidates, damage.Recipients, damage.MustBeAnother)
            is { } dealer ? [dealer] : null;
    }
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
