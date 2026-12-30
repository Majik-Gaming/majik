using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class PreventNextFromChosenSourceCase : RecordCase<EffectDef.PreventNextFromChosenSource>
{
    protected override EffectDef.PreventNextFromChosenSource Make() =>
        new(PreventedThen.ReturnDamage, PrintedReference: "Fixture");

    internal override IEnumerable<object> Different() =>
    [
        new EffectDef.PreventNextFromChosenSource(PreventedThen.GainLife),
        new EffectDef.PreventNextFromChosenSource(PreventedThen.Nothing, ObjectFilter.Is(ManaColor.Red)),
    ];
}

internal sealed class ReplaceYourColoredManaCase : RecordCase<EffectDef.ReplaceYourColoredMana>
{
    protected override EffectDef.ReplaceYourColoredMana Make() => new(ManaColor.White, SpendAsAny: true);

    internal override IEnumerable<object> Different() =>
    [
        new EffectDef.ReplaceYourColoredMana(ManaColor.Blue, SpendAsAny: true),
        new EffectDef.ReplaceYourColoredMana(ManaColor.White, SpendAsAny: false),
    ];
}
