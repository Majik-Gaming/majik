using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class OpponentNontokenSacrificeThreeSeatTests
{
    [Fact]
    [ThreeSeatProof("Lorehold Charm", 1, OpponentWordings.EachOpponent, 1)]
    public async Task LoreholdCharmTakesOneArtifactFromEachOpponentTogether()
    {
        using var game = new TestGame(carol: new());
        game.SetTurn(game.Alice);
        var own = game.Place(game.Alice, "Mind Stone");
        var first = game.Place(game.Bob, "Darksteel Ingot");
        var second = game.Place(game.Carol, "Ornithopter");
        var spare = game.Place(game.Carol, "Mind Stone");
        game.Script(game.Bob).QueueChoice(_ => [first]);
        game.Script(game.Carol).QueueChoice(options =>
        {
            first.Zone.Should().Be(ZoneType.Battlefield);
            options.Should().BeEquivalentTo(new[] { second, spare });
            return [second];
        });
        var charm = game.Place(game.Alice, "Lorehold Charm", ZoneType.Hand);
        game.AddMana(game.Alice, "RW");
        game.Script(game.Alice).QueueMode(0);
        (await game.CastAsync(game.Alice, charm)).Should().BeTrue();
        await game.ResolveAsync();

        own.Zone.Should().Be(ZoneType.Battlefield);
        spare.Zone.Should().Be(ZoneType.Battlefield);
        first.Zone.Should().Be(ZoneType.Graveyard);
        second.Zone.Should().Be(ZoneType.Graveyard);
    }
}
