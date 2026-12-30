using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Game.Offering;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.ValueObjects;

namespace Majik.Core.Players.Agents;

public static partial class CastJudge
{
    /// <summary>
    /// Whether <paramref name="definition"/> only adds mana and nothing its caster could cast with it needs that mana
    /// (CR 106.4: what is not spent is lost as the step ends). A follow-up counts when the caster can't pay for it now,
    /// can pay for it and this spell together once the added mana is taken off, may cast it after this spell has resolved
    /// (CR 117.1a), and would (<see cref="WorthMaking"/>). A follow-up with {X} always has a use for more mana. A second
    /// mana spell is no follow-up, so two are not chained.
    /// </summary>
    internal static bool AddsManaForNothing(GameContext game, ICard card, SpellDefinition definition, bool free = false)
    {
        var self = game.Self;
        if (ManaItWouldAdd(definition.Effect, game, card) is not { } mana) return false;
        var reserved = free ? ManaCost.Zero
            : CostReduction.GetEffectiveCost(card, self, game.AllPlayers, baseCost: null, activePlayer: game.ActivePlayer);
        // The spell has left the stack when the follow-up is cast; a spell under it has not.
        var sorceryWindow = game.Stack.IsEmpty && game.IsOwnMainPhase(self);
        var step = game.CurrentPhase ?? StateMachine.StepStateType.PreCombatMain;
        var payment = PaymentContext.For(self).Search;
        foreach (var way in CastOptions.Candidates(self, game))
        {
            if (ReferenceEquals(way.Card, card) || way.Kind == CastOptions.SuspendKind || way.ManaCost.IsZero
                || Rules.ActionValidator.WhyCantCastNow(way.Card, self, sorceryWindow, step) is not null
                || game.SpellDefinitions?.Invoke(way.Card, self) is { } next && ManaItWouldAdd(next.Effect, game, way.Card) is not null)
                continue;
            var price = way.ManaCost.HasX ? way.ManaCost.WithX(1) : way.ManaCost;
            var restricted = ManaSpendContext.ForProspectiveCast(way.Card, self);
            if (!way.ManaCost.HasX && payment.CanAutoPay(self, price, card, restricted)
                || !PayableWith(payment, self, reserved, price, mana, card))
                continue;
            if (As(game, way.Card, way.Alternative, way.BackFace == true, way.Additional,
                view => WorthMaking(view, way.Card, way.Alternative, free: false)))
                return false;
        }
        return true;
    }

    // The instruction that would resolve now, when adding mana is all the spell does; null otherwise. An "instead" spell
    // is read as its condition stands, with the spell not yet in the graveyard (CR 608.2n).
    private static EffectDef? ManaItWouldAdd(EffectDef? effect, GameContext game, ICard card) => effect switch
    {
        EffectDef.AddFixedMana { Lasts: ManaDuration.Step } or EffectDef.AddManaOfChosenColor { Lasts: ManaDuration.Step } => effect,
        EffectDef.InsteadIf { If.AsksOnlyPlayers: true } swap when card is Card spell => ManaItWouldAdd(
            swap.If.HoldsFor(game.Self, spell, game.AllPlayers) ? swap.Instead : swap.Usually, game, card),
        _ => null,
    };

    private static bool PayableWith(ManaPaymentResolver payment, Player self, ManaCost reserved, ManaCost price,
        EffectDef mana, ICard spent)
    {
        var plains = price.HybridResolutions();
        for (var i = 0; i < plains.Count; i++)
        {
            var plain = plains[i];
            if (mana is EffectDef.AddFixedMana fixedMana)
            {
                if (Pays(Less(plain, ManaCounts.Of(ManaCost.Parse(fixedMana.Mana))))) return true;
                continue;
            }
            var choice = (EffectDef.AddManaOfChosenColor)mana;
            for (var color = 0; color < choice.Colors.Count; color++)
                if (Pays(Less(plain, ManaCounts.Of(ManaCost.OneOf(choice.Colors[color]))))) return true;
        }
        return false;

        bool Pays(ManaCost rest) => payment.CanAutoPay(self, reserved.Combine(rest), spent, ManaSpendContext.None);
    }

    // Each unit pays its colour's symbol first, and generic mana otherwise (CR 107.4a, 107.4b).
    private static ManaCost Less(ManaCost cost, ManaCounts added)
    {
        var white = Math.Min(cost.White, added[ManaColor.White]);
        var blue = Math.Min(cost.Blue, added[ManaColor.Blue]);
        var black = Math.Min(cost.Black, added[ManaColor.Black]);
        var red = Math.Min(cost.Red, added[ManaColor.Red]);
        var green = Math.Min(cost.Green, added[ManaColor.Green]);
        var generic = added.Total - white - blue - black - red - green;
        return cost.WithPlainPips(cost.Generic - generic, cost.White - white, cost.Blue - blue, cost.Black - black,
            cost.Red - red, cost.Green - green);
    }
}
