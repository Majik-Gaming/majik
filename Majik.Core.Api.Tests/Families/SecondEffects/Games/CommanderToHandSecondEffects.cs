using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Zones;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class CommanderToHandSecondEffects : ISecondEffectGames
{
    public IEnumerable<SecondEffectGame> Games =>
    [
        Evidence("Controller", replace: false),
        Evidence("zone identity", replace: false),
        Evidence("zone replacement", replace: true),
    ];

    private static SecondEffectGame Evidence(string property, bool replace) =>
        new(new(SimpleActivationFamily.FamilyName, PutOwnedCommanderReads.Choice, property, ReadTime.Resolve),
            "Command Beacon",
            "family:simple-activation(put-owned-commander;{T}%2C Sacrifice this land: Put your commander into your hand from the command zone.)",
            "ability[0].Effect", new EffectDef.PutOwnedCommander(ZoneType.Hand, Optional: false),
            typeof(CommanderToHandInAGameTests), nameof(CommanderToHandInAGameTests.TheWholeLandMakesManaAndItsStolenActivationCanBeReplaced),
            [4, replace], ["Sol Ring"]);
}
