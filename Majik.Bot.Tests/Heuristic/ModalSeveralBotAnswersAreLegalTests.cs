using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Heuristic;

/// <summary>CR 700.2a: neither bot answers the mode question with a mode the engine marks unavailable, for every card
/// that lets its caster choose several and boards that leave some, all or none of its modes.</summary>
[Trait("Category", "Guard")]
public sealed class ModalSeveralBotAnswersAreLegalTests
{
    // Each adds what one kind of target needs. A board is two of them, one, or none.
    private static readonly (string Card, ZoneType Zone, bool Own)[] Pieces =
    [
        ("Sol Ring", ZoneType.Battlefield, false),
        ("Glorious Anthem", ZoneType.Battlefield, false),
        ("Hill Giant", ZoneType.Battlefield, false),
        ("Wind Drake", ZoneType.Battlefield, false),
        ("Ornithopter", ZoneType.Battlefield, false),
        ("Elite Vanguard", ZoneType.Battlefield, true),
        ("Grizzly Bears", ZoneType.Battlefield, true),
        ("Grizzly Bears", ZoneType.Graveyard, true),
        ("Sol Ring", ZoneType.Graveyard, true),
        ("Glorious Anthem", ZoneType.Graveyard, true),
    ];

    public static TheoryData<string> Cards()
    {
        var rows = new TheoryData<string>();
        foreach (var entity in EmbeddedCardRepository.Shared.Search(null, implementedOnly: true, limit: int.MaxValue))
            if (NamedCardFactory.DeclaredDefinitionOf(entity.Name) is { Faces: [{ Spell.Effect: EffectDef.Modal { Max: > 1 } }] })
                rows.Add(entity.Name);
        return rows;
    }

    [Theory]
    [MemberData(nameof(Cards))]
    public async Task EveryAnswerIsAModeTheEngineOffers(string name)
    {
        foreach (var client in new[] { true, false })
            for (var first = -1; first < Pieces.Length; first++)
                for (var second = first; second < Pieces.Length; second++)
                    await Play(name, client, first, second);
    }

    private static async Task Play(string name, bool client, int first, int second)
    {
        var deck = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 12)]);
        using var game = new TestGame(deck, deck);
        game.SetTurn(game.Alice);
        var refused = new List<string>();
        game.Services.Decisions.Refused += answer => refused.Add(answer.ToString());
        foreach (var index in new[] { first, second }.Distinct().Where(index => index >= 0))
            game.Place(Pieces[index].Own ? game.Alice : game.Bob, Pieces[index].Card, Pieces[index].Zone);
        game.Place(game.Alice, "Forest", ZoneType.Hand);
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, "{W}{W}{W}{U}{U}{U}{B}{B}{B}{R}{R}{R}{G}{G}{G}{C}{C}{C}");
        game.SetAgent(game.Alice, client
            ? new BotPlayerAgent(game.Alice, new BotConfig("Midrange", Strategy: "heuristic", RandomSeed: 1))
            : new HeuristicBotAgent());
        // A mode can ask the other player too ("each player may", CR 101.4).
        game.Script(game.Bob).QueueYesNo(true);

        if (await game.CastAsync(game.Alice, spell)) await game.ResolveAsync();

        Assert.True(refused.Count == 0, $"{name}, client {client}, pieces {first} and {second}: {string.Join("; ", refused)}");
    }

    // CR 601.2c: both modes can only name the one artifact creature, and the bot's own artifact is the other answer.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ASecondRemovalModeIsNotTurnedOnTheBotsOwnPermanents(bool client)
    {
        var deck = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 12)]);
        using var game = new TestGame(deck, deck);
        game.SetTurn(game.Alice);
        var ring = game.Place(game.Alice, "Sol Ring");
        var bears = game.Place(game.Alice, "Craw Wurm");
        var anthem = game.Place(game.Alice, "Glorious Anthem");
        var land = game.Place(game.Alice, "Forest");
        var thopter = game.Place(game.Bob, "Ornithopter");
        var spell = game.Place(game.Alice, "Casualties of War", ZoneType.Hand);
        game.AddMana(game.Alice, "2BBGG");
        game.SetAgent(game.Alice, client
            ? new BotPlayerAgent(game.Alice, new BotConfig("Midrange", Strategy: "heuristic", RandomSeed: 1))
            : new HeuristicBotAgent());

        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, thopter.Zone);
        Assert.All(new[] { ring, bears, anthem, land }, own => Assert.Equal(ZoneType.Battlefield, own.Zone));
    }

    // Two modes over the same pool: each is aimed by its own effect, the harm at the other side and the help at the bot's.
    [Theory]
    [InlineData("Subtle Strike", "1B", true)]
    [InlineData("Subtle Strike", "1B", false)]
    [InlineData("Azula Always Lies", "1B", true)]
    [InlineData("Applied Biomancy", "GU", true)]
    [InlineData("Applied Biomancy", "GU", false)]
    [InlineData("Winterflame", "1UR", true)]
    [InlineData("Winterflame", "1UR", false)]
    public async Task EachModeIsAimedByItsOwnEffect(string name, string mana, bool client)
    {
        var deck = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 12)]);
        using var game = new TestGame(deck, deck);
        game.SetTurn(game.Alice);
        var own = (Permanent)game.Place(game.Alice, "Elite Vanguard");
        var rival = (Permanent)game.Place(game.Bob, "Llanowar Elves");
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, mana);
        game.SetAgent(game.Alice, client
            ? new BotPlayerAgent(game.Alice, new BotConfig("Midrange", Strategy: "heuristic", RandomSeed: 1))
            : new HeuristicBotAgent());

        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();

        Assert.NotEqual(ZoneType.Battlefield, rival.Zone);
        Assert.Equal((ZoneType.Battlefield, false), (own.Zone, own.IsTapped));
        // The bots keep a growth that ends with the turn for combat; the counter stays, so they take it.
        Assert.Equal(name is "Winterflame" or "Applied Biomancy" ? 2 : 3, own.GetEffectivePower());
    }

    // CR 601.2b: the bots announce an X that kills, and aim every mode at the other side.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ClanDefianceAimsEveryModeAtTheOtherSide(bool client)
    {
        var deck = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 12)]);
        using var game = new TestGame(deck, deck);
        game.SetTurn(game.Alice);
        var ownDrake = game.Place(game.Alice, "Wind Drake");
        var ownBears = game.Place(game.Alice, "Grizzly Bears");
        var bears = game.Place(game.Bob, "Grizzly Bears");
        var spell = game.Place(game.Alice, "Clan Defiance", ZoneType.Hand);
        foreach (var land in new[] { "Mountain", "Mountain", "Mountain", "Forest", "Forest" }) game.Place(game.Alice, land);
        game.SetAgent(game.Alice, client
            ? new BotPlayerAgent(game.Alice, new BotConfig("Midrange", Strategy: "heuristic", RandomSeed: 1))
            : new HeuristicBotAgent());

        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();

        Assert.Equal((ZoneType.Graveyard, 17), (bears.Zone, game.Bob.LifeTotal));
        Assert.Equal((ZoneType.Battlefield, ZoneType.Battlefield, 20), (ownDrake.Zone, ownBears.Zone, game.Alice.LifeTotal));
    }
}
