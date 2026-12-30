using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Rules;
using Majik.Core.Stack;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>A creature whose entry counters a spell or ability waits for one of an opponent's. The trigger has to take
/// the bot's own when that is the only legal target (CR 603.3d), and one that could come at any time is wasted on an
/// empty stack.</summary>
internal sealed class HoldEntryCounter() : CastHold(52, 37)
{
    internal override bool Holds(ref CastHoldQuestion cast)
    {
        if (cast.Card is not Card { Definition: { } print } card) return false;
        foreach (var ability in (print.AnnouncedFace(card) ?? print.Faces[0]).Abilities)
        {
            if (ability is not TriggeredAbilityDef
                {
                    When: TriggerDef.EntersSelf, Effect: EffectDef.CounterSpell, Targets: [{ Min: > 0 } target],
                }) continue;
            var harmsItself = false;
            foreach (var candidate in TargetEvaluator.Candidates(target, cast.Game, new TargetChooser(cast.Self, card)))
            {
                if (candidate is not IStackObject waiting) continue;
                var worth = InteractionWorth.Counter(cast.Game, waiting);
                if (worth > 0) return false;
                harmsItself |= worth < 0;
            }
            return harmsItself || TimingRules.CanCastAtInstantSpeed(card, cast.Self);
        }
        return false;
    }
}
