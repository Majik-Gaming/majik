using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Heuristic;

/// <summary>The bot of a seat with one damage spell in hand, for a whole turn: it never damages itself or what it controls,
/// casts nothing for X = 0 (CR 120.8), and uses the spell when it has something of an opponent's to damage.</summary>
public sealed class DamageSpellAimTests
{
    private static readonly string[] AtCreatures =
    [
        "Sear", "Strangle", "Thundering Rebuke", "Leaf Arrow", "Pierce the Sky", "Shredding Winds", "Roast", "Strafe", "Sunlance",
        "Heat Ray",
    ];

    private static readonly string[] AtPlayers =
        ["Lava Axe", "Lava Spike", "Burning Fields", "Searing Flesh", "Blaze", "Volcanic Geyser"];

    public static TheoryData<string, int> Creatures() => Rows(AtCreatures);

    public static TheoryData<string, int> Players() => Rows(AtPlayers);

    private static TheoryData<string, int> Rows(string[] names)
    {
        var data = new TheoryData<string, int>();
        foreach (var name in names)
            foreach (var seats in new[] { 2, 3 }) data.Add(name, seats);
        return data;
    }

    private static (TestGame Game, ICard Spell, List<DamageDealtEvent> Hits) Table(string name, int seats, int lands,
        string draws = "Wastes")
    {
        var library = Enumerable.Repeat(draws, 5).ToArray();
        var game = new TestGame(new(Deck: library), new(Deck: library), seats > 2 ? new(Deck: library) : null, playersGame: true);
        var land = name switch
        {
            "Sunlance" => "Plains",
            "Leaf Arrow" or "Pierce the Sky" or "Shredding Winds" => "Forest",
            _ => "Mountain",
        };
        for (var i = 0; i < lands; i++) game.Place(game.Alice, land);
        game.SetAgent(game.Alice, BotSeat.Create(game.Alice, "Burn", 7));
        return (game, game.Place(game.Alice, name, ZoneType.Hand), game.Record<DamageDealtEvent>());
    }

    private static void PlaceCreatures(TestGame game, Majik.Core.Players.Player player)
    {
        game.Place(player, "Grizzly Bears");
        game.Place(player, "Air Elemental");
    }

    [Theory]
    [MemberData(nameof(Creatures))]
    public async Task WithOnlyItsOwnCreatures_ItKeepsTheSpell(string name, int seats)
    {
        var (game, spell, hits) = Table(name, seats, lands: 7);
        using var _ = game;
        PlaceCreatures(game, game.Alice);

        await game.RunTurnAsync(game.Alice);

        spell.Zone.Should().Be(ZoneType.Hand);
        hits.Should().BeEmpty();
    }

    [Theory]
    [MemberData(nameof(Creatures))]
    public async Task WithAnOpposingCreature_ItDamagesThatOne(string name, int seats)
    {
        var (game, spell, hits) = Table(name, seats, lands: 7);
        using var _ = game;
        PlaceCreatures(game, game.Alice);
        PlaceCreatures(game, game.Bob);

        await game.RunTurnAsync(game.Alice);

        hits.Where(h => ReferenceEquals(h.SourceCard, spell)).Should().ContainSingle().Which.TargetCard!.Owner.Should().BeSameAs(game.Bob);
    }

    [Theory]
    [MemberData(nameof(Players))]
    public async Task ItAimsAtAnOpponent(string name, int seats)
    {
        var (game, spell, hits) = Table(name, seats, lands: 7);
        using var _ = game;
        PlaceCreatures(game, game.Alice);

        await game.RunTurnAsync(game.Alice);

        var hit = hits.Where(h => ReferenceEquals(h.SourceCard, spell)).Should().ContainSingle().Subject;
        hit.TargetPlayer.Should().NotBeNull().And.NotBeSameAs(game.Alice);
        hit.Amount.Should().BeGreaterThan(0);
    }

    [Theory]
    [InlineData("Blaze", 1)]
    [InlineData("Heat Ray", 1)]
    [InlineData("Volcanic Geyser", 2)]
    public async Task WithNoManaForX_ItKeepsTheSpell(string name, int lands)
    {
        var (game, spell, hits) = Table(name, seats: 2, lands, draws: "Hill Giant");
        using var _ = game;
        PlaceCreatures(game, game.Bob);

        await game.RunTurnAsync(game.Alice);

        spell.Zone.Should().Be(ZoneType.Hand);
        hits.Should().BeEmpty();
    }
}
