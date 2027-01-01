using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Xunit;
using static Majik.Core.Api.Tests.Families.WatchedAttackCohortInAGameTests;

namespace Majik.Core.Api.Tests.Families;

public sealed class ColorChangeBotsInAGameTests
{
    public static TheoryData<int, bool, string, string, ManaColor> Wisps()
    {
        var cases = new TheoryData<int, bool, string, string, ManaColor>();
        foreach (var seats in new[] { 2, 4 })
        foreach (var shipped in new[] { false, true })
        {
            cases.Add(seats, shipped, "Aphotic Wisps", "B", ManaColor.Black);
            cases.Add(seats, shipped, "Cerulean Wisps", "U", ManaColor.Blue);
            cases.Add(seats, shipped, "Crimson Wisps", "R", ManaColor.Red);
            cases.Add(seats, shipped, "Niveous Wisps", "W", ManaColor.White);
            cases.Add(seats, shipped, "Viridescent Wisps", "G", ManaColor.Green);
        }
        return cases;
    }

    [Theory]
    [MemberData(nameof(Wisps))]
    public async Task AColorCantripWithATargetedRiderWaitsForTheRightSide(
        int seats, bool shipped, string name, string mana, ManaColor color)
    {
        using var game = Seats(seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        var tapsTarget = color == ManaColor.White;
        game.SetTurn(you);
        var wrong = PutCreature(tapsTarget ? you : foe);
        var cantrip = game.Place(you, name, ZoneType.Hand);
        IPlayerAgent bot = shipped ? BotSeat.Create(you, "Midrange", seed: 7610, strategy: "heuristic") : new HeuristicBotAgent();
        game.SetAgent(you, bot);
        game.AddMana(you, mana);

        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Equal(ZoneType.Hand, cantrip.Zone);

        var right = PutCreature(tapsTarget ? foe : you);
        var draws = game.Record<CardDrawnEvent>();
        var action = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(cantrip, action.Card);
        Assert.True(await game.ActAsync(you, action));
        await game.ResolveAsync();

        Assert.Equal([color], CurrentCharacteristics.Colors(right));
        Assert.Equal([ManaColor.Blue], CurrentCharacteristics.Colors(wrong));
        Assert.Same(you, Assert.Single(draws).Player);
        if (color == ManaColor.Black) Assert.True(CombatAbilities.HasKeyword(right, "Fear"));
        if (color == ManaColor.Red) Assert.True(CombatAbilities.HasKeyword(right, "Haste"));
        if (color == ManaColor.Green) Assert.Equal(3, right.GetEffectivePower());
        if (color == ManaColor.Blue)
        {
            Assert.False(right.IsTapped);
            Assert.True(wrong.IsTapped);
        }
        if (tapsTarget) Assert.True(right.IsTapped);

        Permanent PutCreature(Player player)
        {
            var creature = (Permanent)game.Enter(player, "Wind Drake");
            if (color == ManaColor.Blue) creature.Tap();
            if (color != ManaColor.Red) creature.ClearSummoningSickness();
            return creature;
        }
    }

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
