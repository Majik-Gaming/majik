using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class TapGroupBotInAGameTests
{
    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    public async Task BotsUseAWholeGroupWhenItChangesCombat(bool clientBot, bool ownCombat, bool before)
    {
        using var game = new TestGame();
        var attackers = new List<Permanent>();
        var active = ownCombat ? game.Alice : game.Bob;
        for (var i = 0; i < 4; i++)
        {
            var bear = (Permanent)game.Place(game.Bob, ownCombat ? "Giant Spider" : "Grizzly Bears");
            bear.ClearSummoningSickness();
            attackers.Add(bear);
        }
        if (ownCombat)
        {
            var flyer = (Permanent)game.Place(game.Alice, "Wind Drake");
            flyer.ClearSummoningSickness();
        }

        var spell = game.Place(game.Alice, "Deluge", ZoneType.Hand);
        game.SetTurn(active, before ? StepStateType.BeginningOfCombat : StepStateType.End);
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Island");
        game.SetAgent(game.Alice, Bot(game, clientBot));
        await game.ResolveAsync();

        Assert.Equal(before ? ZoneType.Graveyard : ZoneType.Hand, spell.Zone);
        Assert.All(attackers, bear => Assert.Equal(before, bear.IsTapped));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BotsCanCounterASpellAndTapTheAttackersInTheSameCast(bool clientBot)
    {
        using var game = new TestGame();
        var bears = Enumerable.Range(0, 6).Select(_ => (Permanent)game.Place(game.Bob, "Grizzly Bears")).ToArray();
        foreach (var bear in bears) bear.ClearSummoningSickness();
        var command = game.Place(game.Alice, "Cryptic Command", ZoneType.Hand);
        var threat = game.Place(game.Bob, "Inspiration", ZoneType.Hand);
        game.Place(game.Alice, "Island", ZoneType.Library);
        game.SetTurn(game.Bob, StepStateType.BeginningOfCombat);
        game.AddMana(game.Bob, "3U");
        Assert.True(await game.CastAsync(game.Bob, threat, game.Bob));
        for (var i = 0; i < 4; i++) game.Place(game.Alice, "Island");
        game.SetAgent(game.Alice, Bot(game, clientBot));
        var countered = game.Record<SpellCounteredEvent>();
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, command.Zone);
        Assert.Single(countered);
        Assert.All(bears, bear => Assert.True(bear.IsTapped));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BotsTapOnlyTheActiveOpponentsAttackersWithTheTargetedAbility(bool clientBot)
    {
        using var game = new TestGame(carol: new(), dave: new());
        game.Place(game.Alice, "Dawnglare Invoker");
        var inactive = (Permanent)game.Place(game.Bob, "Hill Giant");
        var attacking = (Permanent)game.Place(game.Carol, "Grizzly Bears");
        inactive.ClearSummoningSickness();
        attacking.ClearSummoningSickness();
        game.SetTurn(game.Carol, StepStateType.BeginningOfCombat);
        game.AddMana(game.Alice, "8");
        game.SetAgent(game.Alice, Bot(game, clientBot));
        await game.ResolveAsync();

        Assert.True(attacking.IsTapped);
        Assert.False(inactive.IsTapped);
    }

    [Theory]
    [InlineData(false, StepStateType.PreCombatMain, false)]
    [InlineData(true, StepStateType.PreCombatMain, false)]
    [InlineData(false, StepStateType.BeginningOfCombat, true)]
    [InlineData(true, StepStateType.BeginningOfCombat, true)]
    public async Task BotsHoldATapBesideAnUntapForCombatToo(bool clientBot, StepStateType step, bool cast)
    {
        using var game = new TestGame();
        var attackers = Enumerable.Range(0, 3).Select(_ => (Permanent)game.Place(game.Bob, "Grizzly Bears")).ToArray();
        foreach (var attacker in attackers) attacker.ClearSummoningSickness();
        var own = (Permanent)game.Place(game.Alice, "Hill Giant");
        own.Tap();
        var spell = game.Place(game.Alice, "Thoughtweft Gambit", ZoneType.Hand);
        // In its own main phase it has no creature that could attack past the tapped ones.
        game.SetTurn(cast ? game.Bob : game.Alice, step);
        for (var i = 0; i < 6; i++) game.Place(game.Alice, "Island");
        game.SetAgent(game.Alice, Bot(game, clientBot));
        await game.ResolveAsync();

        Assert.Equal(cast ? ZoneType.Graveyard : ZoneType.Hand, spell.Zone);
        Assert.All(attackers, attacker => Assert.Equal(cast, attacker.IsTapped));
        Assert.Equal(!cast, own.IsTapped);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BotsAimAReturnModeAtAnOpponentsLandBeforeTheirOwn(bool clientBot)
    {
        using var game = new TestGame();
        var own = Enumerable.Range(0, 4).Select(_ => game.Place(game.Alice, "Island")).ToArray();
        var land = game.Place(game.Bob, "Forest");
        game.Place(game.Alice, "Plains", ZoneType.Library);
        var command = game.Place(game.Alice, "Cryptic Command", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.SetAgent(game.Alice, Bot(game, clientBot));
        Assert.True(await game.CastAsync(game.Alice, command));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Hand, land.Zone);
        Assert.All(own, island => Assert.Equal(ZoneType.Battlefield, island.Zone));
    }

    private static IPlayerAgent Bot(TestGame game, bool clientBot) => clientBot
        ? new BotPlayerAgent(game.Alice, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 1))
        : new HeuristicBotAgent();
}
