using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefSearchForLandsCase : RecordCase<EffectDef.SearchForLands>
{
    private static ObjectFilter Basic => ObjectFilter.Is(CardType.Land) & ObjectFilter.Is(CardSupertype.Basic);

    protected override EffectDef.SearchForLands Make() => new(Basic, FoundLandsGo.OntoTheBattlefieldTapped);

    internal override IEnumerable<object> Different() =>
    [
        Make() with { Finds = ObjectFilter.Is(CardType.Land) },
        Make() with { To = FoundLandsGo.IntoYourHand },
        Make() with { Count = 2 },
        Make() with { UpTo = true },
        Make() with { ShareALandType = true },
        Make() with { UntapFoundIf = new ConditionDef.YouControlAtLeast(4, ObjectFilter.Is(CardType.Land)) },
        Make() with { SaysCard = true },
        Make() with { TheCardOnTop = true },
        Make() with { TopInAnyOrder = true },
        Make() with { Amount = QuantityDef.AnnouncedX },
        Make() with { Zones = SearchZones.Library | SearchZones.Graveyard },
        Make() with { Reveal = true },
        Make() with { ConditionalShuffle = true },
        Make() with { GraveyardFirst = true },
        Make() with { ThenPutInHand = true },
    ];
}
