using FluentAssertions;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Heuristic;

/// <summary>Project item 352461493: a bot casts a graveyard return spell for the best creature card it has there.</summary>
public sealed class GraveyardReturnSpellBotTests
{
    [Theory]
    [InlineData("Disentomb", ZoneType.Hand)]
    [InlineData("Zombify", ZoneType.Battlefield)]
    public async Task TheBotReturnsItsBestCreature(string name, ZoneType to)
    {
        var library = Enumerable.Repeat("Wastes", 10).ToArray();
        using var game = new TestGame(new(Deck: library), new(Deck: library, Life: 200));
        foreach (var land in new[] { "Swamp", "Swamp", "Swamp", "Swamp" }) game.Place(game.Alice, land);
        game.SetAgent(game.Alice, BotSeat.Create(game.Alice, "Midrange", 1));
        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        var angel = game.Place(game.Alice, "Serra Angel", ZoneType.Graveyard);
        var spell = game.Place(game.Alice, name, ZoneType.Hand);

        await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 2);

        spell.Zone.Should().Be(ZoneType.Graveyard, "the bot casts it");
        angel.Zone.Should().Be(to);
        bears.Zone.Should().Be(ZoneType.Graveyard);
    }

    /// <summary>"Up to two target creature cards" with none there is legal to cast, but wastes the card (CR 115.6).</summary>
    [Theory]
    [InlineData("Dutiful Return", new string[0])]
    [InlineData("Dutiful Return", new[] { "Lightning Bolt" })]
    [InlineData("Regenesis", new string[0])]
    [InlineData("Wondrous Revival", new[] { "Grizzly Bears" })]
    [InlineData("Morbid Plunder", new string[0])]
    [InlineData("Fight On!", new string[0])]
    [InlineData("Soul Salvage", new string[0])]
    [InlineData("March of the Returned", new string[0])]
    [InlineData("Raise Dead", new[] { "Lightning Bolt" })]
    public async Task NothingWorthReturning_IsNotCast(string name, string[] graveyard)
    {
        using var game = Table();
        foreach (var card in graveyard) game.Place(game.Alice, card, ZoneType.Graveyard);
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 2);
        spell.Zone.Should().Be(ZoneType.Hand);
    }

    /// <summary>It returns what is worth most, and as many cards as it may.</summary>
    [Theory]
    [InlineData("Dutiful Return", ZoneType.Hand, new[] { "Serra Angel", "Hill Giant" }, new[] { "Grizzly Bears" })]
    [InlineData("Regrowth", ZoneType.Hand, new[] { "Shivan Dragon" }, new[] { "Forest" })]
    [InlineData("Obzedat's Aid", ZoneType.Battlefield, new[] { "Serra Angel" }, new[] { "Forest", "Ornithopter" })]
    [InlineData("Refurbish", ZoneType.Battlefield, new[] { "Wurmcoil Engine" }, new[] { "Ornithopter" })]
    [InlineData("Helping Hand", ZoneType.Battlefield, new[] { "Watchwolf" }, new[] { "Soul Warden" })]
    [InlineData("Wondrous Revival", ZoneType.Battlefield, new[] { "Ant-Man, Scott Lang", "Woodland Changeling" }, new string[0])]
    public async Task TheBest_IsReturned(string name, ZoneType to, string[] best, string[] rest)
    {
        using var game = Table();
        var bad = rest.Select(card => game.Place(game.Alice, card, ZoneType.Graveyard)).ToList();
        var good = best.Select(card => game.Place(game.Alice, card, ZoneType.Graveyard)).ToList();
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 2);
        spell.Zone.Should().Be(ZoneType.Graveyard, "cast");
        string.Join(",", good.Select(c => c.Name + ":" + c.Zone)).Should().Be(string.Join(",", good.Select(c => c.Name + ":" + to)));
        bad.Should().OnlyContain(c => c.Zone == ZoneType.Graveyard);
    }

    private static TestGame Table()
    {
        var library = Enumerable.Repeat("Wastes", 10).ToArray();
        var game = new TestGame(new(Deck: library), new(Deck: library, Life: 200));
        foreach (var land in new[] { "Swamp", "Swamp", "Forest", "Forest", "Plains", "Plains", "Island", "Island" })
            game.Place(game.Alice, land);
        game.SetAgent(game.Alice, BotSeat.Create(game.Alice, "Midrange", 1));
        return game;
    }
}
