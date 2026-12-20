using Majik.Core.Abilities;
using Majik.Core.Definitions;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class ControlledCreatureLeavesCase : RecordCase<TriggerDef.ControlledCreatureLeaves>
{
    protected override TriggerDef.ControlledCreatureLeaves Make() => new();
}

internal sealed class AnchorSelectedCase : RecordCase<TriggerDef.AnchorSelected>
{
    protected override TriggerDef.AnchorSelected Make() => new(EntryAnchor.Khans, new TriggerDef.YourStep(StepStateType.Upkeep));

    internal override IEnumerable<object> Different() =>
        [new TriggerDef.AnchorSelected(EntryAnchor.Dragons, Make().Event)];
}

internal sealed class LinkedAnchorTriggersDefCase : FrameCase<LinkedAnchorTriggersDef>
{
    protected override LinkedAnchorTriggersDef Make() => new(
        EntryAnchor.Khans, new TriggeredAbilityDef(new TriggerDef.YourStep(StepStateType.Upkeep), new EffectDef.ExileTopForPlay(1)),
        EntryAnchor.Dragons, new TriggeredAbilityDef(new TriggerDef.ControlledCreatureLeaves(),
            new EffectDef.DealDamage(new Affected.Target(0), QuantityDef.Of(1)), Seq.Of(TargetSpec.AnyTarget())));

    internal override IEnumerable<Action> Refused()
    {
        var example = Make();
        return [() => new LinkedAnchorTriggersDef(example.First, example.FirstTrigger, example.First, example.SecondTrigger)];
    }

    private static TriggeredAbilityDef? FrameOf(TriggeredAbility trigger) =>
        (trigger.Program as TriggerProgram.FrameProgram)?.Frame;

    private static readonly CopyReading OwnAnchorTriggers = new("the copy's two linked triggers", (copy, _) =>
        copy.Abilities.OfType<TriggeredAbility>()
            .Where(trigger => ReferenceEquals(trigger.Source, copy))
            .Select(FrameOf).Where(frame => frame?.When is TriggerDef.AnchorSelected));

    private static object[] Expected(LinkedAnchorTriggersDef frame) =>
        [frame.FirstTrigger with { When = new TriggerDef.AnchorSelected(frame.First, frame.FirstTrigger.When) },
            frame.SecondTrigger with { When = new TriggerDef.AnchorSelected(frame.Second, frame.SecondTrigger.When) }];

    protected override Shown<BuiltAbility> Built(LinkedAnchorTriggersDef frame) =>
        Shown<BuiltAbility>.Of([.. Expected(frame).Select(expected => BuiltAbility.Of<TriggeredAbility>(FrameOf, expected))]);

    protected override Shown<CopySighting> OnACopy(LinkedAnchorTriggersDef frame) =>
        Shown<CopySighting>.Of(new CopySighting(OwnAnchorTriggers, Expected(frame)));

    protected override int Replacements(LinkedAnchorTriggersDef frame) => 1;
}
