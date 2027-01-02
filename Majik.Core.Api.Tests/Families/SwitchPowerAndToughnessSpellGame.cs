using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class SwitchPowerAndToughnessSpellGame : BoardSpellGame
{
    internal override string Row => SwitchPowerAndToughnessRow.Partition;
    internal override string Words => "switch target creature's power and toughness until end of turn";
    internal override bool SharesItsBoardWithMutants => true;
    internal override IEnumerable<string> OtherWords =>
    [
        "switch target creature's power until end of turn",
        "switch target creature's power and toughness permanently",
        "switch target creature's controller until end of turn",
    ];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var target = (Permanent)Put(game, foe, "Storm Crow");
        var bystander = (Permanent)Put(game, casters[0], "Horned Turtle");
        string Observe() => $"{target.GetEffectivePower()}/{target.GetEffectiveToughness()} "
            + $"{bystander.GetEffectivePower()}/{bystander.GetEffectiveToughness()}";

        return new Board(Observe, casters.Count % 2 == 1 ? "2/1 1/4" : "1/2 1/4")
        {
            Chosen = [target],
            Named = [target, bystander],
            Then = () =>
            {
                game.Services.Effects.ExpireEndOfTurn();
                Assert.Equal("1/2 1/4", Observe());
                return Task.CompletedTask;
            },
        };
    }
}
