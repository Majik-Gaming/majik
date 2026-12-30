using Majik.Bot;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Keywords;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class SpeedChoicesInAGameTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsAttackForSpeedAndKeepTheirManaSourceWhileShortOnMana(bool client)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        var player = game.Alice;
        var column = game.Place(player, "Starting Column");
        var attacker = (Permanent)game.Place(player, "Grizzly Bears");
        attacker.ClearSummoningSickness();
        SpeedRules.Change(player, 3);
        IPlayerAgent bot = client ? BotSeat.Create(player, "Default", 31, "heuristic") : new HeuristicBotAgent();
        game.SetAgent(player, bot);
        Assert.IsNotType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(player)));

        await game.RunTurnAsync(player, turn: 2);

        Assert.Equal(4, player.Speed);
        Assert.True(column.IsPresentOnBattlefield);
        Assert.Contains(game.Players.Skip(1), opponent => opponent.LifeTotal == 18);
        Assert.IsNotType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(player)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsAimTheFreePingWhereItCanIncreaseSpeed(bool client)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        var player = game.Alice;
        var pinger = (Permanent)game.Place(player, "Prodigal Pyromancer");
        pinger.ClearSummoningSickness();
        var shielded = (Permanent)game.Place(game.Bob, "Craw Wurm");
        game.Services.Replacements.Register(new PreventAllDamageToPlayerShield(shielded));
        SpeedRules.Change(player, 3);

        IPlayerAgent bot = client ? BotSeat.Create(player, "Default", 31, "heuristic") : new HeuristicBotAgent();
        game.SetAgent(player, bot);
        var action = Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(player)));
        Assert.True(await game.ActAsync(player, action));
        game.SetAgent(player, game.Script(player));
        await game.ResolveAsync();

        Assert.Equal(4, player.Speed);
        Assert.Equal(20, game.Bob.LifeTotal);
        Assert.Contains(game.Players.Skip(2), opponent => opponent.LifeTotal == 19);
    }

    [Theory]
    [InlineData(17)]
    [InlineData(41)]
    public async Task BothBotsFinishAFourSeatGameWithThePrintedSpeedCards(int seed)
    {
        var deck = new TestSeat(Deck: Enumerable.Repeat("Forest", 8).ToArray());
        using var game = new TestGame(deck, deck, deck, seed, dave: deck, playersGame: true);
        var starters = new[]
        {
            game.Place(game.Alice, "Starting Column", ZoneType.Hand),
            game.Place(game.Alice, "Aether Syphon", ZoneType.Hand),
            game.Place(game.Alice, "Swiftwing Assailant", ZoneType.Hand),
        };
        game.AddMana(game.Alice, "7UUW");
        foreach (var card in starters)
        {
            Assert.True(await game.CastAsync(game.Alice, card));
            await game.ResolveAsync();
        }
        Assert.Equal(1, game.Alice.Speed);

        for (var i = 0; i < game.Players.Count; i++)
        {
            var player = game.Players[i];
            game.SetAgent(player, i % 2 == 0 ? BotSeat.Create(player, "Default", seed + i, "heuristic") : new HeuristicBotAgent());
        }
        var result = await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 45).WaitAsync(HangGuard.Bound);
        Assert.NotNull(result.Winner);
        Assert.Equal(4, result.Standing.Rows.Count);
    }
}
