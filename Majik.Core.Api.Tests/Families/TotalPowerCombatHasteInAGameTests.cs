using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class TotalPowerCombatHasteInAGameTests
{
    internal const string Surrak = "Surrak, the Hunt Caller";
    private const string Courser = "Centaur Courser";
    private const string Family = "line." + TriggeredLineFamily.FamilyName;
    private const string Partition = CombatTotalPowerHastePartition.Name;

    public static TheoryData<LineReading> Readings() => TriggeredPartitionGame.Readings(Partition);

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(Family, Scenario.Baseline, Partition = Partition)]
    public Task EveryReadingChecksThePrintedTotalPowerBoundary(LineReading reading) =>
        ProofRunner.For(new TriggeredLineProof()).Baseline(reading);

    private sealed class Game : TriggeredPartitionGame
    {
        internal override string Id => Partition;

        internal override Task Play(TestGame game, LineReading printed, TriggeredAbilityDef? frame) =>
            Baseline(game, ThresholdOf(TriggeredLineProof.Line(printed)), frame);

        internal override Task PlayCard(TestGame game, Table table, string card)
        {
            var reading = FamilyRegistry.LineFamily(TriggeredLineFamily.FamilyName).LinesOf(card)
                .Single(line => line.Reading.Parameters.StartsWith(Partition + ";", StringComparison.Ordinal)).Reading;
            return VerifyBoundary(game, table.You, table.Put(card), ThresholdOf(TriggeredLineProof.Line(reading)));
        }

        internal override IEnumerable<string> Mutations(string line)
        {
            var power = Regex.Match(line, @"\btotal power (\d+) or greater").Groups[1];
            var original = ThresholdOf(line);
            foreach (var changed in new[] { original - 1, original + 1 }.Where(value => value > 0))
                yield return line[..power.Index] + changed.ToString(CultureInfo.InvariantCulture)
                    + line[(power.Index + power.Length)..];
            yield return line.Replace("creatures you control have total power", "you control a creature with power", StringComparison.Ordinal);
            yield return line.Replace("target creature you control", "target creature", StringComparison.Ordinal);
            yield return line.Replace("target creature", "another target creature", StringComparison.Ordinal);
            yield return line.Replace("your turn", "each turn", StringComparison.Ordinal);
        }

        internal override IEnumerable<LineReading> MutateReadings(LineReading original)
        {
            foreach (var mutant in base.MutateReadings(original)) yield return mutant;
            var line = original.Parameters[(Partition.Length + 1)..];
            var withoutGate = Regex.Replace(line, @"^(?:Formidable \u2014 )?(.*?)\^ if [^^]+\^ ", "$1^ ");
            yield return original with { Parameters = TriggeredLineFamily.Step + ";" + withoutGate };
        }
    }

    internal static int ThresholdOf(string line) => int.Parse(Regex.Match(line, @"\btotal power (\d+) or greater\b").Groups[1].Value,
        CultureInfo.InvariantCulture);

    internal static Task Baseline(TestGame game, int minimum, TriggeredAbilityDef? ability)
    {
        var definition = CardDefinition.Creature("Formidable Fixture", "", Math.Min(5, minimum - 1), 4);
        if (ability is not null) definition.WithAbility(ability);
        var source = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(definition.Build(), game.Alice));
        return VerifyBoundary(game, game.Alice, source, minimum);
    }

    internal static async Task VerifyBoundary(TestGame game, Player controller, Permanent source, int minimum)
    {
        var foe = game.Players.First(player => player != controller);
        Body(game, foe, "Enemy witness", minimum);
        var target = Body(game, controller, "Haste recipient", minimum - source.GetEffectivePower() - 1);
        game.SetTurn(controller);

        var script = game.Script(controller);
        script.QueueTargets([target]);
        var atFirstCombat = false;
        script.QueuePriorityAt(StepStateType.BeginningOfCombat, context =>
        {
            atFirstCombat = true;
            context.Stack.Count.Should().Be(0, "the controller is one below the printed threshold");
            CountersService.Add(target, CounterType.PlusOnePlusOne);
            return PriorityAction.Pass;
        });
        await game.BeginStepAsync(StepStateType.BeginningOfCombat);
        atFirstCombat.Should().BeTrue();
        (source.GetEffectivePower() + target.GetEffectivePower()).Should().Be(minimum);
        CombatAbilities.HasHaste(target).Should().BeFalse("raising power after the step began cannot create the trigger");

        game.SetTurn(controller, turn: 2);
        await game.BeginStepAsync(StepStateType.BeginningOfCombat);
        CombatAbilities.HasHaste(target).Should().BeTrue();
        CombatAbilities.HasHaste(source).Should().BeFalse("only the chosen creature gained haste");
    }

    [Fact]
    public async Task TheActualCardGrantsItsChosenCreatureHasteAtEightTotalPower()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var source = (Permanent)game.Place(game.Alice, Surrak);
        await VerifyBoundary(game, game.Alice, source, 8);
    }

    [Fact]
    public async Task TheProofRejectsAChangedThresholdAnOmittedGateAndChangedTargets()
    {
        var family = new TriggeredLineFamily();
        var reading = family.LinesOf(Surrak).Single().Reading;
        var runner = ProofRunner.For(new TriggeredLineProof());
        var mutants = runner.Mutations(reading).Cast<LineReading>().ToArray();
        mutants.Should().OnlyHaveUniqueItems().And.NotContain(reading);
        foreach (var bound in new[] { 7, 9 })
        {
            var changed = mutants.Should().ContainSingle(mutant =>
                mutant.Parameters.Contains($"total power {bound} or greater", StringComparison.Ordinal)).Which;
            await runner.Baseline(changed);
        }
        var ungated = mutants.Should().ContainSingle(mutant => mutant.Parameters.StartsWith(TriggeredLineFamily.Step + ";", StringComparison.Ordinal)
            && !mutant.Parameters.Contains("^ if ", StringComparison.Ordinal)).Which;
        TriggeredLineFamily.Frame(ungated).Should().NotBeNull("removing the gate leaves a valid beginning-of-combat ability");
        (await runner.KillsLineRemoval(reading)).Should().BeTrue();
        foreach (var mutant in mutants)
            (await runner.Kills(reading, mutant)).Should().BeTrue($"the proof rejects {mutant}");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheAdmittedCardLetsANewlyCastCreatureAttackAndTheHasteEndsInCleanup(int seats)
    {
        const string commander = "Ghalta, Primal Hunger";
        var repository = EmbeddedCardRepository.Shared;
        CardPlayability.RefusedIn([Surrak, Courser], repository, seats).Should().BeEmpty();
        DeckCheck.Problems([new(commander, 1, IsCommander: true), new(Surrak, 1), new(Courser, 1), new("Forest", 97)],
            [], GameFormat.Commander, repository, seats).Should().BeEmpty();
        var seat = new TestSeat(Deck: [Surrak, Courser, .. Enumerable.Repeat("Forest", 97)], Commanders: [commander]);
        using var game = new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null,
            format: GameFormat.Commander, playersGame: true);
        var foe = game.Players[^1];
        var source = (Permanent)game.Alice.Zones.Library.CardsView.Single(card => card.Name == Surrak);
        var target = (Permanent)game.Alice.Zones.Library.CardsView.Single(card => card.Name == Courser);
        game.Services.Zones.MoveCard(source, ZoneType.Library, ZoneType.Hand);
        game.Services.Zones.MoveCard(target, ZoneType.Library, ZoneType.Hand);
        game.AddMana(game.Alice, "2GG");
        (await game.CastAsync(game.Alice, source)).Should().BeTrue();
        await game.ResolveAsync();
        source.Zone.Should().Be(ZoneType.Battlefield);

        var script = game.Script(game.Alice);
        script.QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            game.AddMana(game.Alice, "2G");
            return new PriorityAction.CastSpell(target, []);
        });
        script.QueueTargets([target]);
        var grantedAtAttack = false;
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            grantedAtAttack = true;
            target.HasSummoningSickness.Should().BeTrue();
            CombatAbilities.HasHaste(target).Should().BeTrue();
            return PriorityAction.Pass;
        });
        script.QueueAttackers(new CombatPlan([new(target, foe)]));
        await game.RunTurnAsync(game.Alice, turn: 2);

        grantedAtAttack.Should().BeTrue();
        foe.LifeTotal.Should().Be(37);
        CombatAbilities.HasHaste(target).Should().BeFalse();
        CombatAbilities.HasHaste(source).Should().BeFalse();
        game.Players.Where(player => player != foe).Should().OnlyContain(player => player.LifeTotal == 40);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExactCurrentPowerIsReadAgainWhenTheTriggerResolves(bool recover)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var source = (Permanent)game.Place(game.Alice, Surrak);
        var target = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        CountersService.Add(target, CounterType.PlusOnePlusOne);
        var failures = game.Record<TriggeredAbilityCounteredEvent>();

        await CombatStep(game, source, game.Alice, target, _ =>
        {
            CountersService.Remove(target, CounterType.PlusOnePlusOne);
            (source.GetEffectivePower() + target.GetEffectivePower()).Should().Be(7);
            if (recover) CountersService.Add(target, CounterType.PlusOnePlusOne);
        });

        CombatAbilities.HasHaste(target).Should().Be(recover);
        failures.Select(item => item.Reason).Should().Equal(recover ? [] : [TriggeredAbilityCounteredEvent.InterveningIfFailed]);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Partition, Wording = CombatTotalPowerHastePartition.OwnCombatWording)]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Partition)]
    public async Task OnlyTheThirdSeatsCombatQualifiesAndTheFiringKeepsThatControllerWhenTheSourceIsStolen()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var source = ScenarioKit.Steal(game, game.Alice, game.Carol, Surrak);
        var target = Body(game, game.Carol, "Haste recipient", 3);
        Body(game, game.Carol, "Other witness", 5);
        Body(game, game.Alice, "First other seat", 8);
        Body(game, game.Bob, "Second other seat", 8);
        foreach (var other in new[] { game.Alice, game.Bob })
        {
            game.SetTurn(other);
            game.Script(other).QueuePriorityAt(StepStateType.BeginningOfCombat, context =>
            {
                context.Stack.Count.Should().Be(0);
                return PriorityAction.Pass;
            });
            await game.BeginStepAsync(StepStateType.BeginningOfCombat);
            CombatAbilities.HasHaste(target).Should().BeFalse();
        }

        game.SetTurn(game.Carol);
        var printed = FrameOn(source);
        var eligible = TargetEvaluator.Candidates(printed.Targets.Single(), game.Context(game.Carol), new TargetChooser(game.Carol, source));
        eligible.Should().HaveCount(3).And.Contain(source).And.Contain(target);
        eligible.OfType<Permanent>().Should().OnlyContain(card => card.Controller == game.Carol);
        await CombatStep(game, source, game.Carol, target, _ => game.Services.Effects.Register(ControlEffects.Gain(source, game.Bob)));

        source.Controller.Should().BeSameAs(game.Bob);
        CombatAbilities.HasHaste(target).Should().BeTrue();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Partition)]
    public async Task LosingTheSourceOrTheChosenObjectHasItsOwnResolutionOutcome(bool blinkTarget, bool stealTarget)
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var source = (Permanent)game.Place(game.Alice, Surrak);
        var target = Body(game, game.Alice, "Haste recipient", 2);
        Body(game, game.Alice, "Remaining power", 8);
        var chosen = target.Ref;
        await CombatStep(game, source, game.Alice, target, _ =>
        {
            game.Leave(source, ZoneType.Graveyard);
            if (stealTarget) game.Services.Effects.Register(ControlEffects.Gain(target, game.Bob));
            if (!blinkTarget) return;
            game.Leave(target, ZoneType.Exile);
            game.Services.Zones.MoveCard(target, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
        });

        if (blinkTarget) target.Ref.Should().NotBe(chosen);
        if (stealTarget) target.Controller.Should().BeSameAs(game.Bob);
        CombatAbilities.HasHaste(target).Should().Be(!blinkTarget && !stealTarget);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Copy, Partition = Partition)]
    public async Task ATokenCopyUsesItsOwnTurnAndItsOwnSideOfTheBoard()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var original = (Permanent)game.Place(game.Alice, Surrak);
        var copy = TokenFactory.CreateCopies(original, game.Carol, zones: game.Services.Zones).Single();
        var target = Body(game, game.Carol, "Copy's witness", 3);
        game.SetTurn(game.Carol);

        await CombatStep(game, copy, game.Carol, target);

        CombatAbilities.HasHaste(target).Should().BeTrue();
        CombatAbilities.HasHaste(original).Should().BeFalse();
        CombatAbilities.HasHaste(copy).Should().BeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Partition)]
    public async Task ThePowerAddedByACounterReplacementCanReachThePrintedThreshold(bool doubleCounter)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var source = (Permanent)game.Place(game.Alice, Surrak);
        var target = (Permanent)game.Place(game.Alice, "Elvish Mystic");
        if (doubleCounter) await ScenarioKit.PutReplacement(game, game.Alice, "Doubling Season");
        CountersService.Add(target, CounterType.PlusOnePlusOne);
        target.GetEffectivePower().Should().Be(doubleCounter ? 3 : 2);
        if (doubleCounter) await CombatStep(game, source, game.Alice, target);
        else await game.BeginStepAsync(StepStateType.BeginningOfCombat);

        CombatAbilities.HasHaste(target).Should().Be(doubleCounter);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AForkAndItsChildRecheckTheSameFiringAgainstTheirOwnBoards(bool supplied)
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        game.SetTurn(game.Carol);
        var source = (Permanent)game.Place(game.Carol, Surrak);
        var target = (Permanent)game.Place(game.Carol, "Grizzly Bears");
        CountersService.Add(target, CounterType.PlusOnePlusOne);
        SandboxGame? fork = null;
        SandboxGame? child = null;

        await CombatStep(game, source, game.Carol, target, firing =>
        {
            fork = Copy(game.Game, supplied);
            child = Copy(fork.Game, supplied);
            foreach (var position in new[] { fork, child })
            {
                position.State.IsComplete.Should().BeTrue();
                var copy = position.Game.Services.Stack.Top.Should().BeOfType<TriggeredAbility>().Which;
                (copy.Id, copy.SourceObject, copy.Controller.Id).Should().Be((firing.Id, firing.SourceObject, game.Carol.Id));
                copy.ChosenTargets.Single().Should().Equal(position.State.CardMap[target.InstanceId]);
            }
            using var scope = child.Game.EnterScope();
            CountersService.Remove((Permanent)child.State.CardMap[target.InstanceId], CounterType.PlusOnePlusOne);
        });

        var nested = Assert.IsType<SandboxGame>(child);
        var parent = Assert.IsType<SandboxGame>(fork);
        using (nested.Driver.Open()) await nested.Driver.PriorityRoundAsync();
        using (parent.Driver.Open()) await parent.Driver.PriorityRoundAsync();
        CombatAbilities.HasHaste((Permanent)nested.State.CardMap[target.InstanceId]).Should().BeFalse();
        CombatAbilities.HasHaste((Permanent)parent.State.CardMap[target.InstanceId]).Should().BeTrue();
        CombatAbilities.HasHaste(target).Should().BeTrue();
    }

    [Fact]
    public async Task SavingAtPriorityReplaysTheExactFiringAndChosenCreature()
    {
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(34889));

        var offer = await Next(prompts.Reader);
        while (live.CurrentPhase != StepStateType.BeginningOfCombat || live.LiveStack.Top is not TriggeredAbility)
        {
            var command = offer.ExpectedKinds.Contains(nameof(ChooseTargetsCommand))
                ? new ChooseTargetsCommand([CourserOf(live).InstanceId]) : SnapshotReplayTests.NextCommand(live, offer);
            await live.SubmitAsync(command with { PlayerId = offer.PlayerId }).WaitAsync(HangGuard.Bound);
            offer = await Next(prompts.Reader);
        }

        var firing = Assert.IsType<TriggeredAbility>(live.LiveStack.Top);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            facade => facade.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var restoredOffer = await Next(replayPrompts.Reader);
        while (replayPrompts.Reader.TryRead(out var newer)) restoredOffer = newer;
        var restored = Assert.IsType<TriggeredAbility>(replay.LiveStack.Top);
        (restored.Id, restored.SourceObject, restored.Controller.Id, replay.LiveStack.TopEntryId)
            .Should().Be((firing.Id, firing.SourceObject, firing.Controller.Id, live.LiveStack.TopEntryId));
        restored.ChosenTargets.Single().Should().Equal(CourserOf(replay));

        await Finish(live, prompts.Reader, offer);
        await Finish(replay, replayPrompts.Reader, restoredOffer);
        StateFingerprint.Of(replay.Seats, replay.LiveStack, replay.Triggers.PendingCount)
            .Should().Be(StateFingerprint.Of(live.Seats, live.LiveStack, live.Triggers.PendingCount));

        static GameFacade Position()
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(34889));
            return LiveTable.Create(new Seat(Battlefield: [Surrak, Courser]), new Seat(), new Seat()).Facade;
        }

        static async Task Finish(GameFacade facade, ChannelReader<PromptDto> reader, PromptDto offer)
        {
            while (facade.CurrentPhase == StepStateType.BeginningOfCombat)
            {
                await facade.SubmitAsync(new PassPriorityCommand { PlayerId = offer.PlayerId }).WaitAsync(HangGuard.Bound);
                offer = await Next(reader);
            }
            CombatAbilities.HasHaste(CourserOf(facade)).Should().BeTrue();
        }
    }

    internal static async Task CombatStep(TestGame game, Permanent source, Player controller, Permanent target,
        Action<TriggeredAbility>? atPriority = null)
    {
        game.Script(controller).QueueTargets([target]);
        var sawFiring = false;
        game.Script(controller).QueuePriorityAt(StepStateType.BeginningOfCombat, context =>
        {
            var firing = context.Stack.GetAll().Should().ContainSingle().Which.Should().BeOfType<TriggeredAbility>().Which;
            firing.Source.Should().BeSameAs(source);
            firing.ControllerWhenTriggered.Should().BeSameAs(controller);
            firing.ChosenTargets.Single().Should().Equal(target);
            CombatAbilities.HasHaste(target).Should().BeFalse();
            sawFiring = true;
            atPriority?.Invoke(firing);
            return PriorityAction.Pass;
        });
        await game.BeginStepAsync(StepStateType.BeginningOfCombat);
        sawFiring.Should().BeTrue();
    }

    private static TriggeredAbilityDef FrameOn(Permanent source) => source.Abilities.OfType<TriggeredAbility>().Single()
        .Program.Should().BeOfType<TriggerProgram.FrameProgram>().Which.Frame;

    private static Permanent Body(TestGame game, Player owner, string name, int power) =>
        (Permanent)game.Place(owner, DefinitionBuild.Build(CardDefinition.Creature(name, "", power, 4).Build(), owner));

    private static SandboxGame Copy(Majik.Core.Game.Game game, bool supplied) =>
        SandboxGame.From(game.Players, new GameRandom(8), _ => new ScriptedAgent { PlainAnswers = true },
            supplied ? game.Services.Stack : null, game.Services.TurnState, EmbeddedCardRepository.Shared);

    private static Permanent CourserOf(GameFacade game) =>
        game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Single(card => card.Name == Courser);

    private static Task<PromptDto> Next(ChannelReader<PromptDto> reader) => reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
}
