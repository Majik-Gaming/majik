using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Xunit;
using static Majik.Core.Api.Tests.Families.WatchedAttackCohortInAGameTests;

namespace Majik.Core.Api.Tests.Families;

public sealed class ColorChangeBotsInAGameTests
{
    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task AColorChangingActivationWaitsUntilItCanSaveACreature(int seats, bool shipped)
    {
        using var game = Seats(seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        var visionary = (Permanent)game.Place(you, "Tidal Visionary");
        visionary.ClearSummoningSickness();
        var bears = game.Place(you, "Grizzly Bears");
        IPlayerAgent bot = shipped ? BotSeat.Create(you, "Midrange", seed: 7610, strategy: "heuristic") : new HeuristicBotAgent();
        game.SetAgent(you, bot);

        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        await ScenarioKit.Cast(game, foe, "Doom Blade", "1B", bears);
        var use = Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.True(await game.ActAsync(you, use));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, bears.Zone);
        Assert.Equal([ManaColor.Black], CurrentCharacteristics.Colors(bears));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task AColorChangeOpensAnAttackBeforeBlocks(int seats, bool shipped)
    {
        using var game = Seats(seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        var attacker = (Permanent)game.Place(you, "Fylamarid");
        var blocker = (Permanent)game.Place(foe, "Serra Angel");
        attacker.ClearSummoningSickness();
        await Declare(game, you, (attacker, foe));
        Assert.True(BlockLegality.CanBlock(blocker, attacker, game.Services.Effects));
        IPlayerAgent bot = shipped ? BotSeat.Create(you, "Midrange", seed: 7610, strategy: "heuristic") : new HeuristicBotAgent();
        game.SetAgent(you, bot);
        game.AddMana(you, "U");

        var action = Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.True(await game.ActAsync(you, action));
        await game.ResolveAsync();

        Assert.Equal([ManaColor.Blue], CurrentCharacteristics.Colors(blocker));
        Assert.False(BlockLegality.CanBlock(blocker, attacker, game.Services.Effects));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task AColorCantripIsWorthCastingForItsCard(int seats, bool shipped)
    {
        using var game = Seats(seats);
        var you = game.Alice;
        game.SetTurn(you);
        game.Place(you, "Grizzly Bears");
        var cantrip = game.Place(you, "Quickchange", ZoneType.Hand);
        IPlayerAgent bot = shipped ? BotSeat.Create(you, "Midrange", seed: 7610, strategy: "heuristic") : new HeuristicBotAgent();
        game.SetAgent(you, bot);
        game.AddMana(you, "1U");
        var draws = game.Record<CardDrawnEvent>();

        var action = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(cantrip, action.Card);
        Assert.True(await game.ActAsync(you, action));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, cantrip.Zone);
        Assert.Same(you, Assert.Single(draws).Player);
    }
}
