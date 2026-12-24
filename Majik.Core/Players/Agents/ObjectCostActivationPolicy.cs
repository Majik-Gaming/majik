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
        for (var i = 0; i < frame.Costs.Count; i++)
            if (frame.Costs[i].BotKeeps(new(ability, frame.Effect, source, self, ctx))) return false;
        return true;
    }

    // Everything untaps as the bot's turn begins (CR 502.3): at the end of the turn before it, tapping takes nothing.
    internal static bool BeforeOwnTurn(Player self, GameContext ctx)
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
    internal static bool SpareTaps(IActivatedAbility ability, int count, Player self)
    {
        foreach (var cost in ability.Costs)
        {
            if (cost is not TapUntappedPermanentsCost paid) continue;
            var spare = 0;
            foreach (var p in paid.EligibleToTap(self))
                if ((!p.IsEffectivelyCreature() || p.HasSummoningSickness && !CombatAbilities.HasHaste(p))
                    && !p.Abilities.OfType<IManaAbility>().Any()
                    && ++spare >= count) return true;
            return false;
        }
        return true;
    }

    internal static bool OnlySpentLands(IActivatedAbility ability, int count, Player self)
    {
        foreach (var cost in ability.Costs)
        {
            if (cost is not ReturnPermanentYouControlCost paid) continue;
            var spent = 0;
            foreach (var card in paid.EligibleCards(self))
                if (card is Permanent { IsTapped: true } land && Cards.CurrentTypes.HasType(land, Cards.Types.CardType.Land)
                    && ++spent >= count) return true;
            return false;
        }
        return true;
    }
}

/// <summary>What a cost is asked about when a bot weighs it: the activation, what it does and who would pay.</summary>
internal readonly record struct BotCostQuestion(IActivatedAbility Ability, EffectDef Effect, Permanent Source, Player Self, GameContext Game)
{
    /// <summary>Whether the effect is only a card, a life, a look or a mill.</summary>
    internal bool BuysAValue => Effect is EffectDef.Draw or EffectDef.GainLife or EffectDef.LibraryLook or EffectDef.Mill;
}
