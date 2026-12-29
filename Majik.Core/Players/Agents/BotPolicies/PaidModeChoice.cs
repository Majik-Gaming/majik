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
        && !Worth(cast.Game, cast.Card, cast.Alternative, cast.Additional, cast.Definition);

    // This is considered only after the policy has judged the trade worthwhile.
    internal static double PriorityBonus(IReadOnlyList<IAdditionalCost>? costs) =>
        costs?.OfType<OptionalCastPayment>().FirstOrDefault() is { } paid ? paid.Times * 0.25 : 0;

    internal static PriorityAction.CastSpell ForEngine(ICard card, IAlternativeCost? alternative, GameContext game)
    {
        if (OptionalCastPriceDef.FaceOf(card) is { } face && OptionalCastPriceDef.Of(face) is not null)
        {
            var offer = new OfferDryRun(game, game.Self.Game?.Services.Effects);
            var definition = game.SpellDefinitions?.Invoke(card, game.Self);
            CastOption? preferred = null;
            foreach (var way in CastOptions.Candidates(game.Self, game))
            {
                if (way.Card != card || !way.HasOptionalPrice
                    || alternative != way.Alternative && (alternative is null || !CastCosts.SamePrice(alternative, way.Alternative))
                    || !Worth(game, card, alternative, way.Additional, definition)
                    || offer.Offer(way) is not { } available || !game.Self.ManaPool.CanPay(available.ManaCost)) continue;
                preferred = available;
            }
            if (preferred is { } paid)
                return new PriorityAction.CastSpell(card, [], AlternativeCost: paid.Alternative, AdditionalCosts: paid.Additional,
                    MdfcBackFace: paid.BackFace) { ZonePermissionId = paid.ZonePermissionId, LibraryHaste = paid.LibraryHaste,
                        PermissionOfferId = paid.Id };
        }
        return new(card, [], AlternativeCost: alternative, AdditionalCosts: DoubleCountersPolicy.PayableKicker(card, alternative, game));
    }

    internal static bool Worth(GameContext game, ICard card, IAlternativeCost? alternative,
        IReadOnlyList<IAdditionalCost>? additional, SpellDefinition? definition)
    {
        if (additional is not { Count: > 0 } || additional.OfType<OptionalCastPayment>().FirstOrDefault() is not { } payment)
            return true;
        var self = game.Self;
        var (mana, objects) = (payment.ManaAddedToTotal(self, card)?.CheapestTotal ?? 0, 0);
        foreach (var part in payment.Price.Costs)
        {
            if (part.OptionalPaymentPoints(self, payment.Times) is not { } points) return false;
            objects += points;
        }
        if (payment.Price.Kind == OptionalPriceKind.Buyback)
            return objects <= 2 && (mana == 0 || game.TurnNumber >= 6)
                && (definition?.Effect is not EffectDef.PreventCombatDamageThisTurn
                    || game.Combat?.AttackingCreatures(self).Sum(OpponentThreat.AttackDamage) >= Math.Max(3, self.LifeTotal / 4));
        if (definition?.Effect is not EffectDef.Modal modal) return false;
        var printed = definition with { MinModes = modal.Min, MaxModes = modal.Max, ModeLimit = modal.Limit };
        var plain = ModeJudge.ForecastWorth(game, self, card, printed.AsAnnounced(null), modal, null, alternative, null, null, false);
        var paid = ModeJudge.ForecastWorth(game, self, card, definition.AsAnnounced(additional), modal, null, alternative, additional, null, false);
        return paid > 0 && paid - plain > mana * 0.25 + objects;
    }
}
