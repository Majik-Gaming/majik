using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>
/// CR 201.4 — a player told to choose a card name chooses one, also while nothing
/// has been seen: a bot names a legal card for the prompt's restriction, from
/// what it may know.
/// </summary>
[Trait("Category", "Guard")]
public class BotNamesACardInAGameTests
{
    private const string Client = "client";
    private const string Stock = "stock";

    /// <summary>Every playable card of the pool whose text has a player choose a card name.</summary>
    private static readonly Lazy<string[]> Askers = new(() =>
    {
        var asks = new Regex(@"\b(chooses?\b[^.\n]{0,60}\bcard name\b|name a(ny)? [^.\n]{0,30}card\b)", RegexOptions.IgnoreCase);
        return EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue)
            .Where(e => e.Print.Faces.Any(f => asks.IsMatch(f.Printed.OracleText ?? "")))
            .Select(e => e.Print.Name)
            .Where(name => CardImplementation.IsPlayable(name, out _))
            .Order(StringComparer.Ordinal)
            .ToArray();
    });

    public static TheoryData<string, string, int> AskersBotsAndSeats()
    {
        var data = new TheoryData<string, string, int>();
        foreach (var card in Askers.Value)
            foreach (var bot in new[] { Client, Stock })
                foreach (var seats in new[] { 2, 4 })
                    data.Add(card, bot, seats);
        return data;
    }

    [Fact]
    public void TheCardsThatAskForANameAreFound() =>
        Askers.Value.Should().Contain(["Pithing Needle", "The Stone Brain"]);

    [Theory]
    [MemberData(nameof(AskersBotsAndSeats))]
    public async Task OnAnEmptyBoard_TheBotNamesALegalCard(string card, string bot, int seats)
    {
        using var game = Table(seats);
        Seat(game, game.Alice, bot);
        var named = Record(game);

        await CastAndUse(game, card);

        named.Refused.Should().BeEmpty();
        named.Names.Should().NotBeEmpty($"{card} asks for a card name")
            .And.OnlyContain(name => CardNameChoice.IsNameable(name, false));
    }

    [Theory]
    [InlineData(Client)]
    [InlineData(Stock)]
    public async Task ASeenCardIsNamed(string bot)
    {
        using var game = Table(2);
        Seat(game, game.Alice, bot);
        game.Place(game.Bob, "Mountain");
        game.Place(game.Bob, "Walking Ballista");
        var named = Record(game);

        await CastAndUse(game, "Pithing Needle");

        named.Names.Should().Equal("Walking Ballista");
    }

    [Theory]
    [InlineData(Client)]
    [InlineData(Stock)]
    public async Task ABasicLandIsNotWorthNaming(string bot)
    {
        using var game = Table(2);
        Seat(game, game.Alice, bot);
        game.Place(game.Bob, "Mountain");
        var named = Record(game);

        await CastAndUse(game, "Pithing Needle");

        named.Names.Should().ContainSingle().Which.Should().NotBe("Mountain");
    }

    [Theory]
    [InlineData(Client)]
    [InlineData(Stock)]
    public async Task AnOpponentsCommanderInTheCommandZoneIsSeen(string bot)
    {
        using var game = new TestGame(
            alice: new(Commanders: ["Talrand, Sky Summoner"]), bob: new(Commanders: ["Krenko, Mob Boss"]), format: GameFormat.Commander);
        Seat(game, game.Alice, bot);
        var named = Record(game);

        await CastAndUse(game, "Pithing Needle");

        named.Names.Should().Equal("Krenko, Mob Boss");
    }

    /// <summary>A default never shuts the bot's own cards off.</summary>
    [Theory]
    [InlineData(Client)]
    [InlineData(Stock)]
    public async Task WithNothingSeen_TheBotDoesNotNameItsOwnCard(string bot)
    {
        using var game = new TestGame(alice: new(Deck: ["Aether Vial", "Aether Vial"]));
        Seat(game, game.Alice, bot);
        var named = Record(game);

        await CastAndUse(game, "Pithing Needle");

        named.Names.Should().ContainSingle().Which.Should().NotBe("Aether Vial");
    }

    /// <summary>Meddling Mage is not proved yet; its "nonland" restriction is the mechanism's.</summary>
    [Theory]
    [InlineData(Client)]
    [InlineData(Stock)]
    public async Task ANonlandNameIsNotALand(string bot)
    {
        using var game = Table(2);
        Seat(game, game.Alice, bot);
        game.Place(game.Bob, "Wasteland");
        var named = Record(game);

        await CastAndUse(game, "Meddling Mage");

        named.Refused.Should().BeEmpty();
        named.Names.Should().ContainSingle().Which.Should().Match(name => CardNameChoice.IsNameable(name, true));
    }

    private static TestGame Table(int seats) =>
        seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new());

    private static void Seat(TestGame game, Player player, string bot) =>
        game.SetAgent(player, bot == Client
            ? new BotPlayerAgent(player, new BotConfig("Default"))
            : new HeuristicBotAgent());

    private sealed record Named(List<string> Names, List<RefusedAnswer> Refused);

    private static Named Record(TestGame game)
    {
        var named = new Named([], []);
        var channel = game.Game.Services.Decisions;
        channel.Refused += named.Refused.Add;
        channel.Decided += entry =>
        {
            if (entry.Decision is ChooseName) named.Names.Add((string)entry.Answer!);
        };
        return named;
    }

    /// <summary>Casts the card and passes until the stack is empty, then has an activation used: the
    /// bot may have used it with its own priority already.</summary>
    private static async Task CastAndUse(TestGame game, string name)
    {
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        // Cards in hand the bot has not seen: something for an ability to be aimed at.
        foreach (var opponent in game.Game.Players.Where(p => p != game.Alice))
            game.Place(opponent, "Grizzly Bears", ZoneType.Hand);
        game.AddMana(game.Alice, "WUBRG6");
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, []))).Should().BeTrue();
        await game.ResolveAsync();

        if (name != "The Stone Brain" || card.Zone != ZoneType.Battlefield) return;
        game.AddMana(game.Alice, "2");
        var ability = card.Abilities.OfType<ActivatedAbility>().Single();
        (await game.ActAsync(game.Alice, new PriorityAction.ActivateAbility(ability, []))).Should().BeTrue();
        await game.ResolveAsync();
    }
}
