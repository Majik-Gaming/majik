using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public abstract partial record ConditionDef
{
    /// <summary>CR 702.30a, 603.4. Echo compares the source's acquisition with the qualifying
    /// upkeep. The firing keeps that boundary, even if the original permanent leaves (CR 608.2h).</summary>
    public sealed record EchoAcquisition : ConditionDef
    {
        internal override ObjectFilter AsFilter() =>
            throw new NotSupportedException("Echo needs the triggering upkeep.");

        internal override Func<TriggeredAbility, bool> BindTriggerCheck() => static firing =>
        {
            if (firing.Source is not Permanent source) return false;
            var you = firing.Controller;
            if (firing.EventForTriggerCheck is StepStartedEvent step)
            {
                var boundary = Math.Max(0, step.Player.UpkeepSerial - 1);
                if (source.LiveState.ControlAcquiredAtUpkeep < boundary) return false;
                firing.SetTriggeringAmount(boundary);
                firing.SetTriggeringPlayer(you);
                return true;
            }

            var view = firing.SourceView(source);
            var controller = firing.SourceObject is { } named
                ? ObjectViews.BattlefieldController(source, named) : source.Controller;
            if (ReferenceEquals(you, firing.TriggeringPlayer) && firing.TriggeringAmount is { } captured)
            {
                // An acquisition already observed for this player remains a fact after the
                // source changes hands. If they still control it, also read its current or last known state.
                return !ReferenceEquals(controller, you) || view.Status.ControlAcquiredAtUpkeep >= captured;
            }
            return ReferenceEquals(controller, you)
                && view.Status.ControlAcquiredAtUpkeep >= Math.Max(0, you.UpkeepSerial - 1);
        };
    }
}
