using Majik.Core.CardData;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Game.Casting;
using Majik.Core.Spells;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents;

/// <summary>Help a teammate, or counter a public opposing spell that threatens this seat.</summary>
internal static class AssistPolicy
{
    internal static IReadOnlyList<object> Pick(IReadOnlyList<Player> others, CastProposal cast, bool forBot)
    {
        var total = cast.Total!;
        var helper = others.Where(seat => (!forBot || HasBotPolicy(seat)) && Suggested(seat, cast) > 0)
            .Select(seat => (Seat: seat, Available: Assist.MostAvailable(seat, total, total.Mana.PlainGeneric, publicSources: true)))
            .Where(seat => seat.Available > 0).OrderByDescending(seat => seat.Available).FirstOrDefault();
        return helper.Seat is null ? [] : [helper.Seat];
    }

    internal static int Suggested(Player helper, CastProposal cast)
    {
        if (!ContextOpponents.AreOpposed(helper, cast.Caster)) return cast.Total!.Mana.PlainGeneric;
        if (cast.Definition.Effect is EffectDef.CounterSpell counter && counter.Slot < cast.Targets.Count
            && cast.Targets[counter.Slot].OfType<Spell>().Any(target => WantsCountered(helper, target)))
            return cast.Total!.Mana.PlainGeneric;
        return 0;
    }

    // CR 702.132a. A bot can budget a teammate's help or a known bot's help against a threat.
    // Before targets are announced, count the latter only if the helper would pay for
    // every opposing spell the counter could choose.
    internal static bool CanCountOn(Player helper, CastProposal cast, GameContext game)
    {
        if (!HasBotPolicy(helper)) return false;
        if (!ContextOpponents.AreOpposed(helper, cast.Caster)) return true;
        if (cast.Definition.Effect is not EffectDef.CounterSpell counter
            || counter.Slot >= cast.Definition.TargetRequests.Count) return false;
        var request = cast.Definition.TargetRequests[counter.Slot];
        if (request.MinTargets != 1 || request.MaxTargets != 1) return false;
        var chooser = new TargetChooser(cast.Caster, cast.Card, SourceIsSpell: true);
        var found = false;
        foreach (var candidate in TargetEvaluator.Candidates(request.Spec, game, chooser))
        {
            if (candidate is not Spell target || target.Controller == cast.Caster || game.Stack.IsResolving(target)
                || !TargetPoolDefaults.IsCounterable(target)) continue;
            if (!WantsCountered(helper, target)) return false;
            found = true;
        }
        return found;
    }

    internal static bool IsBot(IPlayerAgent? agent) =>
        agent is ICastJudgingAgent or ChannelAgent { Agent: ICastJudgingAgent };

    internal static bool HasBotPolicy(Player helper) => IsBot(helper.Game?.Services.Decisions.AgentOf(helper));

    private static bool WantsCountered(Player helper, Spell target) =>
        ContextOpponents.AreOpposed(helper, target.Controller)
        && target.ChosenTargets.Any(victim =>
            ReferenceEquals(victim, helper) || victim is Cards.ICard card && card.Controller == helper);
}
