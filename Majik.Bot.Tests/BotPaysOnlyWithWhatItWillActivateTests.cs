using FluentAssertions;
using Majik.Core.Api;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>
/// CR 601.2g / 605.3a — a mana ability that sacrifices another permanent, or
/// discards a card, is one a bot does not activate
/// (BotManaPolicy.WillActivate), so it does not propose a cast or
/// activation only such an ability could pay. Real games, the bot deciding
/// everything.
/// </summary>
public sealed class BotPaysOnlyWithWhatItWillActivateTests
{
    private static TestGame Table(string strategy = "heuristic")
    {
        var game = new TestGame(bob: new(Deck: ["Island", "Island", "Island"]));
        game.Place(game.Alice, "Colossal Dreadmaw", ZoneType.Library);
        game.Place(game.Alice, "Colossal Dreadmaw", ZoneType.Library);
        game.SetAgent(game.Alice, BotSeat.Create(game.Alice, "Burn", 1, strategy));
        return game;
    }

    private static async Task<(List<CastReversedEvent> Casts, List<ActivationReversedEvent> Activations)> PlayTurn(TestGame game)
    {
        var casts = game.Record<CastReversedEvent>();
        var activations = game.Record<ActivationReversedEvent>();
        await game.RunTurnAsync(game.Alice);
        return (casts, activations);
    }

    [Theory]
    [InlineData("heuristic")]
    [InlineData("mcts")]
    public async Task OnlyAnAltarCouldPay_TheBotDoesNotProposeTheCast(string strategy)
    {
        using var game = Table(strategy);
        game.Place(game.Alice, "Phyrexian Altar");
        game.Place(game.Alice, "Savannah Lions");
        game.Place(game.Alice, "Savannah Lions");
        var stone = game.Place(game.Alice, "Mind Stone", ZoneType.Hand);

        var (casts, _) = await PlayTurn(game);

        casts.Should().BeEmpty();
        stone.Zone.Should().Be(ZoneType.Hand);
        game.Alice.Zones.Battlefield.GetCards().Count(c => c.Name == "Savannah Lions").Should().Be(2);
    }

    [Theory]
    [InlineData("heuristic")]
    [InlineData("mcts")]
    public async Task OnlyPhyrexianTowersSacrificeCouldPay_TheBotDoesNotProposeTheCast(string strategy)
    {
        using var game = Table(strategy);
        game.Place(game.Alice, "Phyrexian Tower");
        game.Place(game.Alice, "Savannah Lions");
        var corpse = game.Place(game.Alice, "Walking Corpse", ZoneType.Hand);

        var (casts, _) = await PlayTurn(game);

        casts.Should().BeEmpty();
        corpse.Zone.Should().Be(ZoneType.Hand);
    }

