using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Players.Agents;

/// <summary>
/// The bots' one rule for casting a permanent whose own entry must return a permanent to hand (CR 603.6a, 400.3): with
/// nothing else to take, it takes itself and is cast again for nothing, so it is held. Not a rule of the game: the cast stays
/// legal (CR 601.2), only the bot does not propose it.
/// </summary>
public static class EntryReturnPolicy
{
    /// <summary>Whether <paramref name="self"/> should cast <paramref name="card"/> now. Cards this policy does not judge
    /// return true.</summary>
    public static bool WorthCasting(ICard card, Player self, GameContext ctx)
    {
        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(self);
        ArgumentNullException.ThrowIfNull(ctx);
        foreach (var ability in card.Abilities)
        {
            if (ability is not TriggeredAbility { Program: Simulation.TriggerProgram.FrameProgram { Frame: var frame } }
                || frame.When is not TriggerDef.EntersSelf || frame.Optional || frame.If is not null) continue;
            var (filter, needed) = frame.Effect switch
            {
                EffectDef.ReturnChosenToOwnersHand { UpTo: false, From.Filter: ZoneSelector chosen } effect =>
                    (chosen.Filter, effect.Count),
                EffectDef.ReturnToOwnersHand { Who: Affected.Target } when frame.Targets is [{ Min: > 0, Filter: ZoneSelector aimed } spec] =>
                    (aimed.Filter, spec.Min),
                _ => ((ObjectFilter?)null, 0),
            };
            if (filter is null || !CouldPick(filter, card)) continue;
            if (self.Game?.Services.Effects is not { } effects) continue;
            var scope = new LiveScope(null, self, effects);
            var others = 0;
            foreach (var player in ctx.AllPlayers)
                foreach (var held in player.Zones.Battlefield.CardsView)
                    if (held is Permanent permanent && LiveDefinition.Picks(Selector.Permanents(filter), scope, permanent)) others++;
            if (others < needed) return false;
        }
        return true;
    }

    // Whether the card, once on the battlefield under its caster, could be one of the picks. A term not judged here counts as
    // one it meets, so the bot holds the card rather than return it.
    private static bool CouldPick(ObjectFilter filter, ICard card) => filter switch
    {
        ObjectFilter.And(var a, var b) => CouldPick(a, card) && CouldPick(b, card),
        ObjectFilter.Or(var a, var b) => CouldPick(a, card) || CouldPick(b, card),
        ObjectFilter.Not { A: ObjectFilter.HasCardType type } => !card.HasType(type.Type),
        ObjectFilter.Not { A: ObjectFilter.HasColor color } => !CardColors.GetColors(card).Contains(color.Color),
        ObjectFilter.HasCardType type => card.HasType(type.Type),
        ObjectFilter.HasColor color => CardColors.GetColors(card).Contains(color.Color),
        _ => filter != ObjectFilter.Other && filter != ObjectFilter.OpponentControls && filter != ObjectFilter.AnOpponentControls,
    };
}
