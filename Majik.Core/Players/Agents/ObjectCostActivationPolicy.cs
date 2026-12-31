using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Services;
using Majik.Core.StateMachine;

namespace Majik.Core.Players.Agents;

/// <summary>
/// The bots' rule for what an activated ability's cost takes: nothing the bot would rather keep than have the effect
/// (CR 602.2b). Each cost record says what that is, for a card, a life, a look, a mill, counters or a permanent tapped or
/// untapped, and for a land returned whatever it buys. Not a rule of the game: activating stays legal, only the bot does not propose it.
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
        foreach (var player in ApnapOrdering.Players(ctx.AllPlayers, ctx.ActivePlayer))
            if (!player.HasLost && !ReferenceEquals(player, ctx.ActivePlayer)) return ReferenceEquals(player, self);
        return false;
    }

    // The lands a bot keeps in play before it gives one up for something that is not a card.
    private const int LandsKept = 5;

    /// <summary>Whether the source is a land the seat still needs: without it, fewer lands are left than
    /// <see cref="LandsKept"/> or than the costliest card in hand asks for.</summary>
    internal static bool NeedsTheLand(Permanent source, Player self) =>
        CurrentCharacteristics.HasType(source, CardType.Land) && IsShortOfLands(self, without: source);

    /// <summary>Whether the source is an Aura that adds mana, or colors of mana, to a land while the seat is short of lands.</summary>
    internal static bool NeedsTheLandAura(Permanent source, Player self) =>
        source is { AttachedTo: { } land, Definition.Faces: [var face, ..] } && CurrentCharacteristics.HasType(land, CardType.Land)
        && face.Abilities.Any(static ability => ability is TappedForManaDef { Attached: true } or StaticTapManaGrant)
        && IsShortOfLands(self) && !SacrificeSituation.IsDoomed(source);

    /// <summary>Whether the seat has fewer lands in play than <see cref="LandsKept"/> or than the costliest card in hand
    /// asks for.</summary>
    internal static bool IsShortOfLands(Player self, Permanent? without = null)
    {
        var needed = LandsKept;
        foreach (var card in self.Zones.Hand.GetCards())
            needed = Math.Max(needed, Rules.SpellManaValue.Of(card));
        var left = 0;
        foreach (var permanent in self.Zones.Battlefield.GetCards())
            if (!ReferenceEquals(permanent, without) && CurrentCharacteristics.HasType(permanent, CardType.Land)) left++;
        return left < needed;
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

    // The lands a bot still wants in play after returning several: one returned land is played again, the others wait a turn each.
    private const int LandsWanted = 4;

    // Enough lands to return that made their mana already.
    internal static bool OnlySpentLands(IActivatedAbility ability, int count, Player self)
    {
        if (count > 1 && self.Zones.Battlefield.GetCards()
                .Count(card => Cards.CurrentCharacteristics.HasType(card, Cards.Types.CardType.Land)) < LandsWanted + count) return false;
        foreach (var cost in ability.Costs)
        {
            if (cost is not ReturnPermanentYouControlCost paid) continue;
            var spent = 0;
            foreach (var card in paid.EligibleCards(self))
                if (card is Permanent { IsTapped: true } land && Cards.CurrentCharacteristics.HasType(land, Cards.Types.CardType.Land)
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

    /// <summary>Whether the effect only taps or untaps: a use of a permanent for one turn.</summary>
    internal bool TapsOrUntaps => Effect is EffectDef.Tap or EffectDef.Untap;

    /// <summary>Whether the effect is counters that may be put at the end of another player's turn as well.</summary>
    internal bool CountersCanWait => Effect is EffectDef.PutCounters && !Ability.IsSorcerySpeed;
}
