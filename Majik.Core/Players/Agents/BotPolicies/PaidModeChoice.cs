using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Game.Casting;
using Majik.Core.Game.Offering;
using Majik.Core.Players.Agents.BotPolicies;

namespace Majik.Core.Players.Agents;

/// <summary>Values the reuse or additional modes against the extra resources the cast takes (CR 601.2b).</summary>
internal sealed class PaidModeChoice() : CastHold(95, 95)
{
    internal override bool Holds(ref CastHoldQuestion cast) =>
        cast.Additional is { Count: > 0 }
        && !Worth(cast.Game, cast.Card, cast.Alternative, cast.Additional,
            cast.Game.SpellDefinitions?.Invoke(cast.Card, cast.Self));

    // This is considered only after the policy has judged the trade worthwhile.
    internal static double PriorityBonus(IReadOnlyList<IAdditionalCost>? costs) =>
        costs?.OfType<OptionalCastPayment>().FirstOrDefault() is { } paid ? paid.Times * 0.25 : 0;

    internal override PriorityAction.CastSpell? PreferOffer(ICard card, IAlternativeCost? alternative, GameContext game)
    {
        if (OptionalCastPriceDef.FaceOf(card) is { } face && OptionalCastPriceDef.Of(face) is { Kind: not OptionalPriceKind.Bargain })
        {
            var offer = new OfferDryRun(game, game.Self.Game?.Services.Effects);
            var definition = game.SpellDefinitions?.Invoke(card, game.Self);
            CastOption? preferred = null;
            foreach (var way in CastOptions.Candidates(game.Self, game))
            {
                if (way.Card != card || !way.HasOptionalPrice
                    || alternative != way.Alternative && (alternative is null || !CastCosts.SamePrice(alternative, way.Alternative))
                    || !Worth(game, card, alternative, way.Additional, definition)
                    || offer.Offer(way) is not { } available) continue;
                preferred = available;
            }
            if (preferred is { } paid)
                return new PriorityAction.CastSpell(card, [], AlternativeCost: paid.Alternative, AdditionalCosts: paid.Additional,
                    MdfcBackFace: paid.BackFace) { ZonePermissionId = paid.ZonePermissionId, LibraryHaste = paid.LibraryHaste,
                        PermissionOfferId = paid.Id };
        }
        return null;
    }

    internal static bool Worth(GameContext game, ICard card, IAlternativeCost? alternative,
        IReadOnlyList<IAdditionalCost>? additional, SpellDefinition? definition)
    {
        if (additional is not { Count: > 0 } || additional.OfType<OptionalCastPayment>().FirstOrDefault() is not { } payment)
            return true;
        if (payment.Price.Kind == OptionalPriceKind.Bargain) return true; // KickerMarginalValue weighs linked rewards.
        var self = game.Self;
        if (payment.Price.Kind == OptionalPriceKind.Teamwork)
            return definition is not null && WorthTeamwork(game, card, alternative, additional, definition, payment);
        if (payment.Price.Kind == OptionalPriceKind.Additional)
            return WorthAdditional(game, card, additional, payment);
        var (mana, objects) = (payment.ManaAddedToTotal(self, card)?.CheapestTotal ?? 0, 0);
        foreach (var part in payment.Price.Costs)
        {
            if (part.OptionalPaymentPoints(self, payment.Times) is not { } points) return false;
            objects += points;
        }
        if (payment.Price.Kind == OptionalPriceKind.Buyback)
        {
            // A land the player still needs is worth giving up only to survive the attack.
            var fog = definition?.Effect is EffectDef.PreventAllDamageThisTurn { Damage.Kind: DamageKind.Combat, Damage.From.Kind: DamageEndpointKind.Any, Damage.To.Kind: DamageEndpointKind.Any };
            return objects <= (fog ? 3 : 2) && (mana == 0 || game.TurnNumber >= 6)
                && LeavesAnX(game, card, alternative, additional, definition)
                && (!fog
                    || game.Combat?.AttackingCreatures(self).Sum(OpponentThreat.AttackDamage) >= Math.Max(3, self.LifeTotal / 4));
        }
        if (definition?.Effect is not EffectDef.Modal modal) return false;
        var printed = definition with { MinModes = modal.Min, MaxModes = modal.Max, ModeLimit = modal.Limit };
        var plain = ModeJudge.ForecastWorth(game, self, card, printed.AsAnnounced(null, alternative), modal, null, alternative, null, null, false);
        var paid = ModeJudge.ForecastWorth(game, self, card, definition.AsAnnounced(additional, alternative), modal, null, alternative, additional, null, false);
        return paid > 0 && paid - plain > mana * 0.25 + objects;
    }

    private static bool WorthTeamwork(GameContext game, ICard card, IAlternativeCost? alternative,
        IReadOnlyList<IAdditionalCost> additional, SpellDefinition definition, OptionalCastPayment payment)
    {
        if (payment.Price.Costs is not [CostDef.TapTotalPower tap]) return false;
        var self = game.Self;
        var cost = new TeamworkAdditionalCost(tap.Power);
        if (cost.Requirement.Fewest(TapCostPolicy.SpareForResolution(self, cost.EligibleToTap(self))) is null) return false;
        if (definition.Effect is not EffectDef.Modal modal) return KickedSpellWorth.Worth(game, card, definition, additional) == true;
        var plain = ModeJudge.ForecastWorth(game, self, card, definition, modal, null, alternative, null, null, false);
        var announced = definition.AsAnnounced(additional, alternative);
        return announced.Effect is EffectDef.Modal both
            && ModeJudge.ForecastWorth(game, self, card, announced, both, null, alternative, additional, null, false) > Math.Max(0, plain);
    }

    private static bool WorthAdditional(GameContext game, ICard card,
        IReadOnlyList<IAdditionalCost> additional, OptionalCastPayment payment)
    {
        var self = game.Self;
        var cost = payment.Price.Costs[0] is CostDef.Sacrifice sacrifice
            ? sacrifice.KickerPaymentPoints(self, 1) / (double)CreatureSacrificeActivationPolicy.PointsPerCard
            : (payment.ManaAddedToTotal(self, card)?.CheapestTotal ?? 0) * 0.25;
        return KickedSpellWorth.Gain(game, card, additional) > cost;
    }

    // CR 601.2b, 601.2f: the extra mana comes out of the same total as {X}, so buying the card back can leave an X of nothing.
    private static bool LeavesAnX(GameContext game, ICard card, IAlternativeCost? alternative,
        IReadOnlyList<IAdditionalCost> additional, SpellDefinition? definition) =>
        definition is not { HasVariableX: true } || (AimedByXPolicy.Applies(definition)
            ? AimedByXPolicy.ChooseX(game, card, definition, alternative, additional)
            : AimedByXPolicy.FindX(game, card, definition, alternative, additional, fixedX: null, static x => x >= 2)) is not null;
}
