using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Payments;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;

namespace Majik.Core.Players.Agents;

public static partial class CastJudge
{
    private static bool SetsUpEntrantGrowth(GameContext game, PriorityAction setup, PriorityAction.CastSpell followUp)
    {
        if (setup is not PriorityAction.CastSpell candidate) return false;
        var self = game.Self;
        if (!GrowsMoreInThisOrder(game, candidate.Card, followUp.Card)) return false;
        var first = CostReduction.GetEffectiveCost(candidate.Card, self, game.AllPlayers,
            candidate.AlternativeCost?.AlternativeManaCost, activePlayer: game.ActivePlayer);
        var second = CostReduction.GetEffectiveCost(followUp.Card, self, game.AllPlayers,
            followUp.AlternativeCost?.AlternativeManaCost, activePlayer: game.ActivePlayer);
        return CanFundBoth(PaymentContext.For(self).Search, self, first, second);
    }

    internal static (ICard Card, ManaCost Cost, IAlternativeCost? Alt, int Priority) BeforeGrowthFollowUp(
        GameContext game, List<(ICard Card, ManaCost Cost, IAlternativeCost? Alt, int Priority)> bids,
        (ICard Card, ManaCost Cost, IAlternativeCost? Alt, int Priority) chosen,
        Func<ICard, IAlternativeCost?, bool> worthwhile)
    {
        foreach (var bid in bids)
            if (GrowsMoreInThisOrder(game, bid.Card, chosen.Card)
                && CanFundBoth(PaymentContext.For(game.Self).Search, game.Self, bid.Cost, chosen.Cost)
                && worthwhile(bid.Card, bid.Alt)) return bid;
        return chosen;
    }

    // CR 603.4, 702.100. Judge the offered cast and the already chosen follow-up. A counter from the first
    // entry can change the next check. Only the bot's own cast candidates and the public battlefield are read.
    private static bool GrowsMoreInThisOrder(GameContext game, ICard first, ICard second)
    {
        if (ReferenceEquals(first, second) || game.ActivePlayer != game.Self || !game.Stack.IsEmpty
            || game.CurrentPhase is not (StepStateType.PreCombatMain or StepStateType.PostCombatMain)
            || first is not Permanent firstCreature || second is not Permanent secondCreature) return false;
        var a = firstCreature.CurrentCreatureBody();
        var b = secondCreature.CurrentCreatureBody();
        if (a.Power is null || b.Power is null) return false;

        var difference = Growth(firstCreature, b, a) - Growth(secondCreature, a, b);
        foreach (var card in game.Self.Zones.Battlefield.CardsView)
        {
            if (card is not Permanent { IsPresentOnBattlefield: true } watcher) continue;
            var body = watcher.CurrentCreatureBody();
            foreach (var ability in watcher.Abilities)
            {
                if (GrowthCondition(ability) is not { } comparison || !comparison.Matches(a, body)
                    || !comparison.Matches(b, body)) continue;
                var grown = (body.Power + 1, body.Toughness + 1);
                if (comparison.Matches(b, grown)) difference++;
                if (comparison.Matches(a, grown)) difference--;
            }
        }
        return difference > 0;
    }

    private static int Growth(Permanent watcher, (int?, int?) entrant, (int?, int?) body)
    {
        var gain = 0;
        foreach (var ability in watcher.Abilities)
            if (GrowthCondition(ability)?.Matches(entrant, body) == true) gain++;
        return gain;
    }

    internal static ConditionDef.EntrantComparedWithSource? GrowthCondition(object ability) => ability switch
    {
        TriggeredAbility { KeywordName: Evolve.Keyword } => Evolve.Comparison,
        TriggeredAbility { Definition:
            {
                If: ConditionDef.EntrantComparedWithSource { Greater: true } compare,
                When: TriggerDef.ObjectEnters
                    { Whose: TriggerPlayer.You, What: ObjectFilter.HasCardType { Type: CardType.Creature }, OrSelf: false, OneOrMore: false }
                    or TriggerDef.WatchedEntersOrDies
                    { Whose: TriggerPlayer.You, What: ObjectFilter.HasCardType { Type: CardType.Creature } },
                Effect: var effect,
            } } when GrowsByOneCounter(effect)
                || effect is EffectDef.Instructions { Steps: [var first, ..] } && GrowsByOneCounter(first) => compare,
        _ => null,
    };

    private static bool GrowsByOneCounter(EffectDef effect) =>
        effect is EffectDef.PutCounters { Who: Affected.ThisObject, Count: 1 } put
        && put.Counter == CounterType.PlusOnePlusOne;
}
