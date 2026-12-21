using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Primitives;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefOptionalBeholdCase : RecordCase<EffectDef.OptionalBehold>
{
    protected override EffectDef.OptionalBehold Make() =>
        new(new BeholdQuality(CardSubtype.Dragon), "draw a card", BotIntent.Draw, new EffectDef.Draw(QuantityDef.Of(1)));

    internal override IEnumerable<object> Different() =>
    [
        Make() with { Quality = new BeholdQuality(CardSubtype.Elf) },
        Make() with { Benefit = "draw two cards" },
        Make() with { BenefitIntent = BotIntent.Ramp },
        Make() with { Then = new EffectDef.Draw(QuantityDef.Of(2)) },
    ];
}