    [Fact]
    public async Task PhyrexianTowersPlainMana_StillPays()
    {
        using var game = Table();
        game.Place(game.Alice, "Phyrexian Tower");
        game.Place(game.Alice, "Wastes");
        game.Place(game.Alice, "Savannah Lions");
        var stone = game.Place(game.Alice, "Mind Stone", ZoneType.Hand);

        var (casts, _) = await PlayTurn(game);

        casts.Should().BeEmpty();
        stone.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    public async Task OnlySkirkProspectorCouldPay_TheBotDoesNotProposeItsCommander()
    {
        using var game = new TestGame(format: GameFormat.Commander,
            alice: new(Deck: ["Colossal Dreadmaw", "Colossal Dreadmaw"], Commanders: ["Pashalik Mons"]),
            bob: new(Deck: ["Island", "Island", "Island"], Commanders: ["Krenko, Mob Boss"]));
        game.SetAgent(game.Alice, BotSeat.Create(game.Alice, "Default", 1));
        game.Place(game.Alice, "Skirk Prospector");
        game.Place(game.Alice, "Mountain");
        game.Place(game.Alice, "Mountain");

        var (casts, _) = await PlayTurn(game);

        casts.Should().BeEmpty();
    }

    [Theory]
    [InlineData("heuristic")]
    [InlineData("mcts")]
    public async Task OnlySkirkProspectorCouldPay_TheBotDoesNotProposeTheFlashback(string strategy)
    {
        using var game = Table(strategy);
        game.Place(game.Alice, "Skirk Prospector");
        for (var i = 0; i < 4; i++) game.Place(game.Alice, "Mountain");
        var firebolt = game.Place(game.Alice, "Firebolt", ZoneType.Graveyard);

        var (casts, _) = await PlayTurn(game);

        casts.Should().BeEmpty();
        firebolt.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData("heuristic")]
    [InlineData("mcts")]
    public async Task OnlyAnAltarCouldPay_TheBotDoesNotProposeTheActivation(string strategy)
    {
        using var game = Table(strategy);
        game.Place(game.Alice, "Phyrexian Altar");
        game.Place(game.Alice, "Steadfast Unicorn");
        for (var i = 0; i < 4; i++) game.Place(game.Alice, "Savannah Lions");

        var (_, activations) = await PlayTurn(game);

        activations.Should().BeEmpty();
        game.Alice.Zones.Battlefield.GetCards().Count(c => c.Name == "Savannah Lions").Should().Be(4);
    }

    // A creature card that sacrifices itself for mana is not one a bot spends.
    [Fact]
    public async Task OnlyACreatureSacrificingItselfCouldPay_TheBotDoesNotProposeTheCast()
    {
        using var game = Table();
        game.Place(game.Alice, "Wild Cantor");
        game.Place(game.Alice, "Wastes");
        var sentry = game.Place(game.Alice, "Walking Corpse", ZoneType.Hand);

        var (casts, _) = await PlayTurn(game);

        casts.Should().BeEmpty();
        sentry.Zone.Should().Be(ZoneType.Hand);
    }

    // A land that sacrifices itself for more mana pays by tapping; the bot does not give it up for a spell.
    [Theory]
    [InlineData("heuristic", false)]
    [InlineData("mcts", false)]
    [InlineData("heuristic", true)]
    [InlineData("mcts", true)]
    public async Task ALandThatCouldSacrificeItself_OnlyTapsForTheCast(string strategy, bool anotherLand)
    {
        using var game = Table(strategy);
        var vein = game.Place(game.Alice, "Crystal Vein");
        if (anotherLand) game.Place(game.Alice, "Wastes");
        var stone = game.Place(game.Alice, "Mind Stone", ZoneType.Hand);

        var (casts, _) = await PlayTurn(game);

        casts.Should().BeEmpty();
        vein.Zone.Should().Be(ZoneType.Battlefield);
        // The search may hold Mind Stone when it can cast it.
        if (strategy == "heuristic" || !anotherLand)
            stone.Zone.Should().Be(anotherLand ? ZoneType.Battlefield : ZoneType.Hand);
    }

    // The other side of the policy: what is made to be spent is still counted
    // and spent, an Eldrazi Spawn or Scion included (a token that is a creature).
    [Theory]
    [InlineData("Treasure")]
    [InlineData("Gold")]
    [InlineData("Eldrazi Spawn")]
    [InlineData("Eldrazi Scion")]
    [InlineData("Lotus Petal")]
    public async Task ASourceMadeToBeSpent_StillPays(string source)
    {
        using var game = Table();
        game.Place(game.Alice, "Wastes");
        var spent = source switch
        {
            "Treasure" => TokenFactory.CreateTreasure(game.Alice),
            "Gold" => TokenFactory.CreatePredefined(PredefinedToken.Gold, game.Alice)[0],
            "Eldrazi Spawn" => TokenFactory.CreateEldraziSpawn(game.Alice),
            "Eldrazi Scion" => EldraziSkyspawnerFactory.CreateEldraziScionToken(game.Alice),
            _ => (ICard)game.Place(game.Alice, source),
        };
        var stone = game.Place(game.Alice, "Mind Stone", ZoneType.Hand);

        var (casts, _) = await PlayTurn(game);

        casts.Should().BeEmpty();
        stone.Zone.Should().Be(ZoneType.Battlefield);
        spent.Zone.Should().NotBe(ZoneType.Battlefield);
    }

    // The search sees the token go. For Mind Stone that is one mana source for another,
    // so it holds; a creature is worth the token. Full libraries: with two cards the
    // search scores the turns ahead as a game about to end.
    [Theory]
    [InlineData("Treasure")]
    [InlineData("Eldrazi Spawn")]
    public async Task TheSearch_SpendsATokenOnABetterCreature(string source)
    {
        using var game = new TestGame(new(Deck: [.. Enumerable.Repeat("Colossal Dreadmaw", 40)]),
            new(Deck: [.. Enumerable.Repeat("Island", 40)]));
        game.SetAgent(game.Alice, BotSeat.Create(game.Alice, "Burn", 1, "mcts"));
        game.Place(game.Alice, "Wastes");
        var token = source == "Treasure"
            ? (ICard)TokenFactory.CreateTreasure(game.Alice) : TokenFactory.CreateEldraziSpawn(game.Alice);
        var myr = game.Place(game.Alice, "Omega Myr", ZoneType.Hand);

        var (casts, _) = await PlayTurn(game);

        casts.Should().BeEmpty();
        myr.Zone.Should().Be(ZoneType.Battlefield);
        token.Zone.Should().NotBe(ZoneType.Battlefield);
    }

    // CR 601.2g — one seat's policy is its own: at a table with bots a person's
    // offer still counts the Altar, and a bot beside them is not offered the cast.
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void APersonAmongBots_IsStillOfferedTheCast(int person)
    {
        TestSeat deck = new(Deck: ["Island", "Island", "Island"]);
        using var game = new TestGame(alice: deck, bob: deck, carol: deck, dave: deck);
        var seats = game.Game.PlayersAsSetUp;
        for (var i = 0; i < 4; i++)
        {
            if (i != person) game.SetAgent(seats[i], BotSeat.Create(seats[i], "Burn", i + 1));
            game.Place(seats[i], "Phyrexian Altar");
            game.Place(seats[i], "Savannah Lions");
            game.Place(seats[i], "Savannah Lions");
        }
        for (var i = 0; i < 4; i++)
        {
            var stone = game.Place(seats[i], "Mind Stone", ZoneType.Hand);
            game.SetTurn(seats[i]);

            OfferedPriorityActions.For(game.Context(seats[i])).OfType<PriorityAction.CastSpell>()
                .Any(c => c.Card == stone).Should().Be(i == person, $"seat {i}, person {person}");
        }
    }

    // The offer to a person is unchanged: the Altar's mana counts.
    [Fact]
    public void APersonIsStillOfferedTheCastTheAltarPays()
    {
        using var game = new TestGame(bob: new(Deck: ["Island", "Island", "Island"]));
        game.Place(game.Alice, "Phyrexian Altar");
        game.Place(game.Alice, "Savannah Lions");
        game.Place(game.Alice, "Savannah Lions");
        var stone = game.Place(game.Alice, "Mind Stone", ZoneType.Hand);
        game.SetTurn(game.Alice);

        OfferedPriorityActions.For(game.Context(game.Alice)).OfType<PriorityAction.CastSpell>()
            .Should().Contain(c => c.Card == stone);
    }
}
