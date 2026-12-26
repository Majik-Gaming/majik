using Majik.Bot;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class GroupAttackRequirementInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheMostRequirementsWinEvenWithGoadAndAChosenPlayer(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var attacker = Put(game, game.Alice, "Crazed Goblin");
        Put(game, game.Bob, "Angler Turtle");
        Put(game, game.Bob, "Angler Turtle");
        Assert.Equal(3, Request(game, game.Alice).RequirementsToObey);
        Assert.True(game.Game.Goad(game.Bob, attacker));
        var preferred = game.Players[^1];
        var effects = game.Services.Effects;
        using var scope = game.Game.EnterScope();
        effects.Register(RuleEffects.MustAttackPlayerThisCombat(attacker, preferred));
        var request = Request(game, game.Alice);
        var greatest = seats == 2 ? 5 : 6;
        Assert.Equal(greatest, request.RequirementsToObey);
        Assert.Equal(greatest, request.RequirementsObeyed(attacker, preferred));
        Assert.Equal(seats == 2 ? 5 : 4, request.RequirementsObeyed(attacker, game.Bob));

        foreach (var defender in game.Players.Skip(1))
        {
            var plan = new CombatPlan([new(attacker, defender)]);
            Assert.Equal(defender == preferred, request.Check(plan) is null);
            Assert.Same(preferred, Assert.Single(request.Repair(plan).Attackers).DefendingPlayerOrPlaneswalker);
        }
        var attacks = game.Record<CreatureAttacksEvent>();
        game.Script(game.Alice).QueueAttackers(request.Repair(CombatPlan.None));
        await game.PlayOnAsync(game.Alice, 2, 2);
        Assert.Same(attacker, Assert.Single(attacks).Attacker);
        Assert.Equal(19, preferred.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ARequiredCreatureThatCannotAttackAloneCanStayHomeButAFreshCreatureWithHasteCanAccompanyIt(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        Put(game, game.Bob, "Angler Turtle");
        var flunkies = Put(game, game.Alice, "Mogg Flunkies");
        var wall = Put(game, game.Alice, "Wall of Stone");
        var tapped = Put(game, game.Alice, "Grizzly Bears");
        tapped.Tap();
        var stopped = Put(game, game.Alice, "Hill Giant");
        game.Services.Effects.Register(RuleEffects.Cant(CombatRestriction.CannotAttack, stopped));
        var sick = (Permanent)await game.EnterAsync(game.Alice, "Memnite");
        Assert.True(sick.HasSummoningSickness);
        var request = Request(game, game.Alice);
        Assert.Equal([flunkies], request.Eligible);
        Assert.Equal(0, request.RequirementsToObey);
        Assert.Null(request.Check(CombatPlan.None));
        Assert.NotNull(request.Check(new CombatPlan([new(flunkies, game.Bob)])));

        var haste = (Permanent)await game.EnterAsync(game.Alice, "Raging Goblin");
        Assert.True(haste.HasSummoningSickness);
        game.Script(game.Alice).QueueAttackers(_ =>
        {
            var now = Request(game, game.Alice);
            Assert.Equal(2, now.RequirementsToObey);
            Assert.Equal([flunkies, haste], now.Eligible);
            return now.Repair(CombatPlan.None);
        });

        var attacks = game.Record<CreatureAttacksEvent>();
        await game.PlayOnAsync(game.Alice, 1, 1);
        Assert.Equal([flunkies, haste], attacks.Select(e => e.Attacker));
        Assert.DoesNotContain(attacks, e => e.Attacker == wall || e.Attacker == stopped);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task PaymentsAreOptionalAndTheRequirementIsReadAgainInAnExtraCombat(int seats)
    {
        var table = Table(seats, new(Battlefield: ["Serra Angel", "Plains", "Plains"]),
            new(Battlefield: ["Angler Turtle", "Ghostly Prison"]));
        using var game = table.Facade;
        var angel = table.In(table.Alice, ZoneType.Battlefield, "Serra Angel").InstanceId;
        var combats = 0;
        game.Game.Services.Registries.AdditionalCombats.EnqueueAdditional();
        await Play(table, 1, async prompt =>
        {
            if (prompt.AttackOptions is null) return false;
            var option = Assert.Single(prompt.AttackOptions);
            Assert.Equal(angel, option.AttackerId);
            Assert.Equal(Enumerable.Repeat(1, option.DefenderIds.Count), option.RequirementsByDefender!);
            Assert.Equal(seats == 2 ? 0 : 1, prompt.RequirementsToObey);
            Assert.Equal(seats != 2, option.MustAttack);
            ++combats;
            if (seats == 2)
                await Submit(table, prompt, new DeclareAttackersCommand([]));
            else
                await Submit(table, prompt, new DeclareAttackersCommand([new(angel, game.Seats[^1].Id)]));
            return true;
        });
        Assert.Equal(2, combats);
        Assert.Equal(20, table.Bob.LifeTotal);
        if (seats == 4) Assert.Equal(12, game.Seats[^1].LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AGroupOfTwentyCanBeDeclaredByTheBotOnAFullBoard(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        for (var i = 0; i < 20; i++)
        {
            Put(game, game.Alice, "Grizzly Bears");
            Put(game, game.Bob, i == 0 ? "Angler Turtle" : "Hill Giant");
        }

        game.SetTurn(game.Alice, StepStateType.DeclareAttackers);
        var request = Request(game, game.Alice);
        var bot = BotSeat.Create(game.Alice, "Group attack", seed: 125);
        var plan = await bot.DeclareAttackersAsync(game.Context().Declaring(request), request.Eligible).WaitAsync(HangGuard.Bound);

        Assert.Equal(20, request.RequirementsToObey);
        Assert.Equal(20, plan.Attackers.Count);
        Assert.Null(request.Check(plan));
        Assert.Null(request.Check(request.Repair(CombatPlan.None)));

        var attacks = game.Record<CreatureAttacksEvent>();
        game.SetAgent(game.Alice, bot);
        await game.PlayOnAsync(game.Alice, 2, 2).WaitAsync(HangGuard.Bound);
        Assert.Equal(20, attacks.Count);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public async Task TwoSourcesFollowControlCopiesAndRemovalWithoutUndoingAnAttack(int seats, bool remove)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var attacker = Put(game, game.Alice, "Grizzly Bears");
        var source = Put(game, game.Bob, "Angler Turtle");
        var copy = Put(game, game.Bob, "Hill Giant");
        var effects = game.Services.Effects;
        CopyEffects.RegisterCopy(effects, copy, source);
        Assert.Equal(2, Request(game, game.Alice).RequirementsToObey);
        Assert.Equal(0, Request(game, game.Bob).RequirementsToObey);
        var stolenAttacker = ControlEffects.Gain(attacker, game.Bob);
        effects.Register(stolenAttacker);
        Assert.Equal(0, Request(game, game.Bob).RequirementsObeyed(attacker, game.Alice));
        effects.Unregister(stolenAttacker);
        attacker.ClearSummoningSickness();
        Assert.Equal(2, Request(game, game.Alice).RequirementsToObey);

        var transferred = ControlEffects.Gain(source, game.Alice);
        effects.Register(transferred);
        Assert.Equal(1, Request(game, game.Alice).RequirementsToObey);
        Assert.Equal(1, Request(game, game.Bob).RequirementsToObey);

        var fork = GameStateCloner.Clone(GameStateCloner.Clone(game.Players).Players);
        var child = (Permanent)fork.CardMap[attacker.InstanceId];
        var childCopy = (Permanent)fork.CardMap[copy.InstanceId];
        Assert.Equal(1, CombatDeclarationRules.RequirementsObeyed(child, fork.Players[1], null));
        childCopy.ActiveEffects!.Register(AbilityEffects.LoseAll(childCopy));
        Assert.Equal(0, CombatDeclarationRules.RequirementsObeyed(child, fork.Players[1], null));
        Assert.Equal(1, Request(game, game.Alice).RequirementsToObey);

        game.Script(game.Alice).QueuePriorityAt(StepStateType.BeginningOfCombat, _ =>
        {
            if (remove) game.Leave(copy, ZoneType.Exile);
            else effects.Register(AbilityEffects.LoseAll(copy));
            Assert.Equal(0, Request(game, game.Alice).RequirementsToObey);
            effects.Unregister(transferred);
            Assert.Equal(1, Request(game, game.Alice).RequirementsToObey);
            return PriorityAction.Pass;
        });
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(attacker, game.Bob)]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            if (remove) effects.Register(AbilityEffects.LoseAll(source));
            else game.Leave(source, ZoneType.Exile);
            Assert.Equal(0, Request(game, game.Alice).RequirementsObeyed(attacker, game.Bob));
            Assert.True(game.Game.Combat!.IsAttacking(attacker));
            return PriorityAction.Pass;
        });
        var attacks = game.Record<CreatureAttacksEvent>();
        await game.PlayOnAsync(game.Alice, 2, 2);
        Assert.Same(attacker, Assert.Single(attacks).Attacker);
        Assert.Equal(18, game.Bob.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AllDefenderKindsSatisfyTheRequirementAndReselectionDoesNotRejudgeIt(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var attacker = Put(game, game.Alice, "Grizzly Bears");
        Put(game, game.Bob, "Angler Turtle");
        var walker = Put(game, game.Bob, "Jace Beleren");
        game.Script(game.Alice).QueueChoice(_ => [game.Bob]);
        var siege = await game.EnterAsync(game.Alice, "Invasion of Gobakhan");
        var post = game.Place(game.Bob, "Misleading Signpost", ZoneType.Hand);
        game.SetTurn(game.Alice, turn: 5);
        game.AddMana(game.Bob, "2U");
        var request = Request(game, game.Alice);
        Assert.Equal(1, request.RequirementsToObey);
        foreach (var defender in new object[] { game.Bob, walker, siege })
        {
            Assert.Equal(1, request.RequirementsObeyed(attacker, defender));
            Assert.Null(request.Check(new CombatPlan([new(attacker, defender)])));
        }

        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(attacker, game.Bob)]));
        object alternate = seats == 2 ? walker : siege;
        game.Services.Effects.Register(RuleEffects.MustAttackPlayerThisCombat(attacker, game.Bob));
        Assert.Equal(2, request.RequirementsToObey);
        Assert.NotNull(request.Check(new CombatPlan([new(attacker, alternate)])));
        game.Script(game.Bob).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            game.AddMana(game.Bob, "2U");
            game.Script(game.Bob).QueueTargets([attacker]);
            game.Script(game.Bob).QueueChoice(choices =>
            {
                Assert.Contains(alternate, choices);
                return [alternate];
            });
            return new PriorityAction.CastSpell(post, []);
        });
        var attacks = game.Record<CreatureAttacksEvent>();
        var changes = game.Record<AttackTargetChangedEvent>();
        await game.PlayOnAsync(game.Alice, 5, 5);
        Assert.Same(attacker, Assert.Single(attacks).Attacker);
        Assert.Same(alternate, Assert.Single(changes).DefendingPlayerOrPlaneswalker);
        Assert.Equal(20, game.Bob.LifeTotal);
    }

    [Fact]
    public async Task AConcessionRebuildsTheOfferWithTheSurvivingSourcesAndDefenders()
    {
        using var floor = TestGame.AtLeastSeats(4);
        using var game = new TestGame();
        var attacker = Put(game, game.Alice, "Grizzly Bears");
        Put(game, game.Bob, "Angler Turtle");
        Put(game, game.Carol, "Angler Turtle");
        game.Script(game.Alice).QueueAttackers(eligible =>
        {
            Assert.Equal(2, Request(game, game.Alice).RequirementsToObey);
            _ = game.Game.ConcedeWhenNextChecked(game.Carol);
            return new CombatPlan([new(attacker, game.Carol)]);
        });
        game.Script(game.Alice).QueueAttackers(eligible =>
        {
            var request = Request(game, game.Alice);
            Assert.Equal(1, request.RequirementsToObey);
            Assert.DoesNotContain(game.Carol, request.Defenders);
            return request.Repair(CombatPlan.None);
        });
        var attacks = game.Record<CreatureAttacksEvent>();
        await game.PlayOnAsync(game.Alice, 2, 2);
        Assert.True(game.Carol.HasLost);
        var attack = Assert.Single(attacks);
        Assert.Same(attacker, attack.Attacker);
        Assert.NotSame(game.Carol, attack.DefendingPlayer);
    }

    [Fact]
    public void AFullGroupScoresTenSourcesAgainstEveryLegalDefender()
    {
        using var game = new TestGame(carol: new(), dave: new(), erin: new());
        for (var i = 0; i < 100; i++) Put(game, game.Alice, "Grizzly Bears");
        for (var i = 0; i < 10; i++) Put(game, game.Bob, "Angler Turtle");
        Put(game, game.Bob, "Jace Beleren");
        Put(game, game.Carol, "Chandra Nalaar");
        Put(game, game.Players[3], "Garruk Wildspeaker");
        var request = Request(game, game.Alice);
        var defenders = request.Defenders;
        Assert.Equal(7, defenders.Count);
        Assert.Equal(100, request.MustAttack.Count);
        Assert.Equal(1000, request.RequirementsToObey);
        foreach (var attacker in request.Eligible)
            Assert.Equal(Enumerable.Repeat(10, defenders.Count), request.RequirementsByDefender(attacker, defenders));
        Assert.Null(request.Check(request.Repair(CombatPlan.None)));
    }

    private static Permanent Put(TestGame game, Player player, string name)
    {
        var creature = (Permanent)game.Place(player, name);
        creature.ClearSummoningSickness();
        return creature;
    }

    private static AttackRequest Request(TestGame game, Player active) =>
        new(active, CombatDeclarationRules.EligibleAttackers(active, game.Players, game.Services.Effects),
            game.Players, game.Services.Effects, game.Services.AttackRestrictions);
}
