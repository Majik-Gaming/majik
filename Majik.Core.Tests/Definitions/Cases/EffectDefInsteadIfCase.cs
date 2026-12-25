using Majik.Core.Targeting;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefInsteadIfCase : RecordCase<EffectDef.InsteadIf>
{
    protected override EffectDef.InsteadIf Make() => new(Six(), Copies(1), Copies(2));

    internal override IEnumerable<object> Different() =>
    [
        new EffectDef.InsteadIf(new ConditionDef.YouControlAtLeast(7, ObjectFilter.Is(CardType.Land)), Copies(1), Copies(2)),
        new EffectDef.InsteadIf(Six(), Copies(3), Copies(2)),
        new EffectDef.InsteadIf(Six(), Copies(1), Copies(3)),
    ];

    private static ConditionDef Six() => new ConditionDef.YouControlAtLeast(6, ObjectFilter.Is(CardType.Land));

    private static EffectDef Copies(int count) =>
        new EffectDef.CreateTokenCopies(new CopiedObject.Target(0), new QuantityDef.Fixed(count));
}
