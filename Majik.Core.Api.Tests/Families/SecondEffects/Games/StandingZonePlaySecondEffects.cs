using Majik.Core.CardText.Families;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Zones;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class StandingZonePlaySecondEffects : ISecondEffectGames
{
    private const string Augur = "Augur of Autumn";
    private const string Family = StandingZonePlayFamily.FamilyName;
    private static readonly StandingZonePlayDef Coven = new(ZoneType.Library, StandingZoneAction.Cast,
        CardType.Creature, StandingZoneCondition.Coven);

    public IEnumerable<SecondEffectGame> Games =>
    [
        new(new(Family, "source/standing zone permission", "Controller", ReadTime.Offer),
            Augur, "family:standing-zone-play(top-land)", "ability[0]",
            new StandingZonePlayDef(ZoneType.Library, StandingZoneAction.PlayLand),
            typeof(StandingZonePlaysInAGameTests), nameof(StandingZonePlaysInAGameTests.TopLandPermissionsOverlapAndFollowTheirOwnControllers),
            [], ["Courser of Kruphix", "Mind Stone", "Forest", "Island", "Swamp"]),
        new(new(Family, "condition/coven", "Power", ReadTime.Offer),
            Augur, "family:standing-zone-play(coven)", "ability[0]", Coven,
            typeof(StandingZonePlaysInAGameTests), nameof(StandingZonePlaysInAGameTests.AConditionalPermissionReadsDistinctEffectivePowersOnItsOwnFork),
            [], ["Ornithopter", "Grizzly Bears", "Llanowar Elves"]),
        new(new(Family, "operand/standing zone permission", "chosen face", ReadTime.Offer),
            Augur, "family:standing-zone-play(coven)", "ability[0]", Coven,
            typeof(StandingZonePlaysInAGameTests), nameof(StandingZonePlaysInAGameTests.ACreaturePermissionCannotCastItsAdventure),
            [], ["Ornithopter", "Llanowar Elves", "Brightcap Badger // Fungus Frolic"]),
        new(new(Family, "condition/land counts", "Controller", ReadTime.Offer),
            "Verge Rangers", "family:standing-zone-play(fewer-lands)", "ability[0]",
            new StandingZonePlayDef(ZoneType.Library, StandingZoneAction.PlayLand, While: StandingZoneCondition.OpponentControlsMoreLands),
            typeof(StandingZonePlaysInAGameTests), nameof(StandingZonePlaysInAGameTests.TheLandComparisonStopsWhenTheOnlyOpponentWithMoreLandsLeaves),
            [], ["Forest", "Swamp", "Island"]),
    ];
}
