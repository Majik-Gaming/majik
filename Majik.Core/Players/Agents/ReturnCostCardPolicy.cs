using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;

namespace Majik.Core.Players.Agents;

/// <summary>The public benefit of sacrificing a permanent temporarily (CR 400.7, 603.7).</summary>
internal static class ReturnCostCardPolicy
{
    internal static void PreferBest(List<Permanent> candidates, Player payer, ReturnedUnder under)
    {
        var best = 0;
        var bestValue = 0;
        for (var i = 0; i < candidates.Count; i++)
        {
            var value = Net(candidates[i], payer, under);
            if (value <= bestValue) continue;
            (best, bestValue) = (i, value);
        }
        if (best == 0) return;
        var preferred = candidates[best];
        candidates.RemoveAt(best);
        candidates.Insert(0, preferred);
    }

    internal static int Net(Permanent card, Player payer, ReturnedUnder under)
    {
        // Undying/persist can already bring it back, so the delayed instruction would miss the new object.
        if (CreatureSacrificeActivationPolicy.ReturnsWhenItDies(card)) return 0;
        // CR 903.9a: the bots put their own commander into the command zone, where the delayed instruction misses it too.
        // It is given up only to keep it from an opponent.
        if (ReferenceEquals(card.Owner, payer) && payer.Game?.Commanders.IsCommander(card) == true)
            return SacrificeSituation.IsAboutToBeStolen(card, payer) ? 3 : 0;
        var death = card.EffectiveAbilities.OfType<TriggeredAbility>().Any(a =>
            a.Definition is { If: null, When: TriggerDef.DiesSelf or TriggerDef.EntersOrDiesSelf }
            || a.Program is TriggerProgram.TextProgram { When: TextWhen.DiesSelf });
        var entry = card.EffectiveAbilities.OfType<TriggeredAbility>().Any(a =>
            a.Definition is { If: null, When: TriggerDef.EntersSelf or TriggerDef.EntersOrDiesSelf }
            || a.Program is TriggerProgram.TextProgram { When: TextWhen.EntersSelf });
        var threatened = SacrificeSituation.IsDoomed(card);
        if (under == ReturnedUnder.Owner && !ReferenceEquals(card.Owner, payer))
        {
            // Borrowed creatures can pay after combat for a death trigger or stay away for the next turn.
            var keepsAway = threatened && payer.Game?.CurrentStep == StepStateType.End;
            return !entry && (keepsAway || death && (threatened || card.IsTapped)) ? 1 : -1;
        }

        if (threatened || SacrificeSituation.IsAboutToBeStolen(card, payer)) return 3;
        if (entry && !EntryReturnPolicy.WorthEnteringAgain(card, payer, payer.Game?.Players ?? [payer])) return -1;
        return (entry || death ? 2 : 0) - SacrificeSituation.CombatWorth(card);
    }
}
