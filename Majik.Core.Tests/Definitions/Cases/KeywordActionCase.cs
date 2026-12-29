using Majik.Core.Cards.Types;
using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class KeywordActionCase : RecordCase<EffectDef.KeywordAction>
{
    protected override EffectDef.KeywordAction Make() => new(new KeywordActionKind.Amass(CardSubtype.Goblin), Amount: QuantityDef.Of(4));

    internal override IEnumerable<object> Different() =>
    [
        new EffectDef.KeywordAction(new KeywordActionKind.Amass(CardSubtype.Orc), Amount: QuantityDef.Of(4)),
        new EffectDef.KeywordAction(new KeywordActionKind.Amass(CardSubtype.Goblin), Amount: QuantityDef.Of(2)),
        new EffectDef.KeywordAction(new KeywordActionKind.Proliferate()),
    ];
}
