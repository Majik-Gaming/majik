using FluentAssertions;
using Majik.Bot.Search;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>CR 601.3b, 702.8a, 721.3d — a bot is given the spells a flash permission covers on another player's turn,
/// an Omen among them, and its games with such cards go on.</summary>
[Trait("NotAGuard", "plays its own games")]
public sealed class BotsAndFlashPermissionsTests
{
    private const string Whirlwing = "Whirlwing Stormbrood // Dynamic Soar";

    [Fact]
    public async Task OnAnOpponentsTurn_TheSearchBotIsGivenTheOmen_AndTheEngineTakesIt()
    {
        using var game = new TestGame();
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var card = game.Place(game.Alice, Whirlwing, ZoneType.Hand);
        game.SetTurn(game.Bob, StepStateType.Upkeep, turn: 2);
        game.AddMana(game.Alice, "2G");
        List<PriorityAction.CastSpell> Casts() => LegalActionEnumerator.ForPriority(game.Context(game.Alice), game.Alice)
            .OfType<PriorityAction.CastSpell>().Where(cast => ReferenceEquals(cast.Card, card)).ToList();
        Casts().Should().BeEmpty();
        game.Place(game.Alice, Whirlwing);

        var cast = Casts().First(c => c.AlternativeCost is AdventureAlternativeCost);
        game.Script(game.Alice).QueueTargets([bear]);
        (await game.ActAsync(game.Alice, cast)).Should().BeTrue();
        await game.ResolveAsync();

        card.Zone.Should().Be(ZoneType.Library);
        bear.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(3);
    }

    [Theory]
    [InlineData("heuristic", 1)]
    [InlineData("heuristic", 2)]
    [InlineData("frozen-fb1", 1)]
    public async Task BotGamesWithTheseCards_ReachTheirLastTurn(string strategy, int seed)
    {
        string[] block = ["Island", "Forest", Whirlwing, "Mountain", "Battlegrowth", "Shimmer Myr", "Forest", "Grizzly Bears",
            "Hypersonic Dragon", "Plains", "Blur of Heroism", "Island"];
        var deck = Enumerable.Range(0, 4).SelectMany(i => block.Skip((seed + i) % block.Length).Concat(block.Take((seed + i) % block.Length))).ToArray();
        using var game = new TestGame(alice: new(Life: 80, Deck: deck), bob: new(Life: 80, Deck: deck), seed: seed);
        var casts = game.Record<SpellCastEvent>();
        foreach (var player in game.Players) game.SetAgent(player, BotSeat.Create(player, "Default", seed, strategy));

        (await game.PlayFromStartAsync(game.Alice, turns: 16)).Should().NotBeNull();

        casts.Select(cast => cast.Spell.Card.Name).Should().Contain("Battlegrowth").And.Contain("Shimmer Myr");
    }
}
