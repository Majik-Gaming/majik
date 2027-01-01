using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Combat.Declarations;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class DelayedCombatActionsInAGameTests
{
    private const string Family = "line." + Majik.Core.CardText.Families.TriggeredLineFamily.FamilyName;
    private const string Partition = Majik.Core.CardText.Families.DelayedCombatActionPartition.Name;
    private const string ActivationFamily = "line." + Majik.Core.CardText.Families.SimpleActivationFamily.FamilyName;
    private const string ActivationPartition = Majik.Core.CardText.Families.DelayedObjectActionRow.Partition;

    public static TheoryData<LineReading> Readings() => TriggeredPartitionGame.Readings(Partition);

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(Family, Scenario.Baseline, Partition = Partition)]
    public Task ThePrintedInstructionActsOnItsNamedObjects(LineReading reading) =>
        ProofRunner.For(new TriggeredLineProof()).Baseline(reading);

    [Fact]
    public async Task ThePrintedGamesRejectChangesToTheActionSubjectAndPowerThreshold()
    {
        var family = new TriggeredLineFamily();
        var proof = ProofRunner.For(new TriggeredLineProof());
        foreach (var card in new[] { "Arrogant Bloodlord", "Tangle Asp" })
        {
            var original = Assert.Single(family.LinesOf(card)).Reading;
            var mutations = proof.Mutations(original).Cast<LineReading>().ToArray();
            Assert.NotEmpty(mutations);
            foreach (var mutant in mutations)
                Assert.True(await proof.Kills(original, mutant), mutant.Parameters);
        }
        Assert.False(TriggerProductGame.Allowed("Whenever this creature becomes blocked by a creature",
            "destroy that Wall at end of combat"));
        Assert.False(TriggerProductGame.Allowed("When this creature blocks", "destroy the other creature at end of combat"));
    }

    [Fact]
    public async Task EveryDelayedCombatProductPlaysItsListedPairs()
    {
        var instruction = new DelayedObjectActionInstructionGame();
        var pairs = 0;
        foreach (var at in TriggerEventGame.All)
            foreach (var words in instruction.Words)
                foreach (var head in instruction.HeadsFor(at, words))
                {
                    Assert.True(TriggerProductGame.Allowed(head, words), $"{head}, {words}.");
                    using var game = Table.New(deck: ["Forest"], atLeast: 3);
                    await TriggerProductGame.Play(game, game.Alice, game.Alice, at, head, instruction, words);
                    pairs++;
                }
        Assert.True(pairs >= 4);
    }

    [Fact]
    public async Task EquipmentCanBePaidBeforeItsHostIsBoundForTheNextEndStep()
    {
        const string name = "Wings of Hubris";
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        var line = PrintedLines.Of(card).Single(line => line.Number == 2);
        var result = DefinitionGenerator.Generate(card);
        Assert.True(result.Card is not null, string.Join("; ", result.Refusals));
        using var game = Table.New(atLeast: 3);
        var equipment = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(result.Card!.Definition, game.Alice));
        var activation = Assert.Single(equipment.Abilities.OfType<ActivatedAbility>(),
            ability => ability.Definition is ActivatedAbilityDef { Effect: EffectDef.Instructions });
        await DelayedCombatActivationGame.Play(game, game.Alice, equipment, line.Text, activation);
    }

    [Theory]
    [InlineData(false, false, 2)]
    [InlineData(false, true, 4)]
    [InlineData(true, false, 3)]
    [ProvesFamily(ActivationFamily, Scenario.Baseline, Partition = ActivationPartition)]
    [ProvesFamily(ActivationFamily, Scenario.ThreeSeats, Partition = ActivationPartition)]
    public async Task AnActivationFollowsCombatAndKeepsTheOriginalTarget(bool late, bool blink, int seats)
    {
        const string name = "Silent Assassin";
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        var read = DefinitionGenerator.Generate(card);
        Assert.True(read.Card is not null, string.Join("; ", read.Refusals));
        using var game = Table.New(atLeast: seats);
        var source = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(read.Card!.Definition, game.Alice));
        await DelayedCombatActivationGame.Play(game, game.Alice, source,
            PrintedLines.Of(card).Single(line => line.Number == 1).Text,
            Assert.Single(source.Abilities.OfType<ActivatedAbility>()), late, blink);
    }

    [Fact]
    [ProvesFamily(ActivationFamily, Scenario.Copy, Partition = ActivationPartition)]
    [ProvesFamily(ActivationFamily, Scenario.ControlChange, Partition = ActivationPartition)]
    [ProvesFamily(ActivationFamily, Scenario.LastKnownInformation, Partition = ActivationPartition)]
    [ProvesFamily(ActivationFamily, Scenario.Replacement, Partition = ActivationPartition)]
    public async Task AStolenActivationSourceCanLeaveAndTheTargetsReplacementStillApplies()
    {
        const string name = "Silent Assassin";
        using var game = Table.New(atLeast: 4);
        var original = PlacePrinted(game, name);
        var copy = Assert.Single(TokenFactory.CreateCopies(original, game.Alice, zones: game.Services.Zones));
        copy.ChangeController(game.Bob);
        var line = PrintedLines.Of(EmbeddedCardRepository.Shared.GetByName(name)!).Single(line => line.Number == 1).Text;
        await DelayedCombatActivationGame.Play(game, game.Bob, copy, line,
            Assert.Single(copy.Abilities.OfType<ActivatedAbility>()), sourceLeaves: true, replaced: true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Partition)]
    [ProvesFamily(Family, Scenario.Copy, Partition = Partition)]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Partition)]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Partition)]
    public async Task AStolenCopySchedulesUnderItsControllerAndFollowsTheOriginalObjectInForks(bool blink)
    {
        using var game = Table.New(atLeast: 3);
        var third = game.Players[2];
        var wall = PlacePrinted(game, "Wall of Tears");
        var copy = Assert.Single(TokenFactory.CreateCopies(wall, game.Alice, zones: game.Services.Zones));
        copy.ChangeController(third);
        var target = TriggerEventGame.Creature(game, game.Bob);
        var originalRef = target.Ref;
        await DeclareBlock(game, target, copy);
        var trigger = Assert.IsAssignableFrom<TriggeredAbility>(game.Services.Stack.Top);
        Assert.Same(third, trigger.Controller);
        game.Leave(copy, ZoneType.Exile);
        await game.ResolveAsync();
        var delay = Assert.IsType<DelayedTriggeredAbility>(game.Services.Triggers.WaitingOrDelayed.Single());
        Assert.Same(third, delay.Controller);
        Assert.True(delay.About.Names(target));
        target.ChangeController(game.Alice);
        if (blink)
        {
            game.Leave(target, ZoneType.Exile);
            game.Enter(game.Bob, target);
            Assert.NotEqual(originalRef, target.Ref);
        }

        var expected = blink ? ZoneType.Battlefield : ZoneType.Hand;
        var parent = Fork(game.Game);
        SandboxGame child;
        using (parent.Driver.Open())
        {
            var waiting = Assert.IsType<DelayedTriggeredAbility>(parent.Game.Services.Triggers.WaitingOrDelayed.Single());
            Assert.Equal(delay.ReplayTriggerSlot, waiting.ReplayTriggerSlot);
            parent.Driver.BeginStep(StepStateType.EndOfCombat);
            parent.Game.Services.Triggers.PutPendingTriggersOnStack(parent.Game.Players.First(player => player.Id == game.Bob.Id));
            Assert.IsType<DelayedTriggeredAbility>(parent.Game.Services.Stack.Top);
            child = Fork(parent.Game);
        }
        foreach (var copyGame in new[] { parent, child })
        {
            var local = copyGame.State.CardMap[target.InstanceId];
            using var scope = copyGame.Driver.Open();
            await copyGame.Driver.PriorityRoundAsync();
            Assert.Equal(expected, local.Zone);
            Assert.Empty(copyGame.Game.Services.Triggers.WaitingOrDelayed);
        }
        Assert.True(target.IsPresentOnBattlefield);
        await game.BeginStepAsync(StepStateType.EndOfCombat);
        Assert.Equal(expected, target.Zone);
        if (!blink) Assert.Contains(target, game.Bob.Zones.Hand.CardsView);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Partition)]
    public async Task TheDelayedDestructionUsesTheTargetReplacementAtResolution()
    {
        using var game = Table.New(atLeast: 3);
        var asp = PlacePrinted(game, "Tangle Asp");
        var target = TriggerEventGame.Creature(game, game.Bob);
        await DeclareBlock(game, target, asp);
        await game.ResolveAsync();
        var moves = game.Record<CardMovedEvent>();
        var replacement = new LambdaReplacement<ZoneMoveIntent>(
            (intent, _) => intent.Card == target && intent.ToZone == ZoneType.Graveyard,
            (intent, _) => intent with { ToZone = ZoneType.Exile }, oneShot: true);
        game.Services.Replacements.Register(replacement);
        Assert.True(target.IsPresentOnBattlefield);
        await game.BeginStepAsync(StepStateType.EndOfCombat);
        Assert.Equal(ZoneType.Exile, target.Zone);
        Assert.Single(moves, move => move.Card == target && move.ToZone == ZoneType.Exile);
        Assert.DoesNotContain(replacement, game.Services.Replacements.Registered<ZoneMoveIntent>());
    }

    [Fact]
    public async Task APhasedOutAttackerKeepsItsIdentityAndTheReturnExpires()
    {
        using var game = Table.New(atLeast: 3);
        var wall = PlacePrinted(game, "Wall of Tears");
        var attacker = TriggerEventGame.Creature(game, game.Bob);
        var original = attacker.Ref;
        await DeclareBlock(game, attacker, wall);
        await game.ResolveAsync();

        await ScenarioKit.Cast(game, game.Bob, "Slip Out the Back", "U", attacker);
        await game.ResolveAsync();
        Assert.False(attacker.IsPresentOnBattlefield);
        Assert.Equal(original, attacker.Ref);
        await game.BeginStepAsync(StepStateType.EndOfCombat);
        Assert.Empty(game.Services.Triggers.WaitingOrDelayed);

        UntapPhasing.Apply(game.Bob, game.Players, null, game.Services.Effects);
        Assert.True(attacker.IsPresentOnBattlefield);
        await game.BeginStepAsync(StepStateType.EndOfCombat);
        Assert.True(attacker.IsPresentOnBattlefield);
        Assert.Equal(original, attacker.Ref);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CombatDamageAndCockatriceDestructionNeedSeparateShields(bool regenerateAgain)
    {
        using var game = Table.New(deck: ["Swamp", "Swamp"], atLeast: 3);
        var cockatrice = PlacePrinted(game, "Cockatrice");
        var skeletons = (Permanent)game.Place(game.Bob, "Drudge Skeletons");
        skeletons.ClearSummoningSickness();
        var regeneration = Assert.Single(skeletons.Abilities.OfType<ActivatedAbility>());
        var offense = game.Script(game.Bob);
        offense.QueueAttackers(new CombatPlan([new(skeletons, game.Alice)]));
        game.Script(game.Alice).QueueBlockers(new BlockPlan([new(cockatrice, skeletons)]));
        offense.QueuePriorityAt(StepStateType.DeclareBlockers, _ => Regenerate());
        var reachedDelay = false;
        offense.QueuePriorityAt(StepStateType.EndOfCombat, _ =>
        {
            reachedDelay = true;
            Assert.True(skeletons.IsPresentOnBattlefield);
            Assert.Equal(0, skeletons.RegenerationShieldCount);
            Assert.IsType<DelayedTriggeredAbility>(game.Services.Stack.Top);
            return regenerateAgain ? Regenerate() : PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Bob, turn: 3);

        Assert.True(reachedDelay);
        Assert.Equal(regenerateAgain ? ZoneType.Battlefield : ZoneType.Graveyard, skeletons.Zone);
        Assert.Equal(0, skeletons.RegenerationShieldCount);

        PriorityAction Regenerate()
        {
            game.AddMana(game.Bob, "B");
            return new PriorityAction.ActivateAbility(regeneration, []);
        }
    }

    [Fact]
    public async Task TheAffectedPlayerCanConcedeDuringTheDelayedReplacementChoice()
    {
        const string name = "Tangle Asp";
        var read = DefinitionGenerator.Generate(EmbeddedCardRepository.Shared.GetByName(name)!);
        Assert.True(read.Card is not null, string.Join("; ", read.Refusals));
        var table = LiveTable.CreateWithDefinitions(new Dictionary<string, CardDefinition>
        {
            [name] = read.Card!.Definition,
        }, [new(Battlefield: [name]), new(Battlefield: ["Horned Turtle"]), new()]);
        using var facade = table.Facade;
        var attacker = table.In(table.Alice, ZoneType.Battlefield, name);
        var blocker = (Permanent)table.In(table.Bob, ZoneType.Battlefield, "Horned Turtle");
        table.Attack.Add(attacker.InstanceId);
        table.Blocks.Add((blocker.InstanceId, attacker.InstanceId));
        var replacedMoves = new List<CardMovedEvent>();
        facade.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.Card == blocker && move.ToZone is ZoneType.Hand or ZoneType.Library) replacedMoves.Add(move);
        });
        foreach (var destination in new[] { ZoneType.Hand, ZoneType.Library })
            facade.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
                (intent, _) => intent.Card == blocker && intent.ToZone == ZoneType.Graveyard,
                (intent, _) => intent with { ToZone = destination },
                tag: $"Move to {destination}"));

        Task? concession = null;
        table.CancelPrompt = prompt =>
        {
            if (concession is not null || prompt.PlayerId != table.Bob.Id || prompt.ModeOptions?.Count != 2
                || facade.CurrentPhase != StepStateType.EndOfCombat)
                return false;
            Assert.Equal(ZoneType.Battlefield, blocker.Zone);
            concession = facade.ConcedeAsync(table.Bob.Id);
            return true;
        };
        await table.RunAsync(_ => null);
        Assert.NotNull(concession);
        await concession.WaitAsync(HangGuard.Bound);
        Assert.Empty(table.Problems);
        Assert.True(table.Bob.HasLost);
        Assert.True(blocker.HasLeftTheGame);
        Assert.Empty(replacedMoves);
        Assert.Equal(ZoneType.Battlefield, attacker.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CounteringEitherAbilityPreventsTheReturn(bool counterDelayed)
    {
        using var game = Table.New(deck: ["Island", "Island"], atLeast: 3);
        var wall = PlacePrinted(game, "Wall of Tears");
        var attacker = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        attacker.ClearSummoningSickness();
        var counter = game.Place(game.Bob, "Tale's End", ZoneType.Hand);
        var offensive = game.Script(game.Bob);
        offensive.QueueAttackers(new CombatPlan([new(attacker, game.Alice)]));
        game.Script(game.Alice).QueueBlockers(new BlockPlan([new(wall, attacker)]));
        var when = counterDelayed ? StepStateType.EndOfCombat : StepStateType.DeclareBlockers;
        offensive.QueuePriorityAt(when, _ =>
        {
            var firing = Assert.IsAssignableFrom<TriggeredAbility>(game.Services.Stack.Top);
            Assert.Equal(counterDelayed, firing is DelayedTriggeredAbility);
            game.AddMana(game.Bob, "1U");
            offensive.QueueTargets([firing]);
            return new PriorityAction.CastSpell(counter, [firing]);
        });

        await game.RunTurnAsync(game.Bob, turn: 3);

        Assert.Equal(ZoneType.Graveyard, counter.Zone);
        Assert.True(attacker.IsPresentOnBattlefield);
        Assert.Empty(game.Services.Triggers.WaitingOrDelayed);
    }

    [Fact]
    public async Task ADelayWaitsForTheExtraCombatWhenTheFirstCombatIsEndedEarly()
    {
        using var game = Table.New(deck: ["Plains", "Plains"], atLeast: 3);
        var wall = PlacePrinted(game, "Wall of Tears");
        var attacker = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        attacker.ClearSummoningSickness();
        var mandate = game.Place(game.Alice, "Merciful Mandate", ZoneType.Hand);
        game.Script(game.Bob).QueueAttackers(new CombatPlan([new(attacker, game.Alice)]));
        var defender = game.Script(game.Alice);
        defender.QueueBlockers(new BlockPlan([new(wall, attacker)]));
        defender.QueuePriorityAt(StepStateType.DeclareBlockers, _ => PriorityAction.Pass);
        defender.QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            Assert.Single(game.Services.Triggers.WaitingOrDelayed.OfType<DelayedTriggeredAbility>());
            game.AddMana(game.Alice, "CW");
            return new PriorityAction.CastSpell(mandate, []);
        });
        defender.QueueYesNo(true);
        using (game.Game.EnterScope()) AdditionalCombatRegistryProvider.Current.EnqueueAdditional();
        var steps = game.Record<StepStartedEvent>();
        var returned = game.Record<CardMovedEvent>();

        await game.RunTurnAsync(game.Bob, turn: 3);

        Assert.Equal(ZoneType.Exile, mandate.Zone);
        Assert.Equal(2, steps.Count(step => step.StepType == StepStateType.BeginningOfCombat));
        Assert.Single(steps, step => step.StepType == StepStateType.EndOfCombat);
        Assert.DoesNotContain(steps, step => step.StepType == StepStateType.CombatDamage);
        Assert.Single(returned, move => move.Card == attacker && move.ToZone == ZoneType.Hand);
        Assert.Equal(ZoneType.Hand, attacker.Zone);
    }

    private static SandboxGame Fork(Majik.Core.Game.Game game) => SandboxGame.From(game.Players, new GameRandom(13),
        _ => new ScriptedAgent { PlainAnswers = true }, game.Services.Stack, game.Services.TurnState, game.Services.Cards);

    private static Permanent PlacePrinted(TestGame game, string name)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var read = DefinitionGenerator.Generate(row);
        Assert.True(read.Card is not null, string.Join("; ", read.Refusals));
        return (Permanent)game.Place(game.Alice, DefinitionBuild.Build(read.Card!.Definition, game.Alice));
    }

    private static async Task DeclareBlock(TestGame game, Permanent attacker, Permanent blocker)
    {
        var active = attacker.Controller!;
        var defender = blocker.Controller!;
        await WatchedAttackCohortInAGameTests.Declare(game, active, (attacker, defender));
        var declared = new BlockPlan([new(blocker, attacker)]);
        var request = new BlockRequest(defender, [attacker], [blocker]);
        Assert.Null(request.Check(declared));
        using var scope = game.Game.EnterScope();
        BlockDeclaring.Commit([new BlockProposal(request) { Declared = declared, Checked = true }], game.Game.Combat!,
            game.Services.EventBus);
        await DefendingPlayerDamageInAGameTests.Announce(game, active);
    }

    [Theory]
    [InlineData("Wall of Tears", 2)]
    [InlineData("Wall of Tears", 3)]
    [InlineData("Wall of Tears", 4)]
    [InlineData("Aether Membrane", 3)]
    public async Task TheBlockedAttackerReturnsOnlyWhenTheDelayedAbilityResolves(string name, int seats)
    {
        var read = DefinitionGenerator.Generate(EmbeddedCardRepository.Shared.GetByName(name)!);
        Assert.True(read.Card is not null, string.Join("; ", read.Refusals));
        var table = LiveTable.CreateWithDefinitions(new Dictionary<string, CardDefinition>
        {
            [name] = read.Card!.Definition,
        }, [new(Hand: ["Doom Blade"], Battlefield: ["Grizzly Bears", "Swamp", "Swamp"]),
            new(Battlefield: [name]), .. Enumerable.Repeat(new Seat(), seats - 2)]);
        using var facade = table.Facade;
        var attacker = table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears");
        var wall = table.In(table.Bob, ZoneType.Battlefield, name);
        var removal = table.In(table.Alice, ZoneType.Hand, "Doom Blade");
        table.Attack.Add(attacker.InstanceId);
        table.Blocks.Add((wall.InstanceId, attacker.InstanceId));
        table.PreferTargets.Add(wall.InstanceId);

        var blockTriggerSeen = false;
        var damageStepSeen = false;
        var delayedTriggerSeen = false;
        facade.EventBus.Subscribe<StepStartedEvent>(started =>
        {
            if (started.StepType != StepStateType.CombatDamage) return;
            damageStepSeen = true;
            Assert.Equal(ZoneType.Battlefield, attacker.Zone);
            Assert.Equal(ZoneType.Graveyard, wall.Zone);
        });

        await table.RunAsync(p =>
        {
            if (facade.CurrentPhase == StepStateType.EndOfCombat && table.StackCount == 1)
            {
                delayedTriggerSeen = true;
                Assert.Equal(ZoneType.Battlefield, attacker.Zone);
            }
            if (facade.CurrentPhase != StepStateType.DeclareBlockers || removal.Zone != ZoneType.Hand) return null;
            if (table.StackCount == 1)
            {
                blockTriggerSeen = true;
                return null;
            }
            return blockTriggerSeen ? LiveTable.Cast(removal) : null;
        });

        Assert.Empty(table.Problems);
        Assert.True(damageStepSeen);
        Assert.True(delayedTriggerSeen);
        Assert.Equal(ZoneType.Hand, attacker.Zone);
        Assert.Equal(20, table.Bob.LifeTotal);
    }
}
