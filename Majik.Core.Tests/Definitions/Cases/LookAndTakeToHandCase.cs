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
        Make() with { Count = 1, SingleRest = EffectDef.LookRemainder.ChosenBottom },
        Make() with { Count = 1, MayMoveSingleRest = true, ThatCardOnMiss = true },
        Make() with { Count = 1, What = new CostSpellFilter.Supertype(CardSupertype.Snow), SnowWithoutNoun = true },
        Make() with { OnMiss = new EffectDef.Draw(QuantityDef.Of(1)) },
    ];
}
