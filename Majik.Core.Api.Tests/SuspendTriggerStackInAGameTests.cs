using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

public sealed class SuspendTriggerStackInAGameTests
{
    private const string Bolt = "Rift Bolt";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Families.SecondEffects.SecondEffectCase]
    public async Task TalesEndCanCounterEitherAbility(bool counterCast)
    {
        var table = LiveTable.Create(new Seat(Hand: [Bolt], Battlefield: ["Mountain"]),
            new Seat(Hand: ["Tale's End"], Battlefield: ["Island", "Island"]));
        using var facade = table.Facade;
        var bolt = (Card)table.In(table.Alice, ZoneType.Hand, Bolt);
        var counter = table.In(table.Bob, ZoneType.Hand, "Tale's End");

        await table.RunAsync(p => Suspend(p, bolt), p =>
        {
            if (counter.Zone != ZoneType.Hand || facade.LiveStack.Top is not TriggeredAbility ability
                || !ReferenceEquals(ability.Source, bolt) || (bolt.SuspendTimeCounters is null) != counterCast)
                return null;
            table.PreferTargets.Add(facade.LiveStack.TopEntryId!.Value);
            return LiveTable.Cast(counter);
        }, maxTurns: 3);

        table.Problems.Should().BeEmpty();
        counter.Zone.Should().Be(ZoneType.Graveyard);
        bolt.Zone.Should().Be(ZoneType.Exile);
        bolt.SuspendTimeCounters.Should().Be(counterCast ? null : 1);
        table.Prompts.Should().NotContain(p => IsCastOffer(p));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Families.ProvesFamily(Families.SuspendDefinitionsInAGameTests.FamilyId, CardText.Scenario.LastKnownInformation)]
    public async Task ACounterAddedAfterTheDrainDoesNotUndoItButANewObjectIsIneligible(bool leaveAndReturn)
    {
        var table = LiveTable.Create(new Seat(Hand: [Bolt], Battlefield: ["Mountain"]), new Seat());
        using var facade = table.Facade;
        var bolt = (Card)table.In(table.Alice, ZoneType.Hand, Bolt);
        table.PreferTargets.Add(table.Bob.Id);
        var changed = false;
        var drains = new List<SuspendCounterDrainedEvent>();
        facade.EventBus.Subscribe<SuspendCounterDrainedEvent>(drains.Add);
        table.Observe = p =>
        {
            if (changed || p.PlayerId != table.Bob.Id || !p.ExpectedKinds.Contains(nameof(PassPriorityCommand))
                || facade.LiveStack.Top is not TriggeredAbility ability || !ReferenceEquals(ability.Source, bolt)
                || bolt.SuspendTimeCounters is not null) return;

            changed = true;
            if (leaveAndReturn)
            {
                facade.Game.Services.Zones.MoveCard(bolt, ZoneType.Exile, ZoneType.Hand);
                facade.Game.Services.Zones.MoveCard(bolt, ZoneType.Hand, ZoneType.Exile);
            }
            bolt.AddExileTimeCounters(1);
        };

        await table.RunAsync(p => Suspend(p, bolt), maxTurns: 3);

        table.Problems.Should().BeEmpty();
        changed.Should().BeTrue();
        drains.Should().ContainSingle();
        table.Bob.LifeTotal.Should().Be(leaveAndReturn ? 20 : 17);
        bolt.Zone.Should().Be(leaveAndReturn ? ZoneType.Exile : ZoneType.Graveyard);
        bolt.SuspendTimeCounters.Should().Be(leaveAndReturn ? 1 : null);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Families.ProvesFamily(Families.SuspendDefinitionsInAGameTests.FamilyId, CardText.Scenario.Replacement)]
    public async Task AReplacementCanPreventTheDrainOrMoveTheCard(bool moves)
    {
        using var game = new TestGame();
        var bolt = await SuspendBolt(game);
        var drains = new List<SuspendCounterDrainedEvent>();
        game.Services.EventBus.Subscribe<SuspendCounterDrainedEvent>(drains.Add);
        game.Services.Replacements.Register(new LambdaReplacement<ExileTimeCounterRemoval>(
            (intent, _) => ReferenceEquals(intent.Card, bolt),
            (intent, _) =>
            {
                if (!moves) return null;
                game.Services.Zones.MoveCard(bolt, ZoneType.Exile, ZoneType.Graveyard);
                return intent;
            }));

        await game.BeginStepAsync(StepStateType.Upkeep);

        drains.Should().BeEmpty();
        bolt.Zone.Should().Be(moves ? ZoneType.Graveyard : ZoneType.Exile);
        bolt.SuspendTimeCounters.Should().Be(moves ? null : 1);
        game.Bob.LifeTotal.Should().Be(20);
    }

    [Fact]
    public async Task RemovingSeveralTimeCountersDuringAnOpponentsMainPhaseFiresOnce()
    {
        using var game = new TestGame();
        var bolt = await SuspendBolt(game);
        bolt.AddExileTimeCounters(3);
        var recorded = new List<(ObjectRef?, int?)>();
        game.Services.EventBus.Subscribe<SuspendCounterDrainedEvent>(e =>
            recorded.Add((e.ExileObject, ((Card)e.Card).SuspendTimeCounters)));
        game.SetTurn(game.Bob, turn: 2);
        var named = bolt.Ref;

        var context = ResolutionContext.For(game.Bob, game.Script(game.Bob), game.Context(), null);
        (await bolt.RemoveExileTimeCountersAsync(10, context)).Should().Be(4);
        (await bolt.RemoveExileTimeCountersAsync(1, context)).Should().Be(0);
        game.Services.Triggers.PendingCount.Should().Be(1);
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueTargets([game.Bob]);
        await game.ResolveAsync();

        recorded.Should().Equal(((ObjectRef?)named, (int?)null));
        bolt.Zone.Should().Be(ZoneType.Graveyard);
        game.Bob.LifeTotal.Should().Be(17);
    }

    [Fact]
    public async Task RemovingTheLastCounterInResponseToTheUpkeepAbilityUsesTheSameCastTrigger()
    {
        var table = LiveTable.Create(new Seat(Hand: [Bolt], Battlefield: ["Mountain"]), new Seat());
        using var facade = table.Facade;
        var bolt = (Card)table.In(table.Alice, ZoneType.Hand, Bolt);
        table.PreferTargets.Add(table.Bob.Id);
        var responded = false;
        table.Observe = p =>
        {
            if (responded || p.PlayerId != table.Bob.Id || !p.ExpectedKinds.Contains(nameof(PassPriorityCommand))
                || facade.LiveStack.Top is not TriggeredAbility ability || !ReferenceEquals(ability.Source, bolt)
                || bolt.SuspendTimeCounters != 1) return;
            responded = true;
            bolt.RemoveExileTimeCountersAsync(1, ResolutionContext.For(table.Bob, null, null, null)).Result.Should().Be(1);
            bolt.AddExileTimeCounters(1);
        };

        await table.RunAsync(p => Suspend(p, bolt), maxTurns: 3);

        table.Problems.Should().BeEmpty();
        responded.Should().BeTrue();
        table.Prompts.Should().ContainSingle(p => IsCastOffer(p));
        bolt.Zone.Should().Be(ZoneType.Graveyard);
        table.Bob.LifeTotal.Should().Be(17);
    }

    [Fact]
    public async Task RedirectingTheSpecialActionDoesNotStampTimeCountersInTheNewZone()
    {
        using var game = new TestGame();
        var bolt = (Card)game.Place(game.Alice, Bolt, ZoneType.Hand);
        game.AddMana(game.Alice, "R");
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, bolt) && move.FromZone == ZoneType.Hand && move.ToZone == ZoneType.Exile,
            (move, _) => move with { ToZone = ZoneType.Graveyard }));
        var drains = game.Record<SuspendCounterDrainedEvent>();

        await game.ActAsync(game.Alice, new PriorityAction.CastSpell(bolt, [],
            AlternativeCost: PrintedCastCosts.Suspend(bolt)));

        bolt.Zone.Should().Be(ZoneType.Graveyard);
        bolt.SuspendTimeCounters.Should().BeNull();
        drains.Should().BeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TwoFiringsOfEitherTriggerDoNotCastOneExileObjectTwice(bool secondCast)
    {
        var table = LiveTable.Create(new Seat(Hand: [Bolt], Battlefield: ["Mountain"]), new Seat());
        using var facade = table.Facade;
        var bolt = (Card)table.In(table.Alice, ZoneType.Hand, Bolt);
        var firedAgain = false;
        table.PreferTargets.Add(table.Bob.Id);
        table.Observe = p =>
        {
            var stack = facade.LiveStack;
            if (firedAgain || p.PlayerId != table.Bob.Id || !p.ExpectedKinds.Contains(nameof(PassPriorityCommand))
                || stack.Top is not TriggeredAbility trigger || !ReferenceEquals(trigger.Source, bolt)
                || (bolt.SuspendTimeCounters is null) != secondCast) return;
            firedAgain = true;
            if (secondCast)
            {
                bolt.AddExileTimeCounters(1);
                var removal = bolt.RemoveExileTimeCountersAsync(1,
                    ResolutionContext.For(table.Bob, null, null, null));
                removal.Result.Should().Be(1);
            }
            else facade.EventBus.Publish(new StepStartedEvent(StepStateType.Upkeep, table.Alice));
        };

        await table.RunAsync(p => Suspend(p, bolt), maxTurns: 3);

        table.Problems.Should().BeEmpty();
        firedAgain.Should().BeTrue();
        table.Prompts.Should().ContainSingle(p => IsCastOffer(p));
        table.Bob.LifeTotal.Should().Be(17);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AStackedSuspendAbilitySurvivesNestedForksAndSaveReplay(bool castTrigger)
    {
        const int seed = 6291;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        using var facade = table.Facade;
        var bolt = (Card)table.In(table.Alice, ZoneType.Hand, Bolt);
        table.PreferTargets.Add(table.Bob.Id);
        GameSnapshot? saved = null;
        table.Observe = p =>
        {
            if (saved is null && p.ExpectedKinds.Contains(nameof(PassPriorityCommand))
                && facade.LiveStack.Top is TriggeredAbility trigger && ReferenceEquals(trigger.Source, bolt)
                && (bolt.SuspendTimeCounters is null) == castTrigger)
                saved = facade.SaveSnapshot();
        };
        await table.RunAsync(p => Suspend(p, bolt), maxTurns: 4);
        table.Problems.Should().BeEmpty();
        saved.Should().NotBeNull();

        using var restoredIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var prompts = Channel.CreateUnbounded<PromptDto>();
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        using var replay = await GameFacade.FromSnapshot(snapshot, () => Position().Facade,
            game => game.SubscribePrompts(p => prompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var restored = replay.LiveStack.Top.Should().BeOfType<TriggeredAbility>().Which;
        var rebuild = restored.TriggeringObject!.Card;
        restored.TriggeringObject.Object.Should().Be(rebuild.Ref);
        rebuild.SuspendTimeCounters.Should().Be(castTrigger ? null : 1);

        var fork = Fork(replay.Game);
        var nested = Fork(fork.Game);
        using (nested.Driver.Open()) await nested.Driver.PriorityRoundAsync().WaitAsync(HangGuard.Bound);
        nested.Game.Players[1].LifeTotal.Should().Be(17);
        fork.Game.Players[1].LifeTotal.Should().Be(20);
        replay.Bob.LifeTotal.Should().Be(20);

        var prompt = await Next();
        while (prompts.Reader.TryRead(out var later)) prompt = later;
        while (rebuild.Zone != ZoneType.Graveyard)
        {
            var command = IsCastOffer(prompt) ? (GameCommand)new ChooseYesNoCommand(true)
                : prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)) ? new ChooseTargetsCommand([replay.Bob.Id])
                : SnapshotReplayTests.NextCommand(replay, prompt);
            await replay.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            prompt = await Next();
        }
        replay.Bob.LifeTotal.Should().Be(table.Bob.LifeTotal).And.Be(17);

        static LiveTable Position()
        {
            var result = LiveTable.Create(new Seat(Hand: [Bolt], Battlefield: ["Mountain"]), new Seat(), new Seat());
            result.KeepOpeningHands = true;
            result.Seed = seed;
            return result;
        }

        static SandboxGame Fork(Majik.Core.Game.Game from)
        {
            var agents = new Dictionary<Guid, ScriptedAgent>();
            var fork = SandboxGame.From(from.Players, new GameRandom(seed),
                player => agents[player.Id] = new ScriptedAgent { PlainAnswers = true },
                from.Services.Stack, from.Services.TurnState, from.Services.Cards);
            fork.State.IsComplete.Should().BeTrue();
            fork.Game.Services.Stack.Top.Should().BeOfType<TriggeredAbility>();
            agents[fork.Game.Players[0].Id].QueueYesNo(true);
            agents[fork.Game.Players[0].Id].QueueTargets([fork.Game.Players[1]]);
            return fork;
        }

        Task<PromptDto> Next() => prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
    }

    [Fact]
    public async Task AnEarlierUpkeepCanBeSuppressedAndAnOpponentCannotTickTheCounter()
    {
        using var game = new TestGame();
        var bolt = await SuspendBolt(game);
        game.SetTurn(game.Bob, turn: 2);
        await game.BeginStepAsync(StepStateType.Upkeep);
        bolt.SuspendTimeCounters.Should().Be(1);

        var suppression = new object();
        game.SetTurn(game.Alice, turn: 3);
        game.Services.Triggers.AddSourceSuppression(suppression, source => ReferenceEquals(source, bolt));
        await game.BeginStepAsync(StepStateType.Upkeep);
        bolt.SuspendTimeCounters.Should().Be(1);

        game.Services.Triggers.RemoveSourceSuppression(suppression);
        game.SetTurn(game.Alice, turn: 5);
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueTargets([game.Bob]);
        await game.BeginStepAsync(StepStateType.Upkeep);
        bolt.Zone.Should().Be(ZoneType.Graveyard);
        game.Bob.LifeTotal.Should().Be(17);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Families.SecondEffects.SecondEffectCase]
    public async Task TheCastPaysTheTaxAndCanBeCancelledAtTargets(bool cancel)
    {
        var table = LiveTable.Create(new Seat(Hand: [Bolt], Battlefield: ["Mountain"]),
            new Seat(Battlefield: ["Thalia, Guardian of Thraben"]));
        using var facade = table.Facade;
        var bolt = (Card)table.In(table.Alice, ZoneType.Hand, Bolt);
        var land = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Mountain");
        table.PreferTargets.Add(table.Bob.Id);
        var targetPrompts = 0;
        table.CancelAt = prompt =>
        {
            if (!prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand))) return false;
            targetPrompts++;
            return cancel;
        };
        var tappedAfterCast = false;
        table.Observe = p =>
        {
            if (bolt.Zone == ZoneType.Stack && p.ExpectedKinds.Contains(nameof(PassPriorityCommand)))
                tappedAfterCast |= land.IsTapped;
        };
        await table.RunAsync(p => Suspend(p, bolt), maxTurns: 3);

        table.Problems.Should().BeEmpty();
        targetPrompts.Should().Be(1);
        tappedAfterCast.Should().Be(!cancel);
        bolt.Zone.Should().Be(cancel ? ZoneType.Exile : ZoneType.Graveyard);
        table.Bob.LifeTotal.Should().Be(cancel ? 20 : 17);
    }

    [Fact]
    public async Task TheCastIsNeverOfferedIfTheTaxCannotBePaid()
    {
        var table = LiveTable.Create(new Seat(Hand: [Bolt], Battlefield: ["Mountain"]),
            new Seat(Battlefield: ["Thalia, Guardian of Thraben"]));
        using var facade = table.Facade;
        var bolt = (Card)table.In(table.Alice, ZoneType.Hand, Bolt);
        var land = table.In(table.Alice, ZoneType.Battlefield, "Mountain");
        table.Observe = p =>
        {
            if (land.Zone == ZoneType.Battlefield && bolt.Zone == ZoneType.Exile)
                facade.Game.Services.Zones.MoveCard(land, ZoneType.Battlefield, ZoneType.Graveyard);
        };
        await table.RunAsync(p => Suspend(p, bolt), maxTurns: 3);

        table.Problems.Should().BeEmpty();
        land.Zone.Should().Be(ZoneType.Graveyard);
        table.Prompts.Should().NotContain(p => IsCastOffer(p));
        bolt.SuspendTimeCounters.Should().BeNull();
        bolt.Zone.Should().Be(ZoneType.Exile);
    }

    [Fact]
    public async Task AnUnavailableTargetLeavesTheCardInExile()
    {
        using var game = new TestGame();
        var card = await SuspendWithZeroCost(game, "Doom Blade");

        await game.BeginStepAsync(StepStateType.Upkeep);

        card.Zone.Should().Be(ZoneType.Exile);
        card.SuspendTimeCounters.Should().BeNull();
    }

    [Fact]
    public async Task TheFreeCastUsesZeroForX()
    {
        using var game = new TestGame();
        var card = await SuspendWithZeroCost(game, "Blaze");
        var casts = game.Record<Majik.Core.Domain.DomainEvents.SpellCastEvent>();
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueTargets([game.Bob]);

        await game.BeginStepAsync(StepStateType.Upkeep);

        casts.Should().ContainSingle().Which.Spell.ChosenX.Should().Be(0);
        card.Zone.Should().Be(ZoneType.Graveyard);
        game.Bob.LifeTotal.Should().Be(20);
    }

    [Fact]
    public async Task AOneShotDrawReplacementIsUsedOnlyWhenTheSpellResolves()
    {
        using var game = new TestGame(new TestSeat(Deck: ["Plains", "Forest"]));
        var sacrifice = game.Place(game.Alice, "Grizzly Bears");
        var card = await SuspendWithZeroCost(game, "Village Rites");
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueFromBattlefield(sacrifice);
        var attempts = 0;
        var attemptsAtCast = -1;
        game.Services.Replacements.Register(new LambdaReplacement<DrawCardIntent>((draw, _) => draw.Player == game.Alice,
            (_, _) => { attempts++; return null; }, oneShot: true));
        game.Services.EventBus.Subscribe<Majik.Core.Domain.DomainEvents.SpellCastEvent>(_ =>
            attemptsAtCast = attempts);

        await game.BeginStepAsync(StepStateType.Upkeep);

        attempts.Should().Be(1);
        attemptsAtCast.Should().Be(0);
        sacrifice.Zone.Should().Be(ZoneType.Graveyard);
        game.Alice.Zones.Hand.GetCards().Should().ContainSingle().Which.Name.Should().Be("Plains");
        card.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConcedingRemovesThePendingAbilityAndTheExileObject(bool castTrigger)
    {
        var table = LiveTable.Create(new Seat(Hand: [Bolt], Battlefield: ["Mountain"]), new Seat(), new Seat());
        using var facade = table.Facade;
        var bolt = (Card)table.In(table.Alice, ZoneType.Hand, Bolt);
        Task? concession = null;
        table.Observe = p =>
        {
            if (concession is null && p.PlayerId == table.Bob.Id && p.ExpectedKinds.Contains(nameof(PassPriorityCommand))
                && facade.LiveStack.Top is TriggeredAbility trigger && ReferenceEquals(trigger.Source, bolt)
                && (bolt.SuspendTimeCounters is null) == castTrigger)
                concession = facade.ConcedeAsync(table.Alice.Id);
        };
        await table.RunAsync(p => Suspend(p, bolt), maxTurns: 4);

        concession.Should().NotBeNull();
        await concession!;
        table.Problems.Should().OnlyContain(problem => problem.StartsWith("PassPriorityCommand rejected", StringComparison.Ordinal));
        bolt.HasLeftTheGame.Should().BeTrue();
        table.Prompts.Should().NotContain(p => IsCastOffer(p));
        table.Bob.LifeTotal.Should().Be(20);
    }

    [Fact]
    public async Task TwoOwnersOnlyRemoveTheirOwnCountersAndOrderTheirSimultaneousTriggers()
    {
        var table = LiveTable.Create(new Seat(Hand: [Bolt, "Lotus Bloom"], Battlefield: ["Mountain"]),
            new Seat(Hand: [Bolt], Battlefield: ["Mountain", "Abhorrent Oculus"]), new Seat());
        using var facade = table.Facade;
        var aliceBolt = (Card)table.In(table.Alice, ZoneType.Hand, Bolt);
        var bloom = (Card)table.In(table.Alice, ZoneType.Hand, "Lotus Bloom");
        var bobBolt = (Card)table.In(table.Bob, ZoneType.Hand, Bolt);
        var oculus = table.In(table.Bob, ZoneType.Battlefield, "Abhorrent Oculus");
        var stacks = new List<(Guid[] Sources, int? BobCounters)>();
        table.OrderAnswer = p => new OrderTriggersCommand(p.TriggerOptions!
            .OrderBy(o => o.SourceInstanceId == bloom.InstanceId).Select(o => o.TriggerId).ToArray());
        table.Observe = p =>
        {
            if (!p.ExpectedKinds.Contains(nameof(PassPriorityCommand)) || facade.CurrentPhase != StepStateType.Upkeep)
                return;
            var pending = facade.LiveStack.GetAll().OfType<TriggeredAbility>()
                .Select(t => ((Card)t.Source).InstanceId).ToArray();
            if (pending.Length > 0) stacks.Add((pending, bobBolt.SuspendTimeCounters));
        };
        await table.RunAsync(p => Suspend(p, aliceBolt) ?? Suspend(p, bloom), p => Suspend(p, bobBolt), maxTurns: 5);

        table.Problems.Should().BeEmpty();
        stacks.Should().Contain(window => window.Sources.SequenceEqual(new[] { aliceBolt.InstanceId, bloom.InstanceId, oculus.InstanceId })
            && window.BobCounters == 1);
        stacks.Should().Contain(window => window.Sources.SequenceEqual(new[] { bobBolt.InstanceId }));
        bobBolt.Zone.Should().Be(ZoneType.Graveyard);
        aliceBolt.Zone.Should().Be(ZoneType.Graveyard);
        bloom.SuspendTimeCounters.Should().Be(2);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(10)]
    [InlineData(100)]
    public async Task OnlySuspendedCardsFromTheLargeExileZoneParticipate(int count)
    {
        using var game = new TestGame();
        var before = game.Services.Triggers.RegisteredCount;
        for (var i = 0; i < 1000; i++)
            game.Place(game.Alice, "Wastes", ZoneType.Exile);

        var cards = new List<Card>();
        for (var i = 0; i < count; i++)
        {
            var card = (Card)game.Place(game.Alice, "Lotus Bloom", ZoneType.Exile);
            card.AddExileTimeCounters(2);
            cards.Add(card);
        }

        game.Services.Triggers.RegisteredCount.Should().Be(before + count * 2);
        await game.BeginStepAsync(StepStateType.Upkeep);
        cards.Should().OnlyContain(card => card.SuspendTimeCounters == 1);
        game.Services.Stack.Count.Should().Be(0);
    }

    [Theory]
    [InlineData("spell", false)]
    [InlineData("permanent", false)]
    [InlineData("entry", false)]
    [InlineData("none", true)]
    [Families.ProvesFamily(Families.SuspendDefinitionsInAGameTests.FamilyId, CardText.Scenario.ControlChange)]
    public async Task SuspendHasteEndsOnTheFirstLossOfControl(string when, bool expectedHaste)
    {
        const string halberdier = "Keldon Halberdier";
        var table = LiveTable.Create(new Seat(Hand: [halberdier], Battlefield: ["Mountain"]), new Seat());
        using var facade = table.Facade;
        var creature = (Permanent)table.In(table.Alice, ZoneType.Hand, halberdier);
        if (when == "entry")
            facade.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
                (move, _) => ReferenceEquals(move.Card, creature) && move.ToZone == ZoneType.Battlefield,
                (move, _) => move with { Controller = table.Bob }, step: ReplacementStep.IncomingControl));
        var changed = false;
        table.Observe = p =>
        {
            if (changed || p.PlayerId != table.Bob.Id || !p.ExpectedKinds.Contains(nameof(PassPriorityCommand))
                || !((when == "spell" && creature.Zone == ZoneType.Stack)
                    || (when is "permanent" or "entry" && creature.Zone == ZoneType.Battlefield))) return;

            changed = true;
            if (when != "entry") creature.ChangeController(table.Bob);
            creature.ChangeController(table.Alice);
        };
        await table.RunAsync(p => Suspend(p, creature), maxTurns: 9);

        table.Problems.Should().BeEmpty();
        changed.Should().Be(when != "none");
        creature.Zone.Should().Be(ZoneType.Battlefield);
        creature.Controller.Should().BeSameAs(table.Alice);
        creature.HasEffectiveKeyword("Haste").Should().Be(expectedHaste);
    }

    [Fact]
    public async Task ACreatureReturnedAfterItsSuspendSpellIsCounteredHasNoHaste()
    {
        const string halberdier = "Keldon Halberdier";
        var table = LiveTable.Create(new Seat(Hand: [halberdier], Battlefield: ["Mountain"]),
            new Seat(Hand: ["Counterspell"], Battlefield: ["Island", "Island"]));
        using var facade = table.Facade;
        var creature = (Permanent)table.In(table.Alice, ZoneType.Hand, halberdier);
        var counter = table.In(table.Bob, ZoneType.Hand, "Counterspell");
        table.Observe = _ =>
        {
            // CR 400.7: the returned permanent is not the one the countered spell would have become.
            if (creature.Zone == ZoneType.Graveyard)
                facade.Game.Services.Zones.MoveCard(creature, ZoneType.Graveyard, ZoneType.Battlefield);
        };

        await table.RunAsync(p => Suspend(p, creature),
            _ => creature.Zone == ZoneType.Stack && counter.Zone == ZoneType.Hand ? LiveTable.Cast(counter) : null,
            maxTurns: 9);

        table.Problems.Should().BeEmpty();
        counter.Zone.Should().Be(ZoneType.Graveyard);
        creature.Zone.Should().Be(ZoneType.Battlefield);
        creature.HasEffectiveKeyword("Haste").Should().BeFalse();
    }

    private static async Task<Card> SuspendBolt(TestGame game)
    {
        var bolt = (Card)game.Place(game.Alice, Bolt, ZoneType.Hand);
        game.AddMana(game.Alice, "R");
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(bolt, [],
            AlternativeCost: PrintedCastCosts.Suspend(bolt)))).Should().BeTrue();
        bolt.SuspendTimeCounters.Should().Be(1);
        return bolt;
    }

    // These games exercise the cast pipeline with suspend granted to a deck-built spell with a
    // particular cost, target or effect. They do not prove a printed suspend line.
    private static async Task<Card> SuspendWithZeroCost(TestGame game, string name)
    {
        var card = (Card)game.Place(game.Alice, name, ZoneType.Hand);
        var suspend = new SuspendAlternativeCost(1, Majik.Core.ValueObjects.ManaCost.Zero);
        card.SetPrintedSuspend(suspend);
        Majik.Core.Keywords.SuspendAbility.Attach(card, game.Alice);
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [], AlternativeCost: suspend))).Should().BeTrue();
        return card;
    }

    private static CastSpellCommand? Suspend(PromptDto prompt, ICard card) =>
        prompt.LegalActions?.CastOptions?.FirstOrDefault(o => o.CardInstanceId == card.InstanceId && o.Kind == "Suspend")
            is { } option ? new CastSpellCommand(card.InstanceId, [], null, null, option.Id) : null;

    private static bool IsCastOffer(PromptDto prompt) =>
        (prompt.YesNoView?.Question ?? prompt.Label)?
            .Contains("last time counter", StringComparison.Ordinal) == true;
}
