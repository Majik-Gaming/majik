using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>A loot activation stopped at one of its two questions, the dredge of its draw (CR 121.6, 702.52)
/// or its discard (CR 701.9a): a save resumes to the same game, a copy leaves the live one alone, and a bot answers both.</summary>
[Trait("Category", "Guard")]
public sealed class ActivatedLootPauseTests
{
    private const string Agna = "Agna Qel'a";
    private const string Imp = "Stinkweed Imp";

    [Theory]
    [InlineData(false, true)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true, "Erratic Visionary")]
    [InlineData(true, false, "Erratic Visionary")]
    [InlineData(false, true, "Emmessi Tome")]
    [InlineData(true, false, "Emmessi Tome")]
    [InlineData(true, false, "Collector's Vault")]
    [InlineData(true, true, "Collector's Vault")]
    [InlineData(true, false, "Collector's Vault", 4)]
    public async Task ASaveMadeInsideTheResolutionResumesToTheSameGame(bool atDiscard, bool dredge, string source = Agna, int seats = 2)
    {
        const int seed = 6108;
        var draws = source == "Emmessi Tome" ? 2 : 1;
        LiveTable Position()
        {
            var alice = new Seat(Hand: ["Shock"],
                Battlefield: [source, .. Enumerable.Repeat("Island", draws == 2 ? 5 : 3)], Graveyard: [Imp]);
            return seats == 4 ? LiveTable.Create(alice, new Seat(), new Seat(), new Seat()) : LiveTable.Create(alice, new Seat());
        }
        static string Print(GameFacade game) => StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount);
        static bool Asks(PromptDto p, bool discard) => discard
            ? p.YesNoView is null && p.ChoiceView is not null && p.ExpectedKinds.Contains(nameof(ChoiceCommand))
            : p.YesNoView?.SourceCardName == Imp;
        GameCommand Discard(PromptDto p) => new ChoiceCommand(p.ChoiceView!.Kind,
            [p.ChoiceOptions?.FirstOrDefault(o => o.Label == (dredge ? Imp : "Shock"))?.Id
                ?? p.Candidates!.Single(c => c.Name == (dredge ? Imp : "Shock")).InstanceId]);

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        table.KeepOpeningHands = true;
        table.YesNoAnswer = dredge;
        using var live = table.Facade;
        table.ChoiceAnswer = p => live.LiveStack.CurrentlyResolving is not null && Asks(p, discard: true) ? Discard(p) : null;
        var permanent = (Permanent)table.In(table.Alice, ZoneType.Battlefield, source);
        GameSnapshot? saved = null;
        PromptDto? savedPrompt = null;
        string? atSave = null, resolved = null;
        var liveEvents = new List<(string Type, Guid Seat, Guid Card)>();
        var eventsAtSave = 0;
        RecordResolution(live, liveEvents);
        table.Observe = p =>
        {
            if (saved is null && live.LiveStack.CurrentlyResolving is not null && Asks(p, atDiscard))
            {
                p.ExpectedKinds.Should().NotContain(nameof(CancelCastCommand));
                savedPrompt = p;
                eventsAtSave = liveEvents.Count;
                atSave = Print(live);
                saved = live.SaveSnapshot();
            }
            else if (saved is not null && p.ExpectedKinds.Contains(nameof(PassPriorityCommand))) resolved ??= Print(live);
        };
        await table.RunAsync(table.InMain(() => new ActivateAbilityCommand(permanent.InstanceId,
            permanent.Abilities.OfType<ActivatedAbility>().Single(a => a is not IManaAbility).Id)));
        table.Problems.Should().BeEmpty();
        saved.Should().NotBeNull();
        resolved.Should().NotBeNull().And.NotBe(atSave);

        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var restored = await GameFacade.FromSnapshot(snapshot, () => Position().Facade,
            facade => facade.SubscribePrompts(p => prompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var replayEvents = new List<(string Type, Guid Seat, Guid Card)>();
        RecordResolution(restored, replayEvents);
        Print(restored).Should().Be(atSave);

        var resumedPrompt = false;
        while (true)
        {
            var prompt = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            while (prompts.Reader.TryRead(out var later)) prompt = later;
            if (prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))) break;
            if (!resumedPrompt)
            {
                prompt.PlayerId.Should().Be(savedPrompt!.PlayerId);
                prompt.ExpectedKinds.Should().Equal(savedPrompt.ExpectedKinds);
                prompt.YesNoView.Should().BeEquivalentTo(savedPrompt.YesNoView);
                (prompt.Candidates ?? []).Select(c => c.InstanceId)
                    .Should().Equal((savedPrompt.Candidates ?? []).Select(c => c.InstanceId));
                (prompt.ChoiceOptions ?? []).Should().Equal(savedPrompt.ChoiceOptions ?? []);
                resumedPrompt = true;
            }
            GameCommand answer = Asks(prompt, discard: false) ? new ChooseYesNoCommand(dredge) : Discard(prompt);
            await restored.SubmitAsync(answer with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        }
        resumedPrompt.Should().BeTrue();
        Print(restored).Should().Be(resolved);
        var expectedEvents = Enumerable.Repeat(nameof(CardDrawnEvent), draws - (dredge ? 1 : 0)).Append(nameof(DiscardedEvent));
        if (source == "Collector's Vault") expectedEvents = expectedEvents.Append("Treasure");
        liveEvents.Select(e => e.Type).Should().Equal(expectedEvents);
        replayEvents.Should().Equal(liveEvents.Skip(eventsAtSave));
        restored.Alice.Zones.Graveyard.GetCards().Should().ContainSingle(c =>
            c.InstanceId == replayEvents.Single(e => e.Type == nameof(DiscardedEvent)).Card
            && c.Name == (dredge ? Imp : "Shock"));
        restored.Alice.Zones.Hand.GetCards().Any(c => c.Name == Imp).Should().BeFalse();
    }

    private static void RecordResolution(GameFacade game, List<(string Type, Guid Seat, Guid Card)> events)
    {
        game.EventBus.Subscribe<CardDrawnEvent>(e =>
        {
            if (game.LiveStack.CurrentlyResolving is StackActivation)
                events.Add((nameof(CardDrawnEvent), e.Player.Id, e.Card.InstanceId));
        });
        game.EventBus.Subscribe<DiscardedEvent>(e =>
        {
            if (game.LiveStack.CurrentlyResolving is StackActivation)
                events.Add((nameof(DiscardedEvent), e.Player.Id, e.Card.InstanceId));
        });
        game.EventBus.Subscribe<CardMovedEvent>(e =>
        {
            if (game.LiveStack.CurrentlyResolving is StackActivation && e.ToZone == ZoneType.Battlefield
                && e.Card is Permanent { IsToken: true, Name: "Treasure Token" } token)
                events.Add(("Treasure", token.Controller!.Id, token.InstanceId));
        });
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task AConcessionAtALootPromptRetiresTheOfferWithoutRepeatingTheDraw(bool atDiscard, bool controllerLeaves)
    {
        var table = LiveTable.Create(new Seat(Hand: ["Shock"], Battlefield: [Agna, "Island", "Island", "Island"],
            Graveyard: [Imp]), new Seat(), new Seat());
        using var live = table.Facade;
        var leaver = controllerLeaves ? table.Alice : table.Carol;
        var source = (Permanent)table.In(table.Alice, ZoneType.Battlefield, Agna);
        var ability = ActivatedLootProofTests.Ability(source);
        var events = new List<(string Type, Guid Seat, Guid Card)>();
        var lootPrompts = new List<PromptDto>();
        var afterDeparture = new List<Guid>();
        var eventCountAtDeparture = -1;
        RecordResolution(live, events);
        live.EventBus.Subscribe<PlayerLostEvent>(e =>
        {
            if (e.Player == leaver) eventCountAtDeparture = events.Count;
        });
        table.YesNoAnswer = false;
        table.PreferNames.Add("Shock");

        Task? concession = null;
        PromptDto? retired = null;
        table.CancelPrompt = p => ReferenceEquals(p, retired);
        table.Observe = p =>
        {
            if (leaver.HasLost) afterDeparture.Add(p.PlayerId);
            if (live.LiveStack.CurrentlyResolving is not StackActivation) return;
            var dredge = p.YesNoView?.SourceCardName == Imp;
            var discard = p.ExpectedKinds.Contains(nameof(ChoiceCommand));
            if (!dredge && !discard) return;
            lootPrompts.Add(p);
            p.PlayerId.Should().Be(table.Alice.Id);
            if (discard != atDiscard || concession is not null) return;

            // A bystander's request is deferred during dredge (#5009). The conceding
            // controller's own wait closes, and discard can interrupt to rebuild its offer.
            if (atDiscard || controllerLeaves) retired = p;
            concession = live.ConcedeAsync(leaver.Id);
        };
        await table.RunAsync(table.InMain(() => new ActivateAbilityCommand(source.InstanceId, ability.Id)));

        table.Problems.Should().BeEmpty();
        concession.Should().NotBeNull();
        await concession!.WaitAsync(HangGuard.Bound);
        string yesNo = nameof(ChooseYesNoCommand), choice = nameof(ChoiceCommand);
        string[] expectedPrompts = (controllerLeaves, atDiscard) switch
        {
            (true, false) => [yesNo],
            (true, true) => [yesNo, choice],
            (false, false) => [yesNo, choice],
            (false, true) => [yesNo, choice, choice],
        };
        lootPrompts.Select(p => p.ExpectedKinds.Single()).Should().Equal(expectedPrompts);
        var expectedEvents = new[] { nameof(CardDrawnEvent), nameof(DiscardedEvent) };
        var beforeDeparture = controllerLeaves && !atDiscard ? 0 : 1;
        events.Select(e => (e.Type, e.Seat)).Should().Equal(expectedEvents.Take(controllerLeaves ? beforeDeparture : 2)
            .Select(type => (type, table.Alice.Id)));
        eventCountAtDeparture.Should().Be(beforeDeparture);
        afterDeparture.Should().NotBeEmpty().And.NotContain(leaver.Id);
        live.RemoteAgentOf(leaver.Id).HasPending.Should().BeFalse();
        live.LiveStack.IsEmpty.Should().BeTrue();
    }

    [Fact]
    public async Task CancellingAtTheManaPromptLeavesTheLootAndItsCostsUntouched()
    {
        var table = LiveTable.Create(new Seat(Hand: ["Shock"], Battlefield: ["Erratic Visionary", "Island", "Island"]), new Seat());
        using var live = table.Facade;
        var source = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Erratic Visionary");
        var ability = ActivatedLootProofTests.Ability(source);
        var events = new List<(string Type, Guid Seat, Guid Card)>();
        RecordResolution(live, events);
        Guid[]? library = null;
        table.CancelAt = p =>
        {
            if (!p.ExpectedKinds.Contains(nameof(ChooseManaCommand))) return false;
            library = table.Alice.Zones.Library.GetCards().Select(c => c.InstanceId).ToArray();
            return true;
        };
        await table.RunAsync(table.InMain(() => new ActivateAbilityCommand(source.InstanceId, ability.Id)));

        table.Problems.Should().BeEmpty();
        library.Should().NotBeNull();
        table.Alice.Zones.Library.GetCards().Select(c => c.InstanceId).Should().Equal(library!);
        table.Alice.Zones.Hand.GetCards().Select(c => c.Name).Should().Equal("Shock");
        table.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Should().OnlyContain(c => !c.IsTapped);
        table.Alice.ManaPool.Total.Should().Be(0);
        live.LiveStack.IsEmpty.Should().BeTrue();
        events.Should().BeEmpty();
    }

    [Fact]
    public async Task ForksBeforePaymentAndAfterResolutionKeepChoicesAndReplacementsIndependent()
    {
        const int liveSeed = 6108;
        using var live = new TestGame(new TestSeat(Deck: ScenarioKit.Library), seed: liveSeed, carol: new());
        var source = (Permanent)live.Place(live.Alice, ActivatedLootProofTests.TwoDraws);
        var old = live.Place(live.Alice, "Shock", ZoneType.Hand);
        var top = live.Alice.Zones.Library.GetCards().First();
        var discarded = live.Record<DiscardedEvent>();
        live.AddMana(live.Alice, "{5}");
        const string prevention = "prevent the first draw";
        live.Services.Replacements.Register(new LambdaReplacement<DrawCardIntent>(
            (_, _) => true, (_, _) => null, oneShot: true, tag: prevention));
        var script = new ScriptedAgent { PlainAnswers = true };
        var early = Fork(script);
        var seat = early.State.PlayerFor(live.Alice);
        var copied = (Permanent)seat.Zones.Battlefield.GetCards().Single();
        var cloneOld = seat.Zones.Hand.GetCards().Single();
        var cloneTop = seat.Zones.Library.GetCards().First();
        var forkDiscards = new List<DiscardedEvent>();
        early.Bus.Subscribe<DiscardedEvent>(forkDiscards.Add);
        script.QueueFromHand(cloneTop);

        using (early.Driver.Open())
        {
            (await early.Driver.ActAsync(seat, new PriorityAction.ActivateAbility(ActivatedLootProofTests.Ability(copied), [])))
                .Should().BeTrue();
            await early.Driver.PriorityRoundAsync();
            GameRandomRegistry.Get(seat).Next(int.MaxValue);
        }

        copied.IsTapped.Should().BeTrue();
        seat.ManaPool.Total.Should().Be(0);
        seat.Zones.Hand.GetCards().Should().Equal(cloneOld);
        forkDiscards.Should().ContainSingle().Which.Card.Should().BeSameAs(cloneTop);
        early.Game.Services.Replacements.FindByTag<DrawCardIntent>(prevention).Should().BeNull();
        live.Services.Replacements.FindByTag<DrawCardIntent>(prevention).Should().NotBeNull();
        GameRandomRegistry.Get(live.Alice).Next(int.MaxValue).Should().Be(new GameRandom(liveSeed).Next(int.MaxValue));
        source.IsTapped.Should().BeFalse();
        live.Alice.ManaPool.Total.Should().Be(5);
        live.Alice.Zones.Hand.GetCards().Should().Equal(old);
        live.Alice.Zones.Library.GetCards().First().Should().BeSameAs(top);
        discarded.Should().BeEmpty();

        live.Script(live.Alice).QueueFromHand(old);
        (await live.ActivateAsync(live.Alice, ActivatedLootProofTests.Ability(source))).Should().BeTrue();
        var stacked = Fork();
        stacked.State.StackCopyIssues.Should().Equal(new StackCopyIssue(0, live.Services.Stack.GetEntryIds().Single(),
            StackCopyKind.Activation, StackCopyReason.UnsupportedActivation));
        Assert.Throws<IncompleteStackCopyException>(() => stacked.Driver);
        await live.ResolveAsync();

        live.Alice.Zones.Hand.GetCards().Should().Equal(top);
        discarded.Should().ContainSingle().Which.Card.Should().BeSameAs(old);
        seat.Zones.Hand.GetCards().Should().Equal(cloneOld);
        forkDiscards.Should().ContainSingle();
        var late = Fork();
        var lateSeat = late.State.PlayerFor(live.Alice);
        lateSeat.Zones.Hand.GetCards().Select(c => c.InstanceId).Should().Equal(top.InstanceId);
        late.Game.Services.Replacements.FindByTag<DrawCardIntent>(prevention).Should().BeNull();
        late.State.IsComplete.Should().BeTrue();

        SandboxGame Fork(ScriptedAgent? alice = null) => SandboxGame.From(live.Players, new GameRandom(liveSeed),
            p => p.Id == live.Alice.Id && alice is not null ? alice : new ScriptedAgent { PlainAnswers = true },
            live.Services.Stack, live.Services.TurnState, EmbeddedCardRepository.Shared);
    }

    [Fact]
    public async Task ACopyMadeInsideTheDrawReplacementSharesNothingWithTheLiveResolution()
    {
        using var game = new TestGame(new TestSeat(Deck: ["Forest", "Island", "Swamp", "Mountain", "Plains", "Wastes", "Memnite"]),
            carol: new());
        var land = (Permanent)game.Place(game.Alice, Agna);
        var old = game.Place(game.Alice, "Shock", ZoneType.Hand);
        var imp = game.Place(game.Alice, Imp, ZoneType.Graveyard);
        var library = game.Alice.Zones.Library.GetCards().ToArray();
        var discarded = game.Record<DiscardedEvent>();
        game.AddMana(game.Alice, "{2}{U}");
        (await game.ActivateAsync(game.Alice, land.Abilities.OfType<ActivatedAbility>().Single())).Should().BeTrue();
        var agent = new Waiting(imp);
        game.SetAgent(game.Alice, agent);
        var resolving = game.ResolveAsync();
        (await Task.WhenAny(resolving, agent.Asked.Task)).Should().BeSameAs(agent.Asked.Task);

        var before = StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);
        var copy = SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, Majik.Core.CardData.EmbeddedCardRepository.Shared);
        var seat = copy.State.PlayerFor(game.Alice);
        var copied = (Permanent)seat.Zones.Battlefield.GetCards().Single();
        copied.IsTapped.Should().BeTrue();
        seat.Zones.Library.GetCards().Select(c => c.Name).Should().Equal(library.Select(c => c.Name));
        using (copy.Driver.Open()) await copy.Driver.PriorityRoundAsync();
        StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount).Should().Be(before);
        discarded.Should().BeEmpty();

        agent.Answer.TrySetResult(true);
        await resolving;
        game.Alice.Zones.Library.GetCards().Should().Equal(library.Skip(5));
        game.Alice.Zones.Hand.GetCards().Should().Equal(old);
        discarded.Should().ContainSingle().Which.Card.Should().BeSameAs(imp);
    }

    [Fact]
    public async Task ABotControllingAnotherSeatsLandAnswersTheDredgeAndTheDiscard()
    {
        var seat = new TestSeat(Deck: ["Forest", "Island", "Swamp", "Mountain", "Plains", "Wastes", "Memnite"]);
        using var game = new TestGame(seat, seat, seat);
        var land = ScenarioKit.Steal(game, game.Alice, game.Bob, "Desolate Lighthouse");
        game.Place(game.Alice, Imp, ZoneType.Graveyard);
        var imp = game.Place(game.Bob, Imp, ZoneType.Graveyard);
        var old = game.Place(game.Bob, "Shock", ZoneType.Hand);
        var discarded = game.Record<DiscardedEvent>();
        var log = new DecisionLog();
        game.AddMana(game.Bob, "{1}{U}{R}");
        (await game.ActivateAsync(game.Bob, land.Abilities.OfType<ActivatedAbility>().Single())).Should().BeTrue();
        game.SetAgent(game.Bob, new BotPlayerAgent(game.Bob, new BotConfig("Default")));
        log.Attach(game.Game);
        await game.ResolveAsync().WaitAsync(HangGuard.Bound);

        log.Entries.Where(e => e.Decision is YesNo { Context.SourceName: Imp }
                || e.Decision.Context.Reason == DecisionReason.FromHand)
            .Select(e => e.Decision.For).Should().Equal(game.Bob, game.Bob);
        discarded.Should().ContainSingle().Which.Player.Should().BeSameAs(game.Bob);
        game.Bob.Zones.Hand.Count.Should().Be(1);
        game.Alice.Zones.Library.Count.Should().Be(7);
        game.Services.Stack.IsEmpty.Should().BeTrue();
    }

    // CR 702.35a, 614: the madness card is discarded into exile, once, and its trigger waits for the resolution to end.
    [Fact]
    public async Task AMadnessCardDiscardedByTheLootGoesStraightToExileOnce()
    {
        using var game = new TestGame(new TestSeat(Deck: ["Forest", "Island"]));
        var land = (Permanent)game.Place(game.Alice, Agna);
        var temper = game.Place(game.Alice, "Fiery Temper", ZoneType.Hand);
        var discarded = game.Record<DiscardedEvent>();
        var moves = game.Record<CardMovedEvent>();
        game.Script(game.Alice).QueueFromHand(temper);
        game.AddMana(game.Alice, "{2}{U}");
        (await game.ActivateAsync(game.Alice, land.Abilities.OfType<ActivatedAbility>().Single())).Should().BeTrue();
        await game.ResolveAsync();
        discarded.Should().ContainSingle().Which.Card.Should().BeSameAs(temper);
        moves.First(m => m.Card == temper).ToZone.Should().Be(ZoneType.Exile);
        moves.Count(m => m.Card == temper && m.FromZone == ZoneType.Hand).Should().Be(1);
    }

    // CR 601.2g-h, 602.2b: the land cannot be tapped for mana and also for its own {T} cost.
    [Theory]
    [InlineData(2, false)]
    [InlineData(3, true)]
    public async Task TheLandNeverPaysItsOwnManaCost(int islands, bool offered)
    {
        var table = LiveTable.Create(new Seat(Battlefield: [Agna, .. Enumerable.Repeat("Island", islands)]), new Seat());
        using var live = table.Facade;
        var land = (Permanent)table.In(table.Alice, ZoneType.Battlefield, Agna);
        var ability = land.Abilities.OfType<ActivatedAbility>().Single(a => a is not IManaAbility);
        var seen = false;
        var stacked = 0;
        table.Observe = p =>
        {
            if (p.PlayerId != table.Alice.Id || !table.IsMain || !p.ExpectedKinds.Contains(nameof(PassPriorityCommand))) return;
            if (p.LegalActions!.ActivatableAbilities.Any(a => a.AbilityId == ability.Id)) seen = true;
            if (table.StackCount == 1 && stacked == 0)
                stacked = table.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Count(c => c.IsTapped);
        };
        await table.RunAsync(p => seen && stacked == 0 && table.IsMain && table.AliceTurn && table.StackCount == 0 && !land.IsTapped
            ? new ActivateAbilityCommand(land.InstanceId, ability.Id) : null);
        table.Problems.Should().BeEmpty();
        seen.Should().Be(offered);
        stacked.Should().Be(offered ? 4 : 0);
    }

    private sealed class Waiting(ICard discard) : StubAgent, IPlayerAgent
    {
        public TaskCompletionSource Asked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<bool> Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<PriorityAction> ChoosePriorityActionAsync(GameContext ctx, CancellationToken ct) => Task.FromResult(PriorityAction.Pass);

        public Task<bool> ChooseOptionalAsync(string question, BotIntent intent, string? sourceCardName, CancellationToken ct)
        {
            Asked.TrySetResult();
            return Answer.Task.WaitAsync(ct);
        }

        public Task<ICard?> ChooseFromHandAsync(Player chooser, IReadOnlyList<ICard> candidates, bool optional, BotIntent intent, CancellationToken ct) =>
            Task.FromResult<ICard?>(candidates.Single(c => ReferenceEquals(c, discard)));
    }
}
