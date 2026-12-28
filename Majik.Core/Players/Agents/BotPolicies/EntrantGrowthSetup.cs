using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Payments;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class EntrantGrowthSetup() : CastSetup(10, 10)
{
    internal override bool Prefers(GameContext game, CastSetupBid first, CastSetupBid next) =>
        GrowsMoreInThisOrder(game, first.Card, next.Card)
        && CastJudge.CanFundBoth(PaymentContext.For(game.Self).Search, game.Self, first.CostIn(game), next.CostIn(game));

    // CR 603.4, 702.100. Judge the offered cast and the already chosen follow-up. A counter from the first
    // entry can change the next check. Only the bot's own cast candidates and the public battlefield are read.
    private static bool GrowsMoreInThisOrder(GameContext game, ICard first, ICard second)
    {
        if (ReferenceEquals(first, second) || game.ActivePlayer != game.Self || !game.Stack.IsEmpty
            || game.CurrentPhase is not (StepStateType.PreCombatMain or StepStateType.PostCombatMain)
            || first is not Permanent firstCreature || second is not Permanent secondCreature) return false;
        var battlefield = game.Self.Zones.Battlefield.CardsView;
        if (!MayGrow(firstCreature) && !MayGrow(secondCreature) && !AnyMayGrow(battlefield)) return false;
        var a = firstCreature.CurrentCreatureBody();
        var b = secondCreature.CurrentCreatureBody();
        if (a.Power is null || b.Power is null) return false;

        var difference = Growth(firstCreature, b, a) - Growth(secondCreature, a, b);
        foreach (var card in battlefield)
        {
            if (card is not Permanent { IsPresentOnBattlefield: true } watcher || !MayGrow(watcher)) continue;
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

    private static bool AnyMayGrow(IReadOnlyList<ICard> battlefield)
    {
        for (var i = 0; i < battlefield.Count; i++)
            if (battlefield[i] is Permanent permanent && MayGrow(permanent)) return true;
        return false;
    }

    // Asked for each cast on offer, so a board without such an ability ends here and allocates nothing. It may count
    // an ability the permanent has lost or shows on another face: Abilities, read after it, decides that.
    private static bool MayGrow(Permanent permanent)
    {
        var abilities = permanent.AbilitiesOfEveryFace;
        for (var i = 0; i < abilities.Count; i++)
            if (GrowthCondition(abilities[i]) is not null) return true;
        return false;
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
