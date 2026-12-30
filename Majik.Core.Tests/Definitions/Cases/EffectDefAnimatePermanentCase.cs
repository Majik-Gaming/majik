using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.ValueObjects;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class AnimatePermanentCase : RecordCase<EffectDef.AnimatePermanent>
{
    protected override EffectDef.AnimatePermanent Make() => new(new Affected.Target(0), 3, 3,
        Seq.Of(CardSubtype.Elemental), Seq.Of(ManaColor.Green), Seq.Of("Haste"));

    internal override IEnumerable<object> Different() =>
    [
        new EffectDef.AnimatePermanent(new Affected.Target(1), 3, 3, Seq.Of(CardSubtype.Elemental), Seq.Of(ManaColor.Green), Seq.Of("Haste")),
        new EffectDef.AnimatePermanent(new Affected.Target(0), 4, 3, Seq.Of(CardSubtype.Elemental), Seq.Of(ManaColor.Green), Seq.Of("Haste")),
        new EffectDef.AnimatePermanent(new Affected.Target(0), 3, 4, Seq.Of(CardSubtype.Elemental), Seq.Of(ManaColor.Green), Seq.Of("Haste")),
        new EffectDef.AnimatePermanent(new Affected.Target(0), 3, 3, default, Seq.Of(ManaColor.Green), Seq.Of("Haste")),
        new EffectDef.AnimatePermanent(new Affected.Target(0), 3, 3, Seq.Of(CardSubtype.Elemental), default, Seq.Of("Haste")),
        new EffectDef.AnimatePermanent(new Affected.Target(0), 3, 3, Seq.Of(CardSubtype.Elemental), Seq.Of(ManaColor.Green), default),
        Make() with { SizeFromManaValue = true },
        Make() with { UntilYourNextTurn = true },
    ];
}
