using Majik.Bot;
using Majik.Bot.Combat;
using Majik.Bot.Evaluation;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardData.SpellTemplates;
using Majik.Core.CardData.SpellTemplates.Templates.Damage;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.CardText.Families;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Payments;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Simulation;
using Majik.Core.Targeting;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[CatalogOwner(typeof(CombatDamageByToughnessFamily))]
[PlaysFamily(CombatDamageByToughnessFamily.FamilyName)]
public sealed class CombatDamageByToughnessInAGameTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static IPlaysLine LineGame => CardLineGame.OfCard(PrintedDamageRuleIsUsedWhilePresent);

    private static async Task PrintedDamageRuleIsUsedWhilePresent(string name)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var all = new CombatDamageByToughnessFamily().LinesOf(name).Single().Parameters == "all";
        foreach (var present in new[] { true, false })
        {
            using var game = Table.New(Variant.Plain, ScenarioKit.Library);
            var table = Table.Of(game);
            var source = table.Put(row.Name);
            var attacker = (Permanent)game.Place(table.You, "Ornithopter");
            var opposing = (Permanent)game.Place(table.Foe, "Ornithopter");
            if (!present) game.Leave(source, ZoneType.Graveyard);
            Assert.Equal(present && all ? 2 : 0, opposing.CombatDamagePower());
            game.Script(table.You).QueueAttackers(new CombatPlan([new(attacker, table.Foe)]));
            await game.RunTurnAsync(table.You);
            Assert.Equal(present ? 18 : 20, table.Foe.LifeTotal);
        }
    }

    [Theory]
    [InlineData("Assault Formation")]
    [InlineData("Belligerent Brontodon")]
    [InlineData("Doran, the Siege Tower")]
    [InlineData("Felothar the Steadfast")]
    [InlineData("High Alert")]
    [InlineData("Huatli, the Sun's Heart")]
    [InlineData("Rasaad yn Bashir")]
    public async Task EveryPrintingChangesCombatDamageForItsOwnCreatures(string name)
    {
        using var game = new TestGame(alice: new(Deck: ["Forest"]));
        game.Place(game.Alice, name);
        var attacker = (Permanent)game.Place(game.Alice, "Ornithopter");
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(attacker, game.Bob)]));

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(18, game.Bob.LifeTotal);
        Assert.Equal(0, attacker.GetEffectivePower());
    }

    [Theory]
    [InlineData("Belligerent Brontodon", 6, 2)]
    [InlineData("Doran, the Siege Tower", 5, 4)]
    public async Task PrintedRuleAppliesToTheSourceAndThePrintedGroup(string name, int damage, int opposingDamage)
    {
        using var game = new TestGame(alice: new(Deck: ["Forest"]), carol: new());
        var source = (Permanent)game.Place(game.Alice, name);
        var otherAttacker = (Permanent)game.Place(game.Alice, "Ornithopter");
        var blocker = (Permanent)game.Place(game.Carol, "Giant Spider");
        var attacked = name == "Belligerent Brontodon" ? game.Bob : game.Carol;
        var otherDefender = attacked == game.Bob ? game.Carol : game.Bob;
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(source, attacked), new(otherAttacker, otherDefender)]));
        Assert.Equal(2, blocker.GetEffectivePower());
        Assert.Equal(opposingDamage, blocker.CombatDamagePower());

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(20 - damage, attacked.LifeTotal);
        Assert.Equal(18, otherDefender.LifeTotal);
        Assert.Equal(name == "Belligerent Brontodon" ? 4 : 0, source.GetEffectivePower());
    }

    [Theory]
    [InlineData("Belligerent Brontodon", 2)]
    [InlineData("Doran, the Siege Tower", 4)]
    public async Task AnOpposingBlockerDealsDamageUsingOnlyTheApplicableRule(string name, int opposingDamage)
    {
        using var game = new TestGame(alice: new(Deck: ["Forest"]));
        game.Place(game.Alice, name);
        var attacker = (Permanent)game.Place(game.Alice, "Rumbling Baloth");
        var blocker = (Permanent)game.Place(game.Bob, "Giant Spider");
        var damaged = game.Record<CombatDamageDealtEvent>();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(attacker, game.Bob)]));
        game.Script(game.Bob).QueueBlockers(new BlockPlan([new(blocker, attacker)]));

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(opposingDamage, Assert.Single(damaged, e => e.SourceCard == blocker).Amount);
        Assert.Equal(4, Assert.Single(damaged, e => e.SourceCard == attacker).Amount);
    }

    [Theory]
    [InlineData("Belligerent Brontodon", false)]
    [InlineData("Doran, the Siege Tower", true)]
    public async Task StaticRuleFollowsCopiedTextAndTheControllersCurrentTeam(string name, bool all)
    {
        using var game = new TestGame(carol: new());
        var original = (Permanent)game.Place(game.Alice, name);
        var aliceCreature = (Permanent)game.Place(game.Alice, "Ornithopter");
        var bobCreature = (Permanent)game.Place(game.Bob, "Ornithopter");
        var carolCreature = (Permanent)game.Place(game.Carol, "Ornithopter");
        game.Script(game.Bob).QueueFromPile(original);
        var copy = (Permanent)await game.EnterAsync(game.Bob, "Clone");
        game.Services.Zones.MoveCard(original, ZoneType.Battlefield, ZoneType.Graveyard);
        Assert.Equal(all ? 2 : 0, aliceCreature.CombatDamagePower());
        Assert.Equal(2, bobCreature.CombatDamagePower());
        Assert.Equal(all ? 2 : 0, carolCreature.CombatDamagePower());

        game.Services.Effects.Register(ControlEffects.Gain(copy, game.Carol));
        Assert.Equal(all ? 2 : 0, bobCreature.CombatDamagePower());
        Assert.Equal(2, carolCreature.CombatDamagePower());
        var loss = AbilityEffects.LoseAll(copy);
        game.Services.Effects.Register(loss);
        Assert.Equal(0, carolCreature.CombatDamagePower());
        game.Services.Effects.Unregister(loss);
        Assert.Equal(2, carolCreature.CombatDamagePower());

        var fork = GameStateCloner.Clone(game.Players);
        var forkCreature = (Permanent)fork.CardMap[carolCreature.InstanceId];
        Assert.Equal(2, forkCreature.CombatDamagePower());
        var forkSource = (Permanent)fork.CardMap[copy.InstanceId];
        fork.Players[0].Game!.Services.Zones.MoveCard(forkSource, ZoneType.Battlefield, ZoneType.Graveyard);
        Assert.Equal(0, forkCreature.CombatDamagePower());
        Assert.Equal(2, carolCreature.CombatDamagePower());
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 2)]
    public async Task ThreeSeatsAssignToTheAttackedPlayerPlaneswalkerAndBattle(bool rule, int damage)
    {
        using var game = new TestGame(alice: new(Deck: ["Forest"]), carol: new());
        if (rule) game.Place(game.Alice, "Doran, the Siege Tower");
        var walker = (Permanent)game.Place(game.Bob, "Jace Beleren");
        game.Script(game.Carol).QueueChoice(_ => [game.Bob]);
        var battle = (Permanent)await game.EnterAsync(game.Carol, "Invasion of Gobakhan");
        var face = (Permanent)game.Place(game.Alice, "Ornithopter");
        var loyalty = (Permanent)game.Place(game.Alice, "Ornithopter");
        var defense = (Permanent)game.Place(game.Alice, "Ornithopter");
        var eventLog = game.Record<CombatDamageDealtEvent>();
        game.Script(game.Alice).QueueAttackers(new CombatPlan(
            [new(face, game.Carol), new(loyalty, walker), new(defense, battle)]));

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(20 - damage, game.Carol.LifeTotal);
        Assert.Equal(20, game.Bob.LifeTotal);
        Assert.Equal(3 - damage, walker.GetEffectiveLoyalty());
        Assert.Equal(3 - damage, battle.Counters.Count(CounterType.Defense));
        Assert.Equal(rule ? 3 : 0, eventLog.Count);
        Assert.All(eventLog, e => Assert.Equal(damage, e.Amount));
    }

    [Theory]
    [InlineData(true, 4, 1)]
    [InlineData(false, 1, 4)]
    public async Task EachStrikeReadsTheRuleAgain(bool startsWithDoran, int first, int second)
    {
        using var game = new TestGame(alice: new(Deck: ["Forest"]));
        var doran = (Permanent)game.Place(game.Alice, "Doran, the Siege Tower",
            startsWithDoran ? ZoneType.Battlefield : ZoneType.Hand);
        var striker = (Permanent)game.Place(game.Alice, "Giant Spider");
        game.Services.Effects.Register(AbilityEffects.Grant(striker, "Double strike"));
        game.Services.Effects.Register(PtEffects.BecomesPt(striker, 1, 4));
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(striker, game.Bob)]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            Assert.Equal(20 - first, game.Bob.LifeTotal);
            if (startsWithDoran)
                game.Services.Zones.MoveCard(doran, ZoneType.Battlefield, ZoneType.Graveyard);
            else
                game.Services.Zones.MoveCard(doran, ZoneType.Hand, ZoneType.Battlefield, game.Alice);
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(20 - first - second, game.Bob.LifeTotal);
        Assert.Equal(1, striker.GetEffectivePower());
    }

    [Theory]
    [InlineData(6, 0, 0, 0)]
    [InlineData(6, -2, 0, 0)]
    [InlineData(-2, 4, 0, 4)]
    [InlineData(5, 1, 0, 1)]
    [InlineData(1, 5, 3, 5)]
    public async Task SignedToughnessIsChosenBeforeTheNonpositiveCheck(int power, int toughness, int marked, int amount)
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Doran, the Siege Tower");
        var attacker = (Permanent)game.Place(game.Alice, "Ornithopter");
        game.Services.Effects.Register(PtEffects.BecomesPt(attacker, power, toughness));
        game.Services.Effects.Register(AbilityEffects.Grant(attacker, "Deathtouch"));
        attacker.MarkDamage(marked);

        var assigned = await CombatDamageAssignment.AssignAsync([new(attacker, game.Bob, [], false)], _ => true,
            (_, _) => throw new InvalidOperationException("An unblocked attacker needs no division."));

        Assert.Equal(power, attacker.GetEffectivePower());
        if (amount > 0) Assert.Equal(amount, Assert.Single(assigned).Amount);
        else Assert.Empty(assigned);
    }

    [Fact]
    public async Task FightingAndPowerFiltersStillSeePowerDuringCombat()
    {
        using var game = new TestGame(alice: new(Deck: ["Forest"]));
        game.Place(game.Alice, "Doran, the Siege Tower");
        var fighter = (Permanent)game.Place(game.Alice, "Giant Spider");
        var target = (Permanent)game.Place(game.Bob, "Rumbling Baloth");
        game.Services.Effects.Register(PtEffects.BecomesPt(fighter, 1, 5));
        var damage = game.Record<DamageDealtEvent>();

        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(fighter, game.Bob)]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            Fx.Fight(fighter, target);
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(game.Alice);

        Assert.Equal(1, Assert.Single(damage, e => e.SourceCard == fighter).Amount);
        Assert.Equal(15, game.Bob.LifeTotal);
        Assert.False(LiveDefinition.Matches(ObjectFilter.PowerAtLeast(2), new LiveScope(fighter, game.Alice, game.Services.Effects), fighter));
        Assert.Equal(5, fighter.CombatDamagePower());
    }

    [Fact]
    public async Task ACombatBiteReadsPowerAndTheAnimatedLandStillAssignsToughness()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Doran, the Siege Tower");
        var land = (Permanent)game.Place(game.Alice, "Forest");
        var victim = (Permanent)game.Place(game.Bob, "Rumbling Baloth");
        var biter = (Permanent)game.Place(game.Alice, "Giant Spider");
        game.Services.Effects.Register(PtEffects.BecomesPt(biter, 1, 5));
        var row = EmbeddedCardRepository.Shared.GetByName("Master's Rebuke")!;
        var bite = new AsymmetricFightTemplate().TryBind(SpellBindContext.For(row, game.Alice, target => target, game.Services))!;
        game.Services.Effects.Register(TypeEffects.AddType(land, CardType.Creature));
        game.Services.Effects.Register(PtEffects.AnimatedBasePt(land, 1, 5));
        game.SetTurn(game.Alice, StepStateType.DeclareBlockers);
        var damage = game.Record<DamageDealtEvent>();

        // Resolve the existing bite template in a real combat window without claiming cast support for its printing.
        game.PushSpell(game.Alice, new Instant("Bite fixture", "{0}"),
            bite.EffectFactory(new ChosenSpellParams(null, null, [[biter], [victim]], PaymentPlan.Empty)).ToArray());
        await game.ResolveAsync();

        Assert.Equal(1, Assert.Single(damage, e => e.SourceCard == biter).Amount);
        Assert.Equal(5, land.CombatDamagePower());
        game.Services.Effects.Register(PtEffects.SwitchPt(land));
        Assert.Equal(1, land.CombatDamagePower());
    }

    [Fact]
    public async Task ASharedBlockerGetsOneToughnessBudget()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Doran, the Siege Tower");
        var first = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var second = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var blocker = (Permanent)game.Place(game.Bob, "Ornithopter");
        game.Services.Effects.Register(PtEffects.BecomesPt(blocker, 0, 5));

        var assigned = await CombatDamageAssignment.AssignAsync(
            [new(first, game.Bob, [blocker], true), new(second, game.Bob, [blocker], true)], _ => true,
            defendingPlayerChooses: (choice, _) =>
            {
                Assert.Same(blocker, choice.Source);
                Assert.Equal(5, choice.Total);
                return Task.FromResult<IReadOnlyList<int>>([2, 3]);
            });

        var splits = assigned.Where(a => a.Source == blocker).ToArray();
        Assert.Equal(new[] { new AssignedCombatDamage(blocker, first, 2), new AssignedCombatDamage(blocker, second, 3) }, splits);
    }

    [Theory]
    [InlineData(false, 3, false, true, false)]
    [InlineData(true, 3, false, true, true)]
    [InlineData(false, 5, true, false, false)]
    [InlineData(true, 5, true, true, true)]
    public async Task TheHeuristicBlockerNeedsPositiveDamageForADeathtouchTrade(
        bool rule, int attackingBody, bool deathtouch, bool blocks, bool attackerDies)
    {
        using var game = new TestGame(alice: new(Deck: ["Forest"]));
        if (rule) ((Permanent)game.Place(game.Bob, "Belligerent Brontodon")).Tap();
        var attacker = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var blocker = (Permanent)game.Place(game.Bob, "Ornithopter");
        game.Services.Effects.Register(PtEffects.BecomesPt(attacker, attackingBody, attackingBody));
        game.Services.Effects.Register(PtEffects.BecomesPt(blocker, 0, 4));
        if (deathtouch) game.Services.Effects.Register(AbilityEffects.Grant(blocker, "Deathtouch"));
        game.SetAgent(game.Bob, new HeuristicBotAgent());
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(attacker, game.Bob)]));

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(blocks ? 20 : 20 - attackingBody, game.Bob.LifeTotal);
        Assert.Equal(attackerDies ? ZoneType.Graveyard : ZoneType.Battlefield, attacker.Zone);
    }

    [Fact]
    public async Task TheZeroPowerThreatReachesCombatSearchAndItsFork()
    {
        using var game = new TestGame(bob: new(Life: 5));
        var source = (Permanent)game.Place(game.Alice, "Belligerent Brontodon");
        source.Tap();
        var attacker = (Permanent)game.Place(game.Alice, "Crawling Chorus");
        var effects = game.Services.Effects;
        effects.Register(PtEffects.BecomesPt(attacker, 0, 5));
        effects.Register(AbilityEffects.Grant(attacker, "Double strike"));
        var competition = Enumerable.Range(0, 8).Select(_ =>
        {
            var other = (Permanent)game.Place(game.Alice, "Memnite");
            effects.Register(PtEffects.BecomesPt(other, 5, 1));
            return other;
        }).ToArray();

        Assert.Equal(10, OpponentThreat.AttackDamage(attacker));
        Assert.Equal(new OpponentThreat.Harm(5, 1), OpponentThreat.HarmOf(attacker, 5));
        Assert.Equal(new OpponentThreat.Harm(10, 2), OpponentThreat.HarmOf(attacker, 10));
        var plan = new CombatPolicy(ArchetypeWeights.Burn).PickAttackers(
            game.Context(), game.Alice, [.. competition, attacker]);
        Assert.Contains(plan.Attackers, declaration => declaration.Attacker == attacker);

        var copy = GameStateCloner.Clone(game.Players);
        var copiedAttacker = (Permanent)copy.CardMap[attacker.InstanceId];
        var alice = copy.Players[0];
        var bob = copy.Players[1];
        var copiedGame = alice.Game!;
        using var scope = copiedGame.EnterScope();
        var request = new AttackRequest(alice, [copiedAttacker], copy.Players, copy.Effects!,
            copiedGame.Services.AttackRestrictions);
        var context = new GameContext(alice, copy.Players, alice, 2, StepStateType.DeclareAttackers,
            copiedGame.Services.Stack).Declaring(request);
        var bot = new BotPlayerAgent(alice, new BotConfig("Default", Strategy: "mcts", RandomSeed: 6374, MaxMctsIterations: 4));

        var search = await bot.DeclareAttackersAsync(context, request.Eligible).WaitAsync(HangGuard.Bound);

        Assert.Null(request.Check(search));
        Assert.Equal(new AttackerDeclaration(copiedAttacker, bob), Assert.Single(search.Attackers));
    }

    [Fact]
    public void AResolvedRuleTracksOneObjectAndExpiresIndependentlyInTheFork()
    {
        using var game = new TestGame();
        var affected = (Permanent)game.Place(game.Alice, "Ornithopter");
        var other = (Permanent)game.Place(game.Alice, "Ornithopter");
        game.Services.Effects.Register(RuleEffects.AssignsByToughnessThisTurn(affected));
        game.Services.Effects.Register(ControlEffects.Gain(affected, game.Bob));
        Assert.Equal(2, affected.CombatDamagePower());
        Assert.Equal(0, other.CombatDamagePower());

        var fork = GameStateCloner.Clone(game.Players);
        var forkCreature = (Permanent)fork.CardMap[affected.InstanceId];
        Assert.Equal(2, forkCreature.CombatDamagePower());
        fork.Effects!.ExpireEndOfTurn();
        Assert.Equal(0, forkCreature.CombatDamagePower());
        Assert.Equal(2, affected.CombatDamagePower());

        game.Services.Zones.MoveCard(affected, ZoneType.Battlefield, ZoneType.Exile);
        game.Services.Zones.MoveCard(affected, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
        Assert.Equal(0, affected.CombatDamagePower());
    }
}
