using FluentAssertions;
using Majik.Bot.Decks;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>A bot wishes for the card that helps soonest (CR 400.11b), and keeps a wish that would find nothing.</summary>
public sealed class WishCastTests
{
    public static TheoryData<bool> Bots => new() { true, false };

    private static TestGame Seated(bool clientBot, string deck, int life = 20)
    {
        TestSeat Seat(int at) => new(Life: at, Deck: [.. Enumerable.Repeat("Wastes", 10)]);
        var game = new TestGame(alice: Seat(life), bob: Seat(20));
        foreach (var player in game.Players)
            game.SetAgent(player, clientBot ? new BotPlayerAgent(player, new BotConfig(deck)) : new HeuristicBotAgent());
        game.SetTurn(game.Alice);
        return game;
    }

    private static void Lands(TestGame game, string name, int count)
    {
        for (var i = 0; i < count; i++) game.Place(game.Alice, name);
    }

    private static void Sideboard(TestGame game, IEnumerable<string> names)
    {
        foreach (var name in names) game.Place(game.Alice, name, ZoneType.Sideboard);
    }

    private static async Task<string?> Take(TestGame game, Func<ICard, bool> wanted)
    {
        using var scope = game.Game.EnterScope();
        var agent = new BotPlayerAgent(game.Alice, new BotConfig("RubyStorm"));
        var card = await new WishTutorEffect(wanted)
            .ResolveAsync(game.Alice, Majik.Core.Decisions.AgentDecisions.Of(agent), game: null);
        return card?.Name;
    }

    // Echoing Truth is listed first and needs blue; with two Mountains open Abrade is the one that can be cast.
    [Theory]
    [InlineData("Mountain", "Abrade")]
    [InlineData("Island", "Echoing Truth")]
    public async Task TheStockSideboardsFirstCastableInstantIsTaken(string land, string taken)
    {
        using var game = Seated(clientBot: true, "RubyStorm");
        Sideboard(game, BotDeckSideboards.ByArchetype["RubyStorm"]);
        Lands(game, land, 2);

        (await Take(game, c => c.HasType(CardType.Instant))).Should().Be(taken);
    }

    // Nothing can be paid for now: the sweeper the next land casts comes before the card that stays dead.
    [Fact]
    public async Task ACardTheNextLandCasts_ComesBeforeOneItsLandsCannotMake()
    {
        using var game = Seated(clientBot: true, "RubyStorm");
        Sideboard(game, ["Damnation", "Pyroclasm"]);
        Lands(game, "Mountain", 1);

        (await Take(game, c => c.HasType(CardType.Sorcery))).Should().Be("Pyroclasm");
    }

    [Theory]
    [InlineData(1, "Forest")]
    [InlineData(6, "Wurmcoil Engine")]
    public async Task ABotShortOfLandsTakesTheLand(int lands, string taken)
    {
        using var game = Seated(clientBot: true, "EldraziTron");
        Sideboard(game, ["Wurmcoil Engine", "Forest"]);
        Lands(game, "Wastes", lands);

        (await Take(game, c => c.HasType(CardType.Creature) || c.HasType(CardType.Land))).Should().Be(taken);
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task AWishWithSomethingToTake_IsCast(bool clientBot)
    {
        using var game = Seated(clientBot, "RubyStorm");
        Sideboard(game, ["Pyroclasm"]);
        Lands(game, "Mountain", 2);
        var wish = game.Place(game.Alice, "Burning Wish", ZoneType.Hand);

        await game.ResolveAsync();

        wish.Zone.Should().Be(ZoneType.Exile);
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task AWishWithNothingToTake_IsKept(bool clientBot)
    {
        using var game = Seated(clientBot, "RubyStorm");
        Sideboard(game, ["Abrade"]);
        Lands(game, "Mountain", 2);
        var wish = game.Place(game.Alice, "Burning Wish", ZoneType.Hand);

        await game.ResolveAsync();

        wish.Zone.Should().Be(ZoneType.Hand);
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task DeathWishIsKeptWhenItWouldTakeTheLastLife(bool clientBot)
    {
        using var game = Seated(clientBot, "Default", life: 1);
        Sideboard(game, ["Grizzly Bears"]);
        Lands(game, "Swamp", 3);
        var wish = game.Place(game.Alice, "Death Wish", ZoneType.Hand);

        await game.ResolveAsync();

        wish.Zone.Should().Be(ZoneType.Hand);
    }

    // CR 704.5a–b — the spell has to be safe for both the library and the life total.
    [Theory]
    [MemberData(nameof(Bots))]
    public async Task ADrawThatCostsLifeIsKeptWhenEitherWouldLose(bool clientBot)
    {
        foreach (var name in new[] { "Cruel Bargain", "Infernal Contract" })
        foreach (var (life, cards) in new[] { (1, 6), (2, 3), (2, 6) })
        {
            using var game = new TestGame(alice: new TestSeat(Life: life, Deck: [.. Enumerable.Repeat("Wastes", cards)]));
            var alice = game.Alice;
            game.SetAgent(alice, clientBot ? new BotPlayerAgent(alice, new BotConfig("Default")) : new HeuristicBotAgent());
            game.SetTurn(alice);
            Lands(game, "Swamp", 3);
            var spell = game.Place(alice, name, ZoneType.Hand);

            await game.ResolveAsync();

            alice.HasLost.Should().BeFalse();
            spell.Zone.Should().Be(life == 1 || cards < 4 ? ZoneType.Hand : ZoneType.Graveyard,
                "{0} draws four and takes half of {1} life with {2} cards left", name, life, cards);
        }
    }
}
