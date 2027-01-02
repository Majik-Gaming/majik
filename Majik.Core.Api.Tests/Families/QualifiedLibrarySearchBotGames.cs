using Majik.Bot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[OwnCardRows("both bots take the private search choice at a four-seat table")]
public sealed class QualifiedLibrarySearchBotGames
{
    [Theory]
    [InlineData("Borderland Ranger", false, false)]
    [InlineData("Borderland Ranger", false, true)]
    [InlineData("Call the Gatewatch", false, false)]
    [InlineData("Call the Gatewatch", false, true)]
    [InlineData("Captain Sisay", true, false)]
    [InlineData("Captain Sisay", true, true)]
    [InlineData("Fabricate", false, false)]
    [InlineData("Fabricate", false, true)]
    [InlineData("Demonic Tutor", false, false)]
    [InlineData("Demonic Tutor", false, true)]
    [InlineData("Transit Mage", false, false)]
    [InlineData("Transit Mage", false, true)]
    [InlineData("Planar Portal", true, false)]
    [InlineData("Planar Portal", true, true)]
    public async Task TheBotSearchesDuringAFourSeatGame(string name, bool activation, bool shipped)
    {
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 18)]);
        using var game = new TestGame(seat, seat, seat, seed: 71, dave: seat);
        foreach (var player in game.Players)
            game.SetAgent(player, shipped ? BotSeat.Create(player, "Default", 71, "heuristic") : new HeuristicBotAgent());
        var you = game.Alice;
        var source = game.Place(you, name, activation ? ZoneType.Battlefield : ZoneType.Hand);
        if (source is Majik.Core.Cards.Permanent permanent) permanent.ClearSummoningSickness();
        game.Place(you, "Jace Beleren", ZoneType.Library);
        game.Place(you, "Isamaru, Hound of Konda", ZoneType.Library);
        if (name == "Fabricate") game.Place(you, "Sphere of the Suns", ZoneType.Library);
        if (name is "Demonic Tutor" or "Transit Mage" or "Planar Portal")
        {
            game.Place(you, "Swamp");
            game.Place(you, "Hill Giant");
            game.Place(game.Bob, "Grizzly Bears");
        }
        if (name == "Transit Mage") game.Place(you, "Icy Manipulator", ZoneType.Library);
        foreach (var land in new[] { "Forest", "Plains", "Island", "Wastes" }) game.Place(you, land);
        if (name == "Planar Portal") game.Place(you, "Wastes");
        game.SetTurn(you, turn: 2);
        if (name == "Planar Portal" && !shipped) game.AddMana(you, "CCCCCC");
        var shuffles = game.Record<LibraryShuffledEvent>();
        var revealed = game.Record<CardRevealedEvent>();

        await game.ResolveAsync();
        var result = await game.PlayOnAsync(you, turn: 2, lastTurn: 5).WaitAsync(HangGuard.Bound);

        Assert.True(result.TurnsPlayed > 0);
        Assert.Single(shuffles, e => e.Player == you);
        if (name is "Demonic Tutor" or "Planar Portal")
        {
            Assert.DoesNotContain(revealed, e => e.Player == you && e.From == ZoneType.Library);
            Assert.Equal(name == "Demonic Tutor" ? ZoneType.Graveyard : ZoneType.Battlefield, source.Zone);
            return;
        }
        var choice = Assert.Single(revealed, e => e.Player == you && e.From == ZoneType.Library && e.Viewers is null);
        if (name == "Transit Mage") Assert.Equal("Icy Manipulator", choice.Card.Name);
        if (name == "Fabricate") Assert.Equal("Sphere of the Suns", choice.Card.Name);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheBotDoesNotPayToSearchAnEmptyLibrary(bool shipped)
    {
        var empty = new TestSeat(Deck: []);
        using var game = new TestGame(empty, empty, empty, dave: empty);
        var you = game.Alice;
        game.Place(you, "Planar Bridge");
        game.SetTurn(you);
        game.AddMana(you, "CCCCCCCC");
        IPlayerAgent agent = shipped ? BotSeat.Create(you, "Default", 71, "heuristic") : new HeuristicBotAgent();
        Assert.IsType<PriorityAction.PassAction>(await agent.ChoosePriorityActionAsync(game.Context(you)));
    }
}
