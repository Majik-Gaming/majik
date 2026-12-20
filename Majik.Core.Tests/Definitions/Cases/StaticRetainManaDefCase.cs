using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.ValueObjects;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class StaticRetainManaDefCase : FrameCase<StaticRetainManaDef>
{
    private static readonly CopyReading Retention = new("its live mana-retention rule", (copy, _) =>
        copy.ActiveEffects!.RegisteredEffects.OfType<DefinedStaticEffect>()
            .Where(effect => ReferenceEquals(effect.Anchor, copy) && effect.IsLive())
            .Select(DefinedEffects.RuleOf).OfType<RuleChange.RetainMana>());

    protected override StaticRetainManaDef Make() => new(ManaColor.Red);

    internal override IEnumerable<object> Different() => [new StaticRetainManaDef(ManaColor.Green)];

    protected override Shown<BuiltAbility> Built(StaticRetainManaDef frame) =>
        Shown<BuiltAbility>.Of(BuiltAbility.Of<FrameBuildContext.StaticAbility>());

    protected override Shown<CopySighting> OnACopy(StaticRetainManaDef frame) =>
        Shown<CopySighting>.Of(new CopySighting(Retention, new RuleChange.RetainMana(frame.Color)));
}
