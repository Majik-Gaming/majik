using Majik.Bot;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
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
    public async Task BothBotsTradeKickoffCelebrationsForAMeaningfulNewAttack(bool client)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        var player = game.Alice;
        var kickoff = game.Place(player, "Kickoff Celebrations");
        var bot = Bot(game, client);
        game.SetTurn(player);
        SpeedRules.Change(player, 4);
        Assert.IsNotType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(player)));

        var ghalta = (Permanent)game.Enter(player, "Ghalta, Primal Hunger");
        Assert.True(ghalta.HasSummoningSickness);
        await ActivateAndResolve(game, bot);
        Assert.Equal(ZoneType.Graveyard, kickoff.Zone);
        Assert.True(ghalta.HasEffectiveKeyword("Haste"));
    }

    [Theory]
    [InlineData(false, 20)]
    [InlineData(true, 20)]
    [InlineData(false, 3)]
    [InlineData(true, 3)]
    public async Task BothBotsOnlyTradeKickoffForASmallAttackerWhenItWins(bool client, int life)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var player = game.Alice;
        var kickoff = game.Place(player, "Kickoff Celebrations");
        var attacker = (Permanent)game.Enter(player, "Centaur Courser");
        game.Bob.SetLifeTotal(life);
        game.SetTurn(player);
        SpeedRules.Change(player, 4);
        var bot = Bot(game, client);

        Assert.True(attacker.HasSummoningSickness);
        if (life == 3)
        {
            await ActivateAndResolve(game, bot);
            var combat = await KeywordLines.FightInCurrentTurn(game, player, [attacker]);
            Assert.Equal(3, combat.DealtBy(attacker, game.Bob));
            Assert.Equal(0, game.Bob.LifeTotal);
            Assert.Equal(ZoneType.Graveyard, kickoff.Zone);
        }
        else
        {
            Assert.IsNotType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(player)));
            Assert.True(kickoff.IsPresentOnBattlefield);
            Assert.False(attacker.HasEffectiveKeyword("Haste"));
        }
    }

    [Theory]
    [InlineData(false, "Cobbled Lancer", "{3}{U}", 1)]
    [InlineData(true, "Cobbled Lancer", "{3}{U}", 1)]
    [InlineData(false, "Maestros Initiate", "{4}{U}", 2)]
    [InlineData(true, "Maestros Initiate", "{4}{U}", 2)]
    public async Task BothBotsDrawFromTheGraveyardWithoutSpeed(bool client, string name, string mana, int draws)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var player = game.Alice;
        var source = game.Place(player, name, ZoneType.Graveyard);
        var drawn = game.Record<Majik.Core.Events.CardDrawnEvent>();
        game.AddMana(player, mana);

        await ActivateAndResolve(game, Bot(game, client));

        Assert.Equal(0, player.Speed);
        Assert.Equal(ZoneType.Exile, source.Zone);
        Assert.Equal(draws, drawn.Count);
        Assert.Single(player.Zones.Hand.CardsView);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsFeedGasGuzzlerACreatureThatWouldDieAnyway(bool client)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        var player = game.Alice;
        game.Place(player, "Gas Guzzler");
        var wurm = game.Place(player, "Craw Wurm");
        var next = player.Zones.Library.CardsView[0];
        SpeedRules.Change(player, 4);
        game.AddMana(player, "{B}");
        var bot = Bot(game, client);
        Assert.IsNotType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(player)));

        var murder = game.Place(game.Bob, "Murder", ZoneType.Hand);
        game.AddMana(game.Bob, "{1}{B}{B}");
        Assert.True(await game.CastAsync(game.Bob, murder, wurm));
        await ActivateAndResolve(game, bot);
        Assert.Equal(ZoneType.Graveyard, wurm.Zone);
        Assert.Equal(ZoneType.Hand, next.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsDrawFromASurveyorWithManaLeftAfterASpell(bool client)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        var player = game.Alice;
        var surveyor = game.Place(player, "Goblin Surveyor", ZoneType.Graveyard);
        var bear = game.Place(player, "Grizzly Bears", ZoneType.Hand);
        var next = player.Zones.Library.CardsView[0];
        SpeedRules.Change(player, 4);
        game.AddMana(player, "{2}{G}");
        var bot = Bot(game, client);
        Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(player)));

        Assert.True(await game.CastAsync(player, bear));
        await game.ResolveAsync();
        game.AddMana(player, "{2}");
        await ActivateAndResolve(game, bot);
        Assert.Equal(ZoneType.Exile, surveyor.Zone);
        Assert.Equal(ZoneType.Hand, next.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsLeaveHazoretOutOfCombatBeforeMaxSpeed(bool client)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        var player = game.Alice;
        var hazoret = (Permanent)game.Place(player, "Hazoret, Godseeker");
        var opposing = (Permanent)game.Place(game.Bob, "Craw Wurm");
        opposing.ClearSummoningSickness();
        SpeedRules.Change(player, 3);
        game.SetAgent(player, Bot(game, client));
        game.Script(game.Bob).QueueAttackers(new CombatPlan([new(opposing, player)]));
        var blockers = game.Record<CreatureBlocksEvent>();

        Assert.False(BlockLegality.CanBlock(hazoret, opposing, null));
        await game.RunTurnAsync(game.Bob, turn: 2);
        Assert.Equal(14, player.LifeTotal);
        Assert.DoesNotContain(blockers, block => ReferenceEquals(block.Blocker, hazoret));

        var bear = (Permanent)game.Place(player, "Grizzly Bears");
        bear.ClearSummoningSickness();
        var attackers = game.Record<CreatureAttacksEvent>();
        await game.RunTurnAsync(player, turn: 3);
        Assert.Contains(attackers, attack => ReferenceEquals(attack.Attacker, bear));
        Assert.DoesNotContain(attackers, attack => ReferenceEquals(attack.Attacker, hazoret));
        Assert.Equal(4, player.Speed);
        Assert.True(BlockLegality.CanBlock(hazoret, opposing, null));
        await game.RunTurnAsync(player, turn: 4);
        Assert.Contains(attackers, attack => ReferenceEquals(attack.Attacker, hazoret));
    }

    private static IPlayerAgent Bot(TestGame game, bool client) => client
        ? BotSeat.Create(game.Alice, "Default", 31, "heuristic") : new HeuristicBotAgent();

    private static async Task ActivateAndResolve(TestGame game, IPlayerAgent bot)
    {
        game.SetAgent(game.Alice, bot);
        var activation = Assert.IsType<PriorityAction.ActivateAbility>(
            await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        Assert.True(await game.ActAsync(game.Alice, activation));
        game.SetAgent(game.Alice, game.Script(game.Alice));
        await game.ResolveAsync();
    }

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
