using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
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
    public async Task ASaveMadeInsideTheResolutionResumesToTheSameGame(bool atDiscard, bool dredge, string source = Agna)
    {
        const int seed = 6108;
        var draws = source == "Emmessi Tome" ? 2 : 1;
        LiveTable Position() => LiveTable.Create(new Seat(Hand: ["Shock"],
            Battlefield: [source, .. Enumerable.Repeat("Island", draws == 2 ? 5 : 3)], Graveyard: [Imp]), new Seat());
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
        string? atSave = null, resolved = null;
        table.Observe = p =>
        {
            if (saved is null && live.LiveStack.CurrentlyResolving is not null && Asks(p, atDiscard))
            {
                p.ExpectedKinds.Should().NotContain(nameof(CancelCastCommand));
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
        var drawn = new List<CardDrawnEvent>();
        var discarded = new List<DiscardedEvent>();
        restored.EventBus.Subscribe<CardDrawnEvent>(drawn.Add);
        restored.EventBus.Subscribe<DiscardedEvent>(discarded.Add);
        Print(restored).Should().Be(atSave);

        while (true)
        {
            var prompt = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            while (prompts.Reader.TryRead(out var later)) prompt = later;
            if (prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))) break;
            GameCommand answer = Asks(prompt, discard: false) ? new ChooseYesNoCommand(dredge) : Discard(prompt);
            await restored.SubmitAsync(answer with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        }
        Print(restored).Should().Be(resolved);
        drawn.Should().HaveCount(atDiscard ? 0 : draws - (dredge ? 1 : 0));
        discarded.Should().ContainSingle().Which.Card.Name.Should().Be(dredge ? Imp : "Shock");
        restored.Alice.Zones.Hand.GetCards().Any(c => c.Name == Imp).Should().BeFalse();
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
