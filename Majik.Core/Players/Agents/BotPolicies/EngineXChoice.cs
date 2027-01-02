using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Game;
using Majik.Core.Game.Casting;
using Majik.Core.Payments;

namespace Majik.Core.Players.Agents.BotPolicies;

internal static class EngineXChoice
{
    internal static int Choose(GameContext ctx, ICard source, IAlternativeCost? alternative)
    {
        if (ctx.SuggestedPaymentAmount is { } amount) return amount;
        var rules = CoreBotPolicies.XChoiceList.Engine;
        if (ctx.SuggestedActivationX is not null && source is Permanent { IsPresentOnBattlefield: true } permanent)
            foreach (var ability in permanent.Abilities)
                if (ability is ActivatedAbility activation
                    && XChoice.First(rules, new(ctx, ctx.Self, source, Definition: null, Activation: activation)) is { } batch)
                    return batch;
        var definition = ctx.SpellDefinitions?.Invoke(source, ctx.Self);
        // The two specialized engine spell choices use the cast in progress, as before.
        if (XChoice.First(rules, new(ctx, ctx.Self, source, definition)) is { } chosen) return chosen;
        if (ctx.SuggestedActivationX is { } suggested) return suggested;
        // A spell whose definition reads no X (#4000) gains nothing from X.
        if (definition is { HasVariableX: false }
            && (CurrentCharacteristics.HasType(source, CardType.Instant) || CurrentCharacteristics.HasType(source, CardType.Sorcery)))
            return 0;
        var available = LargestX(ctx, source, alternative);
        while (available > 0 && !TopSelection.KeepsLibrary(ctx, definition?.Effect, available)) available--;

        available = LifeLossRule.CapX(ctx, ctx.Self, source, definition, available);

        // Lethal-face heuristic: if there's an opponent at low life and the
        // card likely deals X damage, aim for exact-lethal.
        foreach (var (opp, _) in OpponentThreat.Rank(ctx, ctx.Self))
        {
            if (opp.LifeTotal > 0 && opp.LifeTotal <= available
                && Majik.Core.Costs.CostReduction.IsXAllowed(source, ctx.Self, opp.LifeTotal, alternative))
            {
                return opp.LifeTotal;
            }
        }

        // Otherwise spend everything we have on X (within sanity cap), but not the last life (CR 704.5a).
        return LargestX(ctx, source, alternative, upTo: Math.Min(available, 10));
    }

    // The largest X whose TOTAL (X added, then every tax, reduction and minimum such as Trinisphere) the untapped sources
    // cover: the same function the client's bot uses.
    internal static int LargestX(GameContext ctx, ICard source, IAlternativeCost? alternative, int upTo = int.MaxValue)
    {
        var cast = ctx.Stack.FindCast(source);
        if (ctx.SpellDefinitions?.Invoke(source, ctx.Self) is { XInManaCost: true } definition
            && SharedPaymentX.TryLargest(source, ctx.Self, ctx, definition, alternative,
                cast?.Additional ?? definition.AdditionalCostsOrEmpty, out var shared, upTo, forBot: true))
            return shared ?? 0;
        var spend = Majik.Core.Game.CastSpend.ForChoosingX(source, ctx.Self, cast);
        var untapped = ctx.Self.Zones.Battlefield.GetCards()
            .OfType<Permanent>()
            .Where(p => !p.IsTapped)
            // CR 305.6 — null layers ⇒ printed-abilities fallback; same
            // rationale as CanAffordWithReserve.
            .Where(p => HeuristicBotAgent.HasActivatableManaAbility(p, spend))
            .Count();
        // Subtract the EFFECTIVE non-X portion of the cost — the engine has
        // already required the (reduced) non-X cost paid; X mana sits on top.
        // CR 117.7 / 601.2f — a cost-reduction static (Goblin Electromancer,
        // affinity, Domain, …) lowers the generic portion of the spell's
        // non-X cost, leaving MORE mana for {X}. Mirror the cast pipeline's
        // CostReduction.GetEffectiveCost (the same layer SpellCastFlow pays
        // with) so the affordable-X math accounts for those reducers; using
        // the raw printed cost here makes the bot under-spend on X whenever a
        // reducer is in play. The {X} pip itself contributes 0 to TotalValue,
        // so the reduced TotalValue is exactly the non-X mana the bot must
        // hold back before sinking the rest into X.
        // CR 601.2f — the same single calculation the cast pays, for the way
        // of casting the bot proposed (an alternative cost when it chose one).
        // Discounts increase what the mana pays for, never the maximum X the bot is willing to announce.
        return CostReduction.LargestAffordableX(source, ctx.Self, ctx.AllPlayers,
            total => total.CheapestTotal <= untapped ? ManaAffordability.Payable : ManaAffordability.Impossible,
            untapped, alternative, cast?.Additional, ctx.ActivePlayer, out _, maximum: upTo) ?? 0;
    }

}
