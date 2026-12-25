using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class YouControlCommanderConditionGame : TriggerConditionGame
{
    private const string Commander = "Isamaru, Hound of Konda";

    internal override string Id => "your-commander";

    internal override IReadOnlyList<string> Texts => ["you control your commander"];

    internal override GameFormat Format => GameFormat.Commander;

    internal override TestSeat Seat() => new(Deck: ScenarioKit.Library, Commanders: [Commander]);

    internal override void Set(TestGame game, Player you, string text, bool met)
    {
        var commander = game.CommandersOf(you)[0];
        if (met && commander.Zone != ZoneType.Battlefield)
            using (game.Game.EnterScope()) game.Services.Zones.MoveCard(commander, commander.Zone, ZoneType.Battlefield, you);
        else if (!met && commander.Zone == ZoneType.Battlefield) game.Leave(commander, ZoneType.Command);
    }
}
