using Majik.Core.Abilities;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public abstract partial record ConditionDef
{
    /// <summary>CR 120.3, 400.7, 603.4. Damage actually dealt this turn to the specific object that departed.
    /// A named dealer is the source incarnation stamped on the firing, even if it has since moved.</summary>
    public sealed record DamageToDepartingPermanent(int AtLeast, string? Dealer = null) : ConditionDef
    {
        internal override bool AsksTheEventObject => true;

        internal override ObjectFilter AsFilter() =>
            throw new NotSupportedException("The firing supplies the recipient of the damage.");

        internal override Func<TriggeredAbility, bool> BindTriggerCheck() => firing =>
            DepartingPermanent.SubjectOf(firing) is { } subject
            && Matches(firing.Controller, subject.Ref, firing.SourceObject);

        internal bool Matches(Players.Player controller, Cards.ObjectRef recipient, Cards.ObjectRef? source, long incoming = 0) =>
            controller.Game?.Services.TurnState is { } turn && (Dealer is null
                ? turn.DamageReceivedBy(recipient) + incoming >= AtLeast
                : source is { } dealer && (incoming > 0 || turn.WasDealtDamageBy(recipient, dealer)));
    }
}
