using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class HoldGroupDamageCast() : CastHold(93, 93)
{
    internal override bool Holds(ref CastHoldQuestion cast)
    {
        if (GroupDamageWorth.SweepIn(cast.Definition?.Effect) is var (damage, slot))
        {
            var destroyable = slot is { } at && cast.Definition!.TargetRequests is var requests && at < requests.Count
                ? TargetEvaluator.Candidates(requests[at].Spec, cast.Game,
                    new TargetChooser(cast.Game.Self, cast.Card, SourceIsSpell: true))
                : null;
            return GroupDamageWorth.ForCast(damage, cast.Game, cast.Card, destroyable: destroyable) <= 0;
        }

        if (cast.Definition is { } spell && SweepForecast.OfCast(spell, cast.Game, cast.Card) is { } forecast)
            return forecast.Value <= 0;

        if (cast.Card is not Permanent { Definition: { } definition } entrant) return false;
        foreach (var ability in (definition.AnnouncedFace(entrant) ?? definition.Faces[0]).Abilities)
            if (ability is TriggeredAbilityDef { When: TriggerDef.EntersSelf or TriggerDef.YourStep, If: null, Optional: false } trigger
                && GroupDamageWorth.SweepIn(trigger.Effect) is var (sweep, destroyed)
                && GroupDamageWorth.ForCast(sweep, cast.Game, entrant, enters: true,
                    destroyable: destroyed is { } at && at < trigger.Targets.Count
                        ? TargetEvaluator.Candidates(trigger.Targets[at], cast.Game,
                            new TargetChooser(cast.Game.Self, entrant))
                        : null) is var worth
                // Damage of every turn also takes the creatures that come later: an even trade is a loss.
                && (worth < 0 || worth == 0 && trigger.When is TriggerDef.YourStep)) return true;
        return false;
    }
}
