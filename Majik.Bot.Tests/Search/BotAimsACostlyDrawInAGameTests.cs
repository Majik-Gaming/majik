using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Search;

/// <summary>A draw that makes its target discard more than they drew (CR 121.2, 701.9a), in real games: the bot aims it at
/// the opponent who loses the most by it and holds it while nobody would. Hand sizes are public (CR 402.3).</summary>
[Trait("NotAGuard", "plays real games")]
public sealed class BotAimsACostlyDrawInAGameTests
{
    private static readonly string[] Library = [.. Enumerable.Repeat("Island", 20)];

    private static (TestGame Game, BotPlayerAgent Bot, ICard Spell) NewGame(string strategy, string name, params int[] hands)
    {
        static TestSeat Seat() => new(Deck: Library);
        var game = new TestGame(alice: Seat(), bob: Seat(), carol: hands.Length > 2 ? Seat() : null,
            dave: hands.Length > 3 ? Seat() : null);
        game.SetTurn(game.Alice);
        for (var seat = 0; seat < hands.Length; seat++)
            for (var i = 0; i < hands[seat]; i++) game.Place(game.Players[seat], "Craw Wurm", ZoneType.Hand);
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Island");
        var bot = new BotPlayerAgent(game.Alice, new BotConfig("Default", Strategy: strategy, RandomSeed: 1));
        game.SetAgent(game.Alice, bot);
        return (game, bot, game.Place(game.Alice, name, ZoneType.Hand));
    }

    [Theory]
    [InlineData(1, 5, 5)]
    [InlineData(1, 0, 5)]
    [InlineData(1, 5, 1)]
    [InlineData(2, 5, 1, 5, 0)]
    [InlineData(3, 5, 1, 0, 4)]
    public async Task WistfulThinking_IsAimedAtTheOpponentWhoLosesTheMost(int target, params int[] hands)
    {
        var (game, bot, spell) = NewGame("heuristic", "Wistful Thinking", hands);
        using var open = game;

        var action = await bot.ChoosePriorityActionAsync(game.Context(game.Alice));
        action.Should().BeOfType<PriorityAction.CastSpell>().Which.Card.Should().BeSameAs(spell);
        (await game.ActAsync(game.Alice, action)).Should().BeTrue();
        await game.ResolveAsync();

        for (var seat = 0; seat < hands.Length; seat++)
            game.Players[seat].Zones.Hand.Count.Should().Be(seat == target ? Math.Max(0, hands[seat] - 2) : hands[seat]);
    }

    [Theory]
    [InlineData("heuristic", false, 5, 0)]
    [InlineData("heuristic", false, 5, 0, 0, 0)]
    [InlineData("heuristic", true, 5, 5)]
    [InlineData("mcts", true, 5, 5)]
    public async Task WistfulThinking_IsHeld_WhileNoOpponentWouldLoseACard(string strategy, bool hexproof, params int[] hands)
    {
        var (game, bot, spell) = NewGame(strategy, "Wistful Thinking", hands);
        using var open = game;
        if (hexproof) game.Place(game.Bob, "Leyline of Sanctity");

        (await bot.ChoosePriorityActionAsync(game.Context(game.Alice))).Should().NotBeOfType<PriorityAction.CastSpell>();
        spell.Zone.Should().Be(ZoneType.Hand);
    }

    // The search bot weighs the cast itself; its aim is the same rule.
    [Fact]
    public async Task WistfulThinking_TheSearchBotAimsItAtTheOpponent()
    {
        var (game, _, spell) = NewGame("mcts", "Wistful Thinking", 5, 5);
        using var open = game;
        game.AddMana(game.Alice, "2U");

        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        await game.ResolveAsync();

        game.Alice.Zones.Hand.Count.Should().Be(5);
        game.Bob.Zones.Hand.Count.Should().Be(3);
    }

    // The draw gives more than the discard takes: still the bot's own.
    [Theory]
    [InlineData(5, 5)]
    [InlineData(5, 5, 5, 5)]
    public async Task CompulsiveResearch_IsStillTheBotsOwn(params int[] hands)
    {
        var (game, bot, spell) = NewGame("heuristic", "Compulsive Research", hands);
        using var open = game;

        var action = await bot.ChoosePriorityActionAsync(game.Context(game.Alice));
        action.Should().BeOfType<PriorityAction.CastSpell>().Which.Card.Should().BeSameAs(spell);
        (await game.ActAsync(game.Alice, action)).Should().BeTrue();
        await game.ResolveAsync();

        game.Alice.Zones.Library.Count.Should().Be(17);
        game.Players.Skip(1).Should().OnlyContain(p => p.Zones.Library.Count == 20 && p.Zones.Hand.Count == 5);
    }
}
