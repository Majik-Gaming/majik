using Majik.Core.Abilities;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class LinkedAnchorTriggersDefCase : FrameCase<LinkedAnchorTriggersDef>
{
    protected override LinkedAnchorTriggersDef Make() => new(
        EntryAnchor.Khans, new TriggeredAbilityDef(new TriggerDef.YourStep(StepStateType.Upkeep), new EffectDef.ExileTopForPlay(1)),
        EntryAnchor.Dragons, new TriggeredAbilityDef(
            new TriggerDef.ObjectLeaves(TriggerPlayer.You, ObjectFilter.Is(CardType.Creature), DepartureEvent.Leaves),
            new EffectDef.DealDamage(new Affected.Target(0), QuantityDef.Of(1)), Seq.Of(TargetSpec.AnyTarget())));

    internal override IEnumerable<RefusedDefinition> Refused()
    {
        var example = Make();
        return [Refuse(() => new LinkedAnchorTriggersDef(example.First, example.FirstTrigger, example.First, example.SecondTrigger))];
    }

    private static object[] Expected(LinkedAnchorTriggersDef frame) =>
        [frame.FirstTrigger, frame.SecondTrigger];

    protected override Shown<BuiltAbility> Built(LinkedAnchorTriggersDef frame) =>
        Shown<BuiltAbility>.Of([.. Expected(frame).Select(expected => BuiltAbility.Of<TriggeredAbility>(CopyReadings.TriggerFrame, expected))]);

    protected override Shown<CopySighting> OnACopy(LinkedAnchorTriggersDef frame) =>
        Shown<CopySighting>.Of(new CopySighting(CopyReadings.OwnTriggeredAbilities, Expected(frame)));

    protected override int Replacements(LinkedAnchorTriggersDef frame) => 1;
}
