using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>A trigger after which the source has a new form until it leaves (CR 205.1a, 603.4, 611.2a). Its games say
/// what the permanent is before and after each event, so these frames are theirs and not the product's.</summary>
internal sealed class LastingFormPartition : TriggeredLinePartition
{
    internal const string Name = "lasting-form";
    internal override string Id => Name;

    internal override bool Owns(TriggeredAbilityDef frame) =>
        frame.Effect is EffectDef.BecomeForm { UntilEndOfTurn: false, Subject: null, SaysBaseSize: false };
    internal override bool Accepts(TriggeredAbilityDef frame) => WatchedEventPartition.Matches(frame);
}
