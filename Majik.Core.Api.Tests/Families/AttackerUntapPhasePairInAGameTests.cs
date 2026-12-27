using Majik.Bot;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Combat;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class AttackerUntapPhasePairInAGameTests
{
    private const string Assault = "Relentless Assault";
    private const string Family = "line." + InstructionSpellFamily.FamilyName;
    private const string Partition = AttackerUntapPhasePairSpellGame.Partition;
    private const StepStateType Combat = StepStateType.BeginningOfCombat;
    private const StepStateType Main = StepStateType.PostCombatMain;

    [ReleaseCardTheory]
    [SecondEffectCase]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Relentless Assault", 2)]
    [InlineData("Relentless Assault", 4)]
    [InlineData("Own the Day", 2)]
    [InlineData("Own the Day", 4)]
    public Task DeclaredAttackersUntapBeforeTheAdditionalCombat(string name, int seats) => Play(name, seats);

    [Fact, ProvesFamily(Family, Scenario.Baseline, Partition = Partition)]
    public Task TheReadingAddsAnExtraAttack() => ProofRunner.For(new InstructionSpellProof()).Baseline(
        new LineReading(InstructionSpellFamily.FamilyName, $"{Partition};{AttackerUntapPhasePairSpellGame.Words}"));

    [Fact, ProvesFamily(Family, Scenario.ControlChange, Partition = Partition)]
    public Task UntapsAnAttackerNowControlledByAnOpponent() => Play(Assault, 2, Variant.ControlChange);

    [Fact, ProvesFamily(Family, Scenario.ThreeSeats, Partition = Partition)]
    public Task UntapsAnAttackerNowControlledByTheThirdSeat() => Play(Assault, 3, Variant.ThreeSeats);

    [Fact, ProvesFamily(Family, Scenario.Copy, Partition = Partition)]
    public Task CopyAndOriginalInsertTheirOwnPairs() => Play(Assault, 4, Variant.Copy);

    [Fact, ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Partition)]
    public Task CounteredSpellDoesNotUntapOrBookThePair() => Play(Assault, 2, Variant.SourceLeaves);

    [Fact, ProvesFamily(Family, Scenario.Replacement, Partition = Partition)]
    public Task ExilingTheResolvedSpellKeepsTheBookedPair() => Play(Assault, 2, Variant.Replaced);

    [Fact]
    public async Task APrecombatCastMakesTheInsertedMainSecondAndKeepsTheTurnRunning()
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 3);
        var alice = game.Alice;
        var spell = game.Place(alice, Assault, ZoneType.Hand);
        var discounted = game.Place(alice, "Own the Day", ZoneType.Hand);
        var growth = game.Place(alice, "Giant Growth", ZoneType.Hand);
        var land = game.Place(alice, "Mountain", ZoneType.Hand);
        var giant = (Permanent)game.Place(alice, "Hill Giant");
        var saga = (Permanent)game.Place(alice, "The Birth of Meletis");
        var kona = (Permanent)game.Place(alice, "Kona, Rescue Beastie");
        var loner = (Permanent)game.Place(alice, "Cynical Loner");
        var warboss = (Permanent)game.Place(alice, "Legion Warboss");
        for (var i = 0; i < 4; i++) game.Place(alice, "Mountain");
        game.Place(alice, "Forest");
        var script = game.Script(alice);
        var actions = new Queue<Func<PriorityAction>>(
        [
            () => new PriorityAction.PlayLand(land, HoldPriority: true),
            () =>
            {
                game.AddMana(alice, "G");
                script.QueueTargets([giant]);
                return new PriorityAction.CastSpell(growth, []);
            },
            () =>
            {
                kona.Tap();
                loner.Tap();
                game.AddMana(alice, "2RR");
                return new PriorityAction.CastSpell(spell, []);
            },
        ]);
        QueuePrecombatAction();
        script.QueueYesNo(false);
        script.QueueYesNo(false);
        script.QueueAttackers(AttackWithTheGoblins);
        script.QueueAttackers(AttackWithTheGoblins);

        CombatPlan AttackWithTheGoblins(IReadOnlyList<Permanent> eligible) =>
            new([.. eligible.Where(creature => creature.IsToken).Select(creature => new AttackerDeclaration(creature, game.Bob))]);

        // Let the Saga chapter and the pump resolve before taking the next main-phase action.
        void QueuePrecombatAction() => script.QueuePriorityAt(StepStateType.PreCombatMain, context =>
        {
            if (!context.Stack.IsEmpty)
            {
                QueuePrecombatAction();
                return PriorityAction.Pass;
            }
            var action = actions.Dequeue()();
            if (actions.Count > 0) QueuePrecombatAction();
            return action;
        });
        var sawAnotherCombat = new List<bool>();
        var waitForDiscount = new List<bool>();
        var landDrops = new List<int>();
        var powerInCombat = new List<int>();
        var survival = new List<int>();
        var phases = new List<StepStateType>();
        var startOfCombatTriggers = 0;
        game.Services.EventBus.Subscribe<StepStartedEvent>(e =>
        {
            if (e.StepType is Combat or Main) phases.Add(e.StepType);
            if (e.StepType == Combat) powerInCombat.Add(giant.GetEffectivePower());
            if (e.StepType == Main)
                game.Script(alice).QueuePriorityAt(Main, context =>
                {
                    sawAnotherCombat.Add(context.CombatStillAhead);
                    waitForDiscount.Add(CastJudge.WaitsForAttackedOpponentDiscount(context, discounted, null));
                    landDrops.Add(game.Services.LandDrops.DropsUsedThisTurn(alice));
                    return PriorityAction.Pass;
                });
        });
        game.Services.EventBus.Subscribe<TriggeredAbilityTriggeredEvent>(e =>
        {
            if (ReferenceEquals(e.Ability.Source, kona) || ReferenceEquals(e.Ability.Source, loner))
                survival.Add(phases.Count);
            if (ReferenceEquals(e.Ability.Source, warboss) && e.TriggeringEvent is StepStartedEvent { StepType: Combat })
                startOfCombatTriggers++;
        });

        await game.RunTurnAsync(alice);

        Assert.Equal(ZoneType.Graveyard, spell.Zone);
        Assert.Equal([Combat, Main, Combat, Main], phases);
        Assert.Equal([true, false], sawAnotherCombat);
        Assert.Equal([true, false], waitForDiscount);
        Assert.Equal([1, 1], landDrops);
        Assert.Equal([6, 6], powerInCombat);
        Assert.Equal(3, giant.GetEffectivePower());
        Assert.Equal([2, 2], survival);
        Assert.Equal(2, startOfCombatTriggers);
        Assert.Equal(1, saga.Counters.Count(CounterType.Lore));
    }

    [Fact]
    public async Task ResolvingTheInstructionOutsideMainOnlyUntaps()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var alice = game.Alice;
        var spell = InstantInHand(game, alice);
        var attacker = (Permanent)game.Place(alice, "Hill Giant");
        game.Place(alice, "Mountain");
        game.Script(alice).QueueAttackers(new CombatPlan([new(attacker, game.Bob)]));
        game.Script(alice).QueuePriorityAt(StepStateType.EndOfCombat, _ => new PriorityAction.CastSpell(spell, []));
        var steps = game.Record<StepStartedEvent>();

        await game.RunTurnAsync(alice);

        Assert.Equal(ZoneType.Graveyard, spell.Zone);
        Assert.False(attacker.IsTapped);
        Assert.Single(steps, e => e.StepType == Combat);
        Assert.Single(steps, e => e.StepType == Main);
    }

    [Fact]
    public async Task CastInAnotherPlayersMainThePairIsAddedToThatTurn()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var alice = game.Alice;
        var spell = InstantInHand(game, game.Bob);
        var attacker = (Permanent)game.Place(alice, "Hill Giant");
        game.Place(game.Bob, "Mountain");
        for (var i = 0; i < 2; i++) game.Script(alice).QueueAttackers(new CombatPlan([new(attacker, game.Bob)]));
        game.Script(game.Bob).QueuePriorityAt(Main, _ => new PriorityAction.CastSpell(spell, []));
        var steps = game.Record<StepStartedEvent>();

        await game.RunTurnAsync(alice);

        Assert.Equal([Combat, Main, Combat, Main], steps.Where(e => e.StepType is Combat or Main).Select(e => e.StepType));
        Assert.All(steps, e => Assert.Equal(alice, e.Player));
        Assert.Equal(14, game.Bob.LifeTotal);
    }

    // The instruction at instant speed, for the moments no printed sorcery reaches alone.
    private static ICard InstantInHand(TestGame game, Player player)
    {
        var family = new InstructionSpellFamily();
        var reading = new LineReading(family.Name, $"{Partition};{AttackerUntapPhasePairSpellGame.Words}");
        var fixture = CardDefinition.Instant("Phase-pair timing fixture", "{R}")
            .Spell(static _ => { }, family.DefineSpell(reading)!.Effect).Build();
        return game.Place(player, DefinitionBuild.Build(fixture, player), ZoneType.Hand);
    }

    internal static async Task Play(string name, int seats, Variant variant = Variant.Plain)
    {
        var deck = new TestSeat(Deck: ["Forest", "Forest", "Forest", "Forest"]);
        using var game = new TestGame(deck, deck, seats >= 3 ? deck : null, dave: seats >= 4 ? deck : null,
            playersGame: true);
        Table.Count();
        var alice = game.Alice;
        var countered = variant == Variant.SourceLeaves;
        var copied = variant == Variant.Copy;
        var replaced = variant == Variant.Replaced;
        if (replaced) await ScenarioKit.PutReplacement(game, game.Bob, ScenarioKit.GraveyardReplacement);
        var spell = game.Place(alice, name, ZoneType.Hand);
        var declared = (Permanent)game.Place(alice, "Hill Giant");
        var stolen = (Permanent)game.Place(alice, "Grizzly Bears");
        var blinked = (Permanent)game.Place(alice, "Memnite");
        var idle = (Permanent)game.Place(game.Bob, "Llanowar Elves");
        game.Script(alice).QueueAttackers(new CombatPlan([new(declared, game.Bob), new(stolen, game.Bob), new(blinked, game.Bob)]));
        if (!countered) game.Script(alice).QueueAttackers(new CombatPlan([new(declared, game.Bob)]));
        Permanent? enteredAttacking = null;
        game.Script(alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            enteredAttacking = (Permanent)game.Enter(alice, "Memnite");
            enteredAttacking.Tap();
            game.Game.Combat!.PutAttacking(enteredAttacking, AttackTarget.Player(game.Bob));
            return PriorityAction.Pass;
        });
        game.Script(alice).QueuePriorityAt(Main, _ =>
        {
            idle.Tap();
            game.Services.Effects.Register(ControlEffects.Gain(stolen, game.Players[^1]));
            game.Leave(blinked, ZoneType.Exile);
            game.Enter(alice, blinked);
            blinked.Tap();
            game.AddMana(alice, SpellLines.Mana(spell.ManaCost));
            return new PriorityAction.CastSpell(spell, []);
        });
        if (copied)
        {
            var copier = game.Place(game.Bob, "Twincast", ZoneType.Hand);
            game.Script(game.Bob).QueuePriorityAt(Main, _ =>
            {
                game.AddMana(game.Bob, "UU");
                game.Script(game.Bob).QueueTargets([game.Services.Stack.Top!]);
                return new PriorityAction.CastSpell(copier, []);
            });
        }
        if (countered)
        {
            var counter = game.Place(game.Bob, "Counterspell", ZoneType.Hand);
            game.Script(game.Bob).QueuePriorityAt(Main, _ =>
            {
                game.AddMana(game.Bob, "UU");
                game.Script(game.Bob).QueueTargets([game.Services.Stack.Top!]);
                return new PriorityAction.CastSpell(counter, []);
            });
        }

        var phases = new List<StepStateType>();
        var combatGrants = new List<long>();
        var untapped = 0;
        var schedule = game.Services.Registries.AdditionalCombats;
        game.Services.EventBus.Subscribe<PermanentUntappedEvent>(e =>
        {
            if (phases.Count != 2 || e.Permanent != declared && e.Permanent != stolen) return;
            untapped++;
            Assert.False(declared.IsTapped);
            Assert.False(stolen.IsTapped);
            Assert.Equal(0, schedule.Pending);
        });
        game.Services.EventBus.Subscribe<StepStartedEvent>(e =>
        {
            if (e.StepType is Combat or Main) phases.Add(e.StepType);
            if (e.StepType == Combat && schedule.ActiveCombatGrantId is { } grant) combatGrants.Add(grant);
            if (phases.Count == 3 && e.StepType == Combat)
            {
                Assert.False(declared.IsTapped);
                Assert.False(stolen.IsTapped);
                Assert.True(blinked.IsTapped);
                Assert.True(enteredAttacking!.IsTapped);
                Assert.True(idle.IsTapped);
            }
        });

        await game.RunTurnAsync(alice);

        Assert.Equal(replaced ? ZoneType.Exile : ZoneType.Graveyard, spell.Zone);
        Assert.Equal(countered ? [Combat, Main] : copied ? [Combat, Main, Combat, Main, Combat, Main] : [Combat, Main, Combat, Main], phases);
        Assert.Equal(countered ? [] : copied ? [2L, 1L] : [1L], combatGrants);
        Assert.Equal(countered ? 0 : 2, untapped);
        Assert.Equal(countered ? 13 : 10, game.Bob.LifeTotal);
        if (countered) Assert.True(declared.IsTapped);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task BothBotsWaitUntilAnEarlierAttackCanBeRepeated(bool client, bool attacker)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var alice = game.Alice;
        var spell = game.Place(alice, "Own the Day", ZoneType.Hand);
        if (attacker) game.Place(alice, "Hill Giant");
        for (var i = 0; i < 6; i++) game.Place(alice, "Mountain");
        game.SetAgent(alice, client
            ? new BotPlayerAgent(alice, new BotConfig("Burn", PrioritySearchEnabled: false))
            : new HeuristicBotAgent());

        var steps = game.Record<StepStartedEvent>();
        await game.RunTurnAsync(alice);

        Assert.Equal(attacker ? 2 : 1, steps.Count(e => e.StepType == Combat));
        Assert.Equal(attacker ? 14 : 20, game.Bob.LifeTotal);
        Assert.Equal(attacker ? ZoneType.Graveyard : ZoneType.Hand, spell.Zone);
    }
}
