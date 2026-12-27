using Majik.Core.Definitions;
using Majik.Core.Mana;
using Majik.Core.ValueObjects;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class AddManaOfChosenColorCase : RecordCase<EffectDef.AddManaOfChosenColor>
{
    protected override EffectDef.AddManaOfChosenColor Make() => new(Seq.Of(ManaColor.Red, ManaColor.Green));

    internal override IEnumerable<object> Different() =>
    [
        new EffectDef.AddManaOfChosenColor(Seq.Of(ManaColor.Red, ManaColor.White)),
        new EffectDef.AddManaOfChosenColor(Seq.Of(ManaColor.Green, ManaColor.Red)),
        new EffectDef.AddManaOfChosenColor(Seq.Of(ManaColor.Red, ManaColor.Green), ManaDuration.Turn),
    ];
}
