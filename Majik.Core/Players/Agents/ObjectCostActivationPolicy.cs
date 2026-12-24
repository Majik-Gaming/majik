using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.StateMachine;

namespace Majik.Core.Players.Agents;

/// <summary>
/// The bots' rule for what an activated ability's cost takes when its effect is a card, a life, a look or a mill: nothing
/// the bot would rather keep (CR 602.2b). Not a rule of the game: activating stays legal, only the bot does not propose it.
/// What a sacrifice takes is <see cref="CreatureSacrificeActivationPolicy"/>'s.
/// </summary>
public static class ObjectCostActivationPolicy
{
    /// <summary>Whether <paramref name="self"/> should activate <paramref name="ability"/> now. Abilities this policy does not
    /// judge return true.</summary>
    public static bool WorthActivating(IActivatedAbility ability, Player self, GameContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ability);
        ArgumentNullException.ThrowIfNull(self);
        ArgumentNullException.ThrowIfNull(ctx);
        if (ability is not ActivatedAbility { Definition: ActivatedAbilityDef frame, Source: Permanent source }) return true;
        var gain = frame.Effect is EffectDef.GainLife;
        var value = gain || frame.Effect is EffectDef.Draw or EffectDef.LibraryLook or EffectDef.Mill;
        for (var i = 0; i < frame.Costs.Count; i++)
        {
            switch (frame.Costs[i])
            {
                // A tapped creature neither attacks nor blocks, and a tapped mana source makes no mana.
                case CostDef.TapPermanents tap when value && !BeforeOwnTurn(self, ctx) && !SpareTaps(ability, tap, self):
                // Returned for nothing but the effect: only lands already used.
                case CostDef.ReturnPermanents returned when value && !OnlySpentLands(ability, returned, self):
                // A card for a life is a bad trade until the life matters.
                case CostDef.Discard when gain && self.LifeTotal > CreatureSacrificeActivationPolicy.LifeFloor:
                // The source dies of losing the counter.
                case CostDef.RemoveCounters { Counter: var counter } removal when counter == Counters.CounterType.PlusOnePlusOne
                    && source.IsEffectivelyCreature() && source.GetEffectiveToughness() - removal.Count <= source.MarkedDamage:
                    return false;
            }
        }
        return true;
    }

    // Everything untaps as the bot's turn begins (CR 502.3): at the end of the turn before it, tapping takes nothing.
    private static bool BeforeOwnTurn(Player self, GameContext ctx)
    {
        if (ctx.CurrentPhase != StepStateType.End || ReferenceEquals(ctx.ActivePlayer, self)) return false;
        var seats = ctx.AllPlayers;
        var at = 0;
        while (at < seats.Count && !ReferenceEquals(seats[at], ctx.ActivePlayer)) at++;
        for (var step = 1; step < seats.Count; step++)
        {
            var next = seats[(at + step) % seats.Count];
            if (!next.HasLost) return ReferenceEquals(next, self);
        }
        return false;
    }

    // Enough to pay with that can't attack and make no mana.
    private static bool SpareTaps(IActivatedAbility ability, CostDef.TapPermanents tap, Player self)
    {
        foreach (var cost in ability.Costs)
        {
            if (cost is not TapUntappedPermanentsCost paid) continue;
            var spare = 0;
            foreach (var p in paid.EligibleToTap(self))
                if ((!p.IsEffectivelyCreature() || p.HasSummoningSickness && !CombatAbilities.HasHaste(p))
                    && !p.Abilities.OfType<IManaAbility>().Any()
                    && ++spare >= tap.Count) return true;
            return false;
        }
        return true;
    }

    private static bool OnlySpentLands(IActivatedAbility ability, CostDef.ReturnPermanents returned, Player self)
    {
        foreach (var cost in ability.Costs)
        {
            if (cost is not ReturnPermanentYouControlCost paid) continue;
            var spent = 0;
            foreach (var card in paid.EligibleCards(self))
                if (card is Permanent { IsTapped: true } land && land.HasType(Cards.Types.CardType.Land)
                    && ++spent >= returned.Count) return true;
            return false;
        }
        return true;
    }
}
