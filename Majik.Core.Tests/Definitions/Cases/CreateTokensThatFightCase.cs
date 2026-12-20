using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class CreateTokensThatFightCase : RecordCase<EffectDef.CreateTokensThatFight>
{
    protected override EffectDef.CreateTokensThatFight Make() => new(
        new Affected.Each(Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.OpponentControls)),
        4, 4, ManaColor.Green, Seq.Of(CardSubtype.Phyrexian, CardSubtype.Beast));

    internal override IEnumerable<object> Different() =>
    [
        Make() with { Power = 3 },
        Make() with { Toughness = 5 },
        Make() with { Color = ManaColor.Red },
        Make() with { Subtypes = Seq.Of(CardSubtype.Beast) },
        Make() with { OpposingCreatures = new Affected.Each(Selector.Permanents(ObjectFilter.Is(CardType.Creature))) },
    ];
}
