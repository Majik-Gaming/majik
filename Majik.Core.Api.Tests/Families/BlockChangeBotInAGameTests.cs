using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Xunit;
using static Majik.Core.Api.Tests.Families.WatchedAttackCohortInAGameTests;

namespace Majik.Core.Api.Tests.Families;

public sealed class BlockChangeBotInAGameTests
{
    [Theory]
    [InlineData(2, false, 0, 1, false)]
    [InlineData(2, true, 0, 1, false)]
    [InlineData(4, false, 0, 1, false)]
    [InlineData(4, true, 0, 1, false)]
    [InlineData(2, false, 2, 2, true)]
    [InlineData(2, true, 2, 2, true)]
    [InlineData(4, false, 2, 2, true)]
    [InlineData(4, true, 2, 2, true)]
    public async Task TheBotCastsBattleStrainAndSpendsLifeOnlyToSurvive(int seats, bool shipped, int power, int life, bool blocks)
    {
        using var game = Seats(seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        var watcher = game.Place(you, "Battle Strain", ZoneType.Hand);
        var attacker = game.Place(foe, new Creature("Fixture attacker", "", power, 1));
        var blocker = game.Place(you, new Creature("Fixture blocker", "", 3, 4));
        game.SetTurn(you, StepStateType.PreCombatMain);
        game.AddMana(you, "RR");
        IPlayerAgent bot = shipped ? BotSeat.Create(you, "Midrange", seed: 7560, strategy: "heuristic") : new HeuristicBotAgent();
        game.SetAgent(you, bot);

        var cast = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(watcher, cast.Card);
        Assert.True(await game.ActAsync(you, cast));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, watcher.Zone);

        you.LifeTotal = life;
        await Declare(game, foe, (attacker, you));
        var plan = await bot.DeclareBlockersAsync(game.Context(you), [attacker], [blocker]);
        if (blocks) Assert.Same(blocker, Assert.Single(plan.Blockers).Blocker);
        else Assert.Empty(plan.Blockers);

        game.Game.Combat!.DeclareBlockers(plan.Blockers);
        await DefendingPlayerDamageInAGameTests.Announce(game, foe);
        await game.ResolveAsync();
        Assert.Equal(blocks ? life - 1 : life, you.LifeTotal);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task TheBotCastsRoyalTrooperThenBlocksWithItsPump(int seats, bool shipped)
    {
        using var game = Seats(seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        var trooper = (Permanent)game.Place(you, "Royal Trooper", ZoneType.Hand);
        var attacker = game.Place(foe, new Creature("Fixture attacker", "", 3, 3));
        game.SetTurn(you, StepStateType.PreCombatMain);
        for (var i = 0; i < 3; i++) game.Place(you, "Plains");
        IPlayerAgent bot = shipped ? BotSeat.Create(you, "Midrange", seed: 7562, strategy: "heuristic") : new HeuristicBotAgent();
        game.SetAgent(you, bot);

        var cast = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(trooper, cast.Card);
        Assert.True(await game.ActAsync(you, cast));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, trooper.Zone);

        await Declare(game, foe, (attacker, you));
        var plan = await bot.DeclareBlockersAsync(game.Context(you), [attacker], [trooper]);
        Assert.Equal(new BlockerDeclaration(trooper, attacker), Assert.Single(plan.Blockers));
        game.Game.Combat!.DeclareBlockers(plan.Blockers);
        await DefendingPlayerDamageInAGameTests.Announce(game, foe);
        await game.ResolveAsync();
        Assert.Equal((4, 4), (trooper.GetEffectivePower(), trooper.GetEffectiveToughness()));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task TheBotCastsSinisterPossessionOnAnOpposingBlocker(int seats, bool shipped)
    {
        using var game = Seats(seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        var aura = (Permanent)game.Place(you, "Sinister Possession", ZoneType.Hand);
        var attacker = Bear(game, you);
        var blocker = Bear(game, foe);
        game.SetTurn(you, StepStateType.PreCombatMain);
        game.Place(you, "Swamp");
        Assert.Equal(TargetPolarity.Harmful, TargetEffect.PermanentAuraPolarity(aura));
        IPlayerAgent bot = shipped ? BotSeat.Create(you, "Midrange", seed: 7561, strategy: "heuristic") : new HeuristicBotAgent();
        game.SetAgent(you, bot);

        var cast = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(aura, cast.Card);
        Assert.True(await game.ActAsync(you, cast));
        await game.ResolveAsync();
        Assert.Same(blocker, aura.Enchanted);

        game.SetAgent(you, game.Script(you));
        game.Script(you).QueueAttackers(new CombatPlan([new(attacker, foe)]));
        game.Script(foe).QueueBlockers(new BlockPlan([new(blocker, attacker)]));
        await game.RunTurnAsync(you);
        Assert.Equal(18, foe.LifeTotal);
        Assert.Equal(20, you.LifeTotal);
    }
}
