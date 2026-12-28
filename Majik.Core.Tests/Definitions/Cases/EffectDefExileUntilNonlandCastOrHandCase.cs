using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefExileUntilNonlandCastOrHandCase : RecordCase<EffectDef.ExileUntilNonlandCastOrHand>
{
    protected override EffectDef.ExileUntilNonlandCastOrHand Make() => new(8);

    internal override IEnumerable<object> Different() => [new EffectDef.ExileUntilNonlandCastOrHand(9)];

    internal override IEnumerable<RefusedDefinition> Refused() =>
    [
        Refuse(() => new EffectDef.ExileUntilNonlandCastOrHand(-1)),
        Refuse(() => new EffectDef.ExileUntilNonlandCastOrHand(int.MaxValue)),
    ];
}
