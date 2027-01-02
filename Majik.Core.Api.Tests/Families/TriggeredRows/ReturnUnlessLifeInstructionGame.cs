using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class ReturnUnlessLifeInstructionGame : TriggerInstructionGame
{
    private const string Return = "that player returns a permanent they control to its owner's hand";
    private readonly PerGame<Permanent> _chosen = new();

    internal override string Id => "return-unless-life";
    internal override IReadOnlyList<string> Words =>
    [
        Return + " unless they pay 2 life",
        "that player may pay 2 life. If they don't, they return a permanent they control to its owner's hand",
    ];

    internal override IEnumerable<string> HeadsFor(TriggerEventGame at, string words) =>
        at is EachStepEventGame ? [EachStepEventGame.EachPlayersUpkeep] : [];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        var chooser = game.Players.Last(player => player != you);
        var chosen = (Permanent)game.Place(chooser, "Forest");
        game.Place(chooser, "Grizzly Bears");
        game.Script(chooser).QueueYesNo(false);
        game.Script(chooser).QueueChoice(options => [Assert.Single(options, option => ReferenceEquals(option, chosen))]);
        _chosen[game] = chosen;
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var chosen = _chosen[game];
        var life = chosen.Owner!.LifeTotal;
        return times =>
        {
            Assert.Equal(times == 0 ? ZoneType.Battlefield : ZoneType.Hand, chosen.Zone);
            Assert.Equal(life, chosen.Owner.LifeTotal);
        };
    }
}
