using Majik.Core.Cards.Types;
using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class LookAndTakeToHandCase : RecordCase<EffectDef.LookAndTakeToHand>
{
    protected override EffectDef.LookAndTakeToHand Make() => new(7, new CostSpellFilter.Subtype(CardSubtype.Dragon));

    internal override IEnumerable<object> Different() =>
    [
        new EffectDef.LookAndTakeToHand(6, new CostSpellFilter.Subtype(CardSubtype.Dragon)),
        new EffectDef.LookAndTakeToHand(7, new CostSpellFilter.Type(CardType.Creature)),
        Make() with { AnyOrder = true },
        Make() with { ThatCard = true },
        Make() with { Then = true },
        Make() with { Reveals = true },
    ];
}
