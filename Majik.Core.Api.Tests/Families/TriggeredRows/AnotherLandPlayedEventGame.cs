using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class AnotherLandPlayedEventGame : TriggerEventGame
{
    internal const string PrintedHead = AnotherLandPlayedTriggerFamily.Printed;

    internal override string Id => "another-land-played";
    internal override IReadOnlyList<string> Heads => [AnotherLandPlayedTriggerFamily.Printed];

    internal override async Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        await game.EnterAsync(you, "Island");
        Assert.DoesNotContain(game.Services.Triggers.QueuedSince(0), firing => firing.Source == source);
        var rival = game.Players.Last(player => player != you);
        game.SetTurn(rival);
        var theirLand = game.Place(rival, "Forest", ZoneType.Hand);
        Assert.True(await game.ActAsync(rival, new PriorityAction.PlayLand(theirLand)));
        Assert.DoesNotContain(game.Services.Triggers.QueuedSince(0), firing => firing.Source == source);
        game.SetTurn(you);
        var played = game.Place(you, "Mountain", ZoneType.Hand);
        Assert.True(await game.ActAsync(you, new PriorityAction.PlayLand(played)));
        var happened = watch();
        await game.ResolveAsync();
        happened(1);
    }
}
