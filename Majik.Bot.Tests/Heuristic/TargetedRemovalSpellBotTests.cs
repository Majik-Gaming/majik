using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Heuristic;

/// <summary>Project item 348809445: a bot casts a destroy or exile spell of the shared family at an opponent's permanent,
/// and keeps it while the only legal target is its own (CR 601.2c).</summary>
public sealed class TargetedRemovalSpellBotTests
{
    private static TestGame Table(params string[] lands)
    {
        var library = Enumerable.Repeat("Wastes", 10).ToArray();
        var game = new TestGame(new(Deck: library), new(Deck: library, Life: 200), new(Deck: library, Life: 200));
        foreach (var land in lands) game.Place(game.Alice, land);
        game.SetAgent(game.Alice, BotSeat.Create(game.Alice, "Midrange", 1));
        return game;
    }

    [Theory]
    [InlineData("Terminate", ZoneType.Graveyard)]
    [InlineData("Doom Blade", ZoneType.Graveyard)]
    [InlineData("Eliminate", ZoneType.Graveyard)]
    [InlineData("Vanishing Verse", ZoneType.Exile)]
    [InlineData("Utter End", ZoneType.Exile)]
    [InlineData("Unmake", ZoneType.Exile)]
    public async Task TheBotRemovesAnOpponentsPermanent_AndNeverItsOwn(string name, ZoneType to)
    {
        using var game = Table("Swamp", "Mountain", "Plains", "Swamp");
        // The bot's own creature is the largest, so that a pick by size alone would be its own.
        var ours = game.Place(game.Alice, "Watchwolf");
        var mine = game.Place(game.Alice, "Leatherback Baloth");
        var spell = game.Place(game.Alice, name, ZoneType.Hand);

        await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 2);

        (ours.Zone, mine.Zone).Should().Be((ZoneType.Battlefield, ZoneType.Battlefield));
        spell.Zone.Should().Be(ZoneType.Hand, "its only legal targets are the bot's own");

        var theirs = (Permanent)game.Place(game.Carol, "Centaur Courser");
        await game.PlayOnAsync(game.Alice, turn: 4, lastTurn: 4);

        spell.Zone.Should().Be(ZoneType.Graveyard, "the bot casts it once an opponent has a target");
        theirs.Zone.Should().Be(to);
        (ours.Zone, mine.Zone).Should().Be((ZoneType.Battlefield, ZoneType.Battlefield));
    }
}
