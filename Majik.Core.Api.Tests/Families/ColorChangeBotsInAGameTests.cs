using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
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

    private static IPlayerAgent Seat(TestGame game, Player player, bool shipped)
    {
        IPlayerAgent bot = shipped ? BotSeat.Create(player, "Midrange", seed: 7610, strategy: "heuristic") : new HeuristicBotAgent();
        game.SetAgent(player, bot);
        return bot;
    }

    public enum Moment { Main, BeginningOfCombat, Attack, Defense, LethalBolt }

    public static TheoryData<int, bool, Moment> Moments()
    {
        var cases = new TheoryData<int, bool, Moment>();
        foreach (var seats in new[] { 2, 4 })
        foreach (var shipped in new[] { false, true })
        foreach (var moment in Enum.GetValues<Moment>()) cases.Add(seats, shipped, moment);
        return cases;
    }

    // A discard for +1/+1 and a color that decide nothing is a card thrown away.
    [Theory]
    [MemberData(nameof(Moments))]
    public async Task WildMongrelKeepsItsControllersHandWhenTheDiscardDecidesNothing(int seats, bool shipped, Moment moment)
    {
        using var game = Seats(seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        var mongrel = (Permanent)game.Place(you, "Wild Mongrel");
        var armodon = (Permanent)game.Place(foe, "Trained Armodon");
        mongrel.ClearSummoningSickness();
        armodon.ClearSummoningSickness();
        game.Place(you, "Hill Giant", ZoneType.Hand);
        game.Place(you, "Serra Angel", ZoneType.Hand);
        var bot = Seat(game, you, shipped);
        game.SetTurn(you, moment == Moment.BeginningOfCombat ? StepStateType.BeginningOfCombat : StepStateType.PreCombatMain);
        if (moment == Moment.Attack) await Declare(game, you, (mongrel, foe));
        if (moment == Moment.Defense) await Declare(game, foe, (armodon, you));
        // Three damage kills a 2/2 that grows once.
        if (moment == Moment.LethalBolt) await ScenarioKit.Cast(game, foe, "Lightning Bolt", "R", mongrel);

        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(you)));
    }

    // CR 608.2b: one discard makes the removal's target illegal; the next spell asks no color, so nothing more is spent.
    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task WildMongrelDiscardsOnceToEscapeRemoval(int seats, bool shipped)
    {
        using var game = Seats(seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        var mongrel = game.Place(you, "Wild Mongrel");
        for (var i = 0; i < 3; i++) game.Place(you, "Hill Giant", ZoneType.Hand);
        var hand = you.Zones.Hand.Count;
        var bot = Seat(game, you, shipped);
        game.SetTurn(foe);
        await ScenarioKit.Cast(game, foe, "Doom Blade", "1B", mongrel);
        var use = Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.True(await game.ActAsync(you, use));
        using (game.Game.EnterScope())
            await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, p => AgentRegistry.Get(p) ?? game.Script(p), game.Context());
        Assert.Equal([ManaColor.Black], CurrentCharacteristics.Colors(mongrel));
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, mongrel.Zone);

        await ScenarioKit.Cast(game, foe, "Doom Blade", "1B", game.Place(you, "Grizzly Bears"));
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Equal(hand - 1, you.Zones.Hand.Count);
    }

    // CR 509.1a: one blocker less changes nothing while another can still block.
    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task AColorThatLeavesAnotherBlockerIsNotBought(int seats, bool shipped)
    {
        using var game = Seats(seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        var attacker = (Permanent)game.Place(you, "Fylamarid");
        attacker.ClearSummoningSickness();
        for (var i = 0; i < 3; i++) game.Place(foe, "Serra Angel");
        await Declare(game, you, (attacker, foe));
        var bot = Seat(game, you, shipped);
        game.AddMana(you, "U");

        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(you)));
    }

    // Its own removal is on the way: nothing is done that would make that target illegal (CR 608.2b).
    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task TheBotDoesNotSaveTheCreatureItIsKilling(int seats, bool shipped)
    {
        using var game = Seats(seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        var visionary = (Permanent)game.Place(you, "Tidal Visionary");
        visionary.ClearSummoningSickness();
        game.SetTurn(you);
        await ScenarioKit.Cast(game, you, "Doom Blade", "1B", game.Place(foe, "Serra Angel"));
        var bot = Seat(game, you, shipped);

        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(you)));
    }

    // A pump with a color beside it waits like any other pump, and is spent when the color saves a creature.
    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task TraitorsClutchWaitsUntilItsColorDecidesSomething(int seats, bool shipped)
    {
        using var game = Seats(seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        var bears = (Permanent)game.Place(you, "Grizzly Bears");
        bears.Tap();
        game.Place(foe, "Serra Angel");
        var clutch = game.Place(you, "Traitor's Clutch", ZoneType.Hand);
        var bot = Seat(game, you, shipped);
        game.SetTurn(you);
        game.AddMana(you, "4B");
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(you)));

        await ScenarioKit.Cast(game, foe, "Doom Blade", "1B", bears);
        var cast = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(clutch, cast.Card);
        Assert.True(await game.ActAsync(you, cast));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, bears.Zone);
        Assert.Equal([ManaColor.Black], CurrentCharacteristics.Colors(bears));
    }

    // Flying and a color serve no opposing creature, and its own controller attacks with nothing now.
    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task DiscipleOfKangeeHelpsOnlyItsOwnSide(int seats, bool shipped)
    {
        using var game = Seats(seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        var disciple = (Permanent)game.Place(you, "Disciple of Kangee");
        disciple.ClearSummoningSickness();
        game.Place(foe, "Serra Angel");
        var bot = Seat(game, you, shipped);
        game.SetTurn(foe);
        game.AddMana(you, "U");
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(you)));
    }

    // CR 601.2c: the spell is aimed at the creature it was cast to save, not at the biggest one on the table.
    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task ALaceIsAimedAtTheCreatureItSaves(int seats, bool shipped)
    {
        using var game = Seats(seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        game.Place(you, "Hill Giant");
        var bears = game.Place(you, "Grizzly Bears");
        foreach (var player in game.Players) game.Place(player, "Serra Angel");
        for (var i = 0; i < 2; i++) game.Place(you, "Deathlace", ZoneType.Hand);
        var bot = Seat(game, you, shipped);
        game.SetTurn(foe);
        game.AddMana(you, "BB");
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(you)));

        await ScenarioKit.Cast(game, foe, "Doom Blade", "1B", bears);
        var cast = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.True(await game.ActAsync(you, cast));
        // The first one is enough.
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, bears.Zone);
        Assert.Equal([ManaColor.Black], CurrentCharacteristics.Colors(bears));
    }

    // CR 509.1a, 601.2c: together the blockers are worth a card that none of them is worth alone, and nothing else is aimed at.
    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task OneOrMoreTargetsAreTheBlockersThatMatter(int seats, bool shipped)
    {
        using var game = Seats(seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        var attacker = (Permanent)game.Place(you, "Fylamarid");
        attacker.ClearSummoningSickness();
        Permanent[] blockers = [(Permanent)game.Place(foe, "Serra Angel"), (Permanent)game.Place(foe, "Serra Angel")];
        game.Place(foe, "Grizzly Bears");
        game.Place(you, "Hill Giant");
        game.Place(you, "Sea Kings' Blessing", ZoneType.Hand);
        await Declare(game, you, (attacker, foe));
        var bot = Seat(game, you, shipped);
        game.AddMana(you, "U");

        var cast = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.True(await game.ActAsync(you, cast));
        Assert.True(Assert.IsType<Majik.Core.Spells.Spell>(game.Services.Stack.Top).ChosenTargets.ToHashSet().SetEquals(blockers));
        await game.ResolveAsync();
        Assert.All(blockers, blocker => Assert.False(BlockLegality.CanBlock(blocker, attacker, game.Services.Effects)));
    }
}
