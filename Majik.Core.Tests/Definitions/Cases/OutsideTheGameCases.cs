using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class TakeFromOutsideTheGameCase : RecordCase<EffectDef.TakeFromOutsideTheGame>
{
    protected override EffectDef.TakeFromOutsideTheGame Make() => new(null, Optional: true, Reveals: false);

    internal override IEnumerable<object> Different() =>
    [
        new EffectDef.TakeFromOutsideTheGame(new CostSpellFilter.Multicolored(), Optional: true, Reveals: false),
        new EffectDef.TakeFromOutsideTheGame(null, Optional: false, Reveals: false),
        new EffectDef.TakeFromOutsideTheGame(null, Optional: true, Reveals: true),
        new EffectDef.TakeFromOutsideTheGame(null, Optional: true, Reveals: false, OrFaceUpExile: true),
    ];
}

internal sealed class ExileThisSpellCase : RecordCase<EffectDef.ExileThisSpell>
{
    protected override EffectDef.ExileThisSpell Make() => new("Death Wish");

    internal override IEnumerable<object> Different() => [new EffectDef.ExileThisSpell("Living Wish")];
}

internal sealed class HalfYourLifeRoundedUpCase : RecordCase<QuantityDef.HalfYourLifeRoundedUp>
{
    protected override QuantityDef.HalfYourLifeRoundedUp Make() => new();
}
