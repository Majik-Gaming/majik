using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents;

public static partial class BorrowedCreaturePolicy
{
    internal static int? TradeSlot(EffectDef effect) =>
        ControlOf(effect)?.Who is Affected.ControlledByTarget { AlsoYou: true, Slot: var slot } ? slot : null;

    internal static int TradeGain(EffectDef effect, GameContext game, Player opponent)
    {
        if (ControlOf(effect)?.Who is not Affected.ControlledByTarget { AlsoYou: true } trade
            || !game.CanPrepareForCombat || game.ActivePlayer != game.Self) return 0;
        var gain = 0;
        foreach (var card in opponent.Zones.Battlefield.CardsView)
            if (card is Permanent theirs && trade.Group.Includes(theirs, opponent))
                gain += Math.Max(0, WorthNow(theirs, game, effect));
        foreach (var card in game.Self.Zones.Battlefield.CardsView)
            if (card is Permanent ours && trade.Group.Includes(ours, game.Self))
                gain -= 10 * Math.Max(0, ours.CombatDamagePower()) + Math.Max(0, ours.GetEffectiveToughness());
        return gain;
    }

    private static bool CanTrade(EffectDef effect, GameContext game, ICard source, TargetSpec target) =>
        TargetEvaluator.Candidates(target, game, new TargetChooser(game.Self, source, SourceIsSpell: true))
            .Any(choice => choice is Player player && TradeGain(effect, game, player) > 0);

    private static EffectDef.GainControl? GroupControlOf(EffectDef effect)
    {
        if (effect is EffectDef.GainControl { Who: Affected.Each,
            Recipient: Drawers.You or Drawers.Each { Group: DamagedPlayers.Each } } control) return control;
        if (effect is EffectDef.Sequence sequence)
            foreach (var step in sequence.Steps)
                if (GroupControlOf(step) is { } found) return found;
        return null;
    }

    private static IEnumerable<Permanent> GroupSubjects(Affected.Each group, GameContext game, ICard? source)
    {
        foreach (var seat in game.AllPlayers)
            foreach (var card in seat.Zones.Battlefield.CardsView)
                if (card is Permanent target && group.Includes(target, game.Self, source as Permanent)) yield return target;
    }

    private static int GroupGain(EffectDef.GainControl control, EffectDef whole, GameContext game, ICard source)
    {
        var value = 0;
        foreach (var permanent in GroupSubjects((Affected.Each)control.Who, game, source))
        {
            if ((control.Recipient is Drawers.You ? game.Self : permanent.Owner) is not { HasLost: false } recipient) continue;
            if (control.Duration == DurationDef.UntilEndOfTurn)
            {
                if (permanent.Controller != game.Self) value += Math.Max(0, WorthNow(permanent, game, whole));
            }
            else value += GiftValue(permanent, recipient, game.Self);
        }
        return value;
    }
}
