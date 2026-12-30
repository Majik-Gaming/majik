using Majik.Bot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests;

public sealed class LevelersInAFourBotGameTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsSpendSpareManaOnTheNextBand(bool clientBot)
    {
        using var game = new TestGame();
        var who = game.Alice;
        var leveler = (Permanent)game.Enter(who, "Joraga Treespeaker");
        IPlayerAgent bot = clientBot
            ? new BotPlayerAgent(who, new BotConfig("Default", RandomSeed: 71102, Strategy: "heuristic"))
            : new HeuristicBotAgent();
        game.SetAgent(who, bot);

        game.AddMana(who, "1G");
        var choice = Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(who)));
        Assert.Same(leveler, choice.Ability.Source);
        Assert.True(await game.ActAsync(who, choice));
        await game.ResolveAsync();
        Assert.Equal(1, leveler.Counters.Count(CounterType.Level));

        leveler.Counters.Add(CounterType.Level, 4);
        game.AddMana(who, "1G");
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(who)));
    }

    [Fact]
    public async Task FiveLevelersAreCastByBothBotsInASeededFourSeatGame()
    {
        const int seed = 71102;
        var deck = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 12)]);
        using var game = new TestGame(deck, deck, deck, seed, dave: deck, playersGame: true);
        for (var i = 0; i < game.Players.Count; i++)
        {
            var player = game.Players[i];
            game.SetAgent(player, i % 2 == 0
                ? new BotPlayerAgent(player, new BotConfig("Default", RandomSeed: seed + i, Strategy: "heuristic"))
                : new HeuristicBotAgent());
        }

        var cards = new[]
        {
            game.Place(game.Alice, "Joraga Treespeaker", ZoneType.Hand),
            game.Place(game.Alice, "Beastbreaker of Bala Ged", ZoneType.Hand),
            game.Place(game.Bob, "Caravan Escort", ZoneType.Hand),
            game.Place(game.Bob, "Student of Warfare", ZoneType.Hand),
            game.Place(game.Carol!, "Halimar Wavewatch", ZoneType.Hand),
        };
        Assert.All(cards, card => Assert.Null(CardImplementation.RefusalOf(card)));
        for (var i = 0; i < 4; i++)
        {
            game.Place(game.Alice, "Forest");
            game.Place(game.Bob, "Plains");
            game.Place(game.Carol!, "Island");
        }

        var casts = game.Record<SpellCastEvent>();
        var result = await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 44).WaitAsync(HangGuard.Bound);
        output.WriteLine($"Seed {seed}: {result.TurnsPlayed} turns and {casts.Count} spells cast.");
        Assert.All(cards, card => Assert.Contains(casts, cast => ReferenceEquals(cast.Spell.Card, card)));
        Assert.Equal(4, result.Standing.Rows.Count);
    }
}
