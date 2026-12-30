using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class ActivationRestrictionDefCase : FrameCase<ActivationRestrictionDef>
{
    protected override ActivationRestrictionDef Make() => new(ObjectFilter.Is(CardType.Creature), true);
    protected override Shown<BuiltAbility> Built(ActivationRestrictionDef frame) =>
        Shown<BuiltAbility>.Of(BuiltAbility.Of<FrameBuildContext.StaticAbility>());
    protected override Shown<CopySighting> OnACopy(ActivationRestrictionDef frame) =>
        Shown<CopySighting>.Nothing("The copied marker holds a standing registration for that object's restriction.");
}

internal sealed class CounterPlacementDefCase : FrameCase<CounterPlacementDef>
{
    protected override CounterPlacementDef Make() => new(TriggerPlayer.You, CounterPlacementScale.Twice);
    protected override Shown<BuiltAbility> Built(CounterPlacementDef frame) =>
        Shown<BuiltAbility>.Of(BuiltAbility.Of<FrameBuildContext.StaticAbility>());
    protected override Shown<CopySighting> OnACopy(CounterPlacementDef frame) =>
        Shown<CopySighting>.Nothing("The two counter recipients are covered by the copied face's replacements.");
    protected override int Replacements(CounterPlacementDef frame) => 2;
}

internal sealed class DamageDoubledDefCase : FrameCase<DamageDoubledDef>
{
    protected override DamageDoubledDef Make() => new(ObjectFilter.Is(CardType.Creature), DoubledDamageRecipient.Any);
    protected override Shown<BuiltAbility> Built(DamageDoubledDef frame) =>
        Shown<BuiltAbility>.Of(BuiltAbility.Of<FrameBuildContext.StaticAbility>());
    protected override Shown<CopySighting> OnACopy(DamageDoubledDef frame) =>
        Shown<CopySighting>.Nothing("The copy gets the same replacement, counted by Replacements.");
    protected override int Replacements(DamageDoubledDef frame) => 1;
}

internal sealed class StaticWardGrantDefCase : FrameCase<StaticWardGrantDef>
{
    protected override StaticWardGrantDef Make() => new(ObjectFilter.HasCounters() & ObjectFilter.YouControl, 1);
    protected override Shown<BuiltAbility> Built(StaticWardGrantDef frame) =>
        Shown<BuiltAbility>.Of(BuiltAbility.Of<FrameBuildContext.StaticAbility>());
    protected override Shown<CopySighting> OnACopy(StaticWardGrantDef frame) =>
        Shown<CopySighting>.Nothing("A ward grant changes what the group has while the source is present.");
}
