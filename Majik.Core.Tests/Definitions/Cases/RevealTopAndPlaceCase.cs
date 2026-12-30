using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Zones;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class RevealTopAndPlaceCase : RecordCase<EffectDef.RevealTopAndPlace>
{
    protected override EffectDef.RevealTopAndPlace Make() => Of(ZoneType.Battlefield, ZoneType.Hand);

    internal override IEnumerable<object> Different() =>
    [
        Of(ZoneType.Hand, ZoneType.Hand),
        Of(ZoneType.Battlefield, ZoneType.Graveyard),
        Of(ZoneType.Battlefield, null),
        Of(ZoneType.Battlefield, ZoneType.Hand) with { MayPut = true },
        Of(ZoneType.Battlefield, ZoneType.Hand) with { MaximumManaValue = 3 },
        Of(ZoneType.Battlefield, ZoneType.Hand) with { Who = new Drawers.DefendingPlayer() },
        Of(ZoneType.Battlefield, ZoneType.Hand) with { What = new CostSpellFilter.PermanentCard() },
    ];

    private static EffectDef.RevealTopAndPlace Of(ZoneType matched, ZoneType? otherwise) =>
        new(new Drawers.You(), new CostSpellFilter.Type(CardType.Land), matched, otherwise);
}
