using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class PutOwnedCommanderInstructionGame : TriggerInstructionGame
{
    internal override string Id => "put-owned-commander";
    internal override IReadOnlyList<string> Words =>
        ["put your commander into your hand from the command zone", "you may put your commander into your hand from the command zone"];

    // The event supplies only the controller (CR 603.3a). The event's exclusions for other operands do not apply.
    internal override string? ExcludedByEvent(TriggerEventGame at, string head, string words) => null;

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words) =>
        CommanderToHandInAGameTests.Designate(game, you);

    internal override void Decline(TestGame game, Player you)
    {
        for (var i = 0; i < 16; i++) game.Script(you).QueueFromPile((ICard?)null);
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var commander = you.Zones.Command.CardsView.Single(card => game.Game.Commanders.IsCommander(card));
        return times => Assert.Equal(times > 0 ? ZoneType.Hand : ZoneType.Command, commander.Zone);
    }
}
