using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
public sealed class TargetDrawDiscardTimingTests
{
    private const string WistfulThinking = "Wistful Thinking";
    private const int Seed = 350919663;

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task WistfulThinking_TheStackTargetSurvivesAForkAndANestedFork(int seats)
    {
        var seat = new TestSeat(Deck: ["Swamp", "Forest", "Plains"]);
        using var game = new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null);
        game.SetTurn(game.Alice);
        game.Place(game.Alice, "Leyline of Sanctity");
        game.Place(game.Bob, "Shock", ZoneType.Hand);
        game.Place(game.Bob, "Grizzly Bears", ZoneType.Hand);
        await ScenarioKit.Cast(game, game.Alice, WistfulThinking, "2U", game.Bob);
        var before = StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);

        var first = Fork(game.Game);
        var nested = Fork(first.Game);
        using (nested.Driver.Open()) await nested.Driver.PriorityRoundAsync();
        using (first.Driver.Open()) await first.Driver.PriorityRoundAsync();

        StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount).Should().Be(before);
        await game.ResolveAsync();
        var forkedBob = first.State.PlayerFor(game.Bob);
        var nestedBob = nested.State.PlayerFor(forkedBob);
        foreach (var bob in new[] { game.Bob, forkedBob, nestedBob })
        {
            bob.Zones.Hand.Count.Should().Be(0);
            bob.Zones.Graveyard.GetCards().Select(card => card.Name)
                .Should().BeEquivalentTo("Shock", "Grizzly Bears", "Swamp", "Forest");
            bob.Zones.Library.GetCards().Select(card => card.Name).Should().Equal("Plains");
        }

        static SandboxGame Fork(Majik.Core.Game.Game game) => SandboxGame.From(game.Players, new GameRandom(Seed),
            _ => new ScriptedAgent { PlainAnswers = true }, game.Services.Stack, game.Services.TurnState,
            EmbeddedCardRepository.Shared);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task WistfulThinking_SaveAtTheTargetsDiscardReplaysIdentically(int seats)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var table = LivePosition(seats);
        using var live = table.Facade;
        var spell = table.In(table.Alice, ZoneType.Hand, WistfulThinking);
        GameSnapshot? saved = null;
        PromptDto? pending = null;
        string? resolved = null;
        var drawCount = 0;
        var discardCount = 0;
        live.EventBus.Subscribe<CardDrawnEvent>(e =>
        {
            if (live.LiveStack.CurrentlyResolving is not null && e.Player == table.Bob) drawCount++;
        });
        live.EventBus.Subscribe<DiscardedEvent>(e =>
        {
            if (live.LiveStack.CurrentlyResolving is not null && e.Player == table.Bob) discardCount++;
        });
        table.ChoiceAnswer = p => live.LiveStack.CurrentlyResolving is not null && IsDiscard(p) ? ChooseFirst(p) : null;
        table.Observe = p =>
        {
            if (saved is null && live.LiveStack.CurrentlyResolving is not null && IsDiscard(p))
            {
                p.PlayerId.Should().Be(table.Bob.Id);
                drawCount.Should().Be(2);
                discardCount.Should().Be(0);
                pending = p;
                saved = live.SaveSnapshot();
            }
            if (saved is not null && p.ExpectedKinds.Contains(nameof(PassPriorityCommand))) resolved ??= Print(live);
        };

        await table.RunAsync(table.InMain(() => LiveTable.Cast(spell)));
        table.Problems.Should().BeEmpty();
        saved.Should().NotBeNull();
        resolved.Should().NotBeNull();
        discardCount.Should().Be(4);

        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var replay = await GameFacade.FromSnapshot(snapshot, () => LivePosition(seats).Facade,
            facade => facade.SubscribePrompts(p => prompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);

        var discardPrompts = 0;
        while (true)
        {
            var prompt = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            while (prompts.Reader.TryRead(out var newer)) prompt = newer;
            if (prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))) break;

            prompt.PlayerId.Should().Be(pending!.PlayerId);
            if (discardPrompts == 0)
                Options(prompt).Should().Equal(Options(pending));
            discardPrompts++;
            await replay.SubmitAsync(ChooseFirst(prompt) with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        }

        discardPrompts.Should().Be(4);
        Print(replay).Should().Be(resolved);
    }

    [Fact]
    public async Task WistfulThinking_DepartureRetiresThePendingDiscard()
    {
        var table = LivePosition(4);
        using var live = table.Facade;
        var spell = table.In(table.Alice, ZoneType.Hand, WistfulThinking);
        Task? concession = null;
        PromptDto? retired = null;
        var discardPrompts = new List<Guid>();
        var discarded = new List<DiscardedEvent>();
        live.EventBus.Subscribe<DiscardedEvent>(e =>
        {
            if (live.LiveStack.CurrentlyResolving is not null) discarded.Add(e);
        });
        table.CancelPrompt = p => ReferenceEquals(p, retired);
        table.Observe = p =>
        {
            if (live.LiveStack.CurrentlyResolving is null || !IsDiscard(p)) return;
            discardPrompts.Add(p.PlayerId);
            if (concession is not null) return;
            retired = p;
            concession = live.ConcedeAsync(table.Bob.Id);
        };

        await table.RunAsync(table.InMain(() => LiveTable.Cast(spell)));

        table.Problems.Should().BeEmpty();
        Assert.NotNull(concession);
        await concession.WaitAsync(HangGuard.Bound);
        discardPrompts.Should().Equal(table.Bob.Id);
        discarded.Should().BeEmpty();
        live.RemoteAgentOf(table.Bob.Id).HasPending.Should().BeFalse();
        table.Bob.HasLost.Should().BeTrue();
        live.LiveStack.IsEmpty.Should().BeTrue();
    }

    private static LiveTable LivePosition(int seats)
    {
        var alice = new Seat(Hand: [WistfulThinking], Battlefield: ["Island", "Island", "Island", "Leyline of Sanctity"]);
        var bob = new Seat(Hand: ["Shock", "Grizzly Bears", "Cancel"], Library: ["Mountain", "Island", "Swamp"]);
        var table = seats == 2 ? LiveTable.Create(alice, bob) : LiveTable.Create(alice, bob, new Seat(), new Seat());
        table.KeepOpeningHands = true;
        table.PreferTargets.Add(table.Bob.Id);
        return table;
    }

    private static bool IsDiscard(PromptDto prompt) =>
        prompt.ExpectedKinds.Contains(nameof(ChoiceCommand))
        && prompt.ChoiceView?.Kind == "PickOne";

    private static Guid[] Options(PromptDto prompt) => prompt.ChoiceOptions?.Select(o => o.Id).ToArray()
        ?? (prompt.Candidates ?? []).Select(c => c.InstanceId).ToArray();

    private static ChoiceCommand ChooseFirst(PromptDto prompt) => new(prompt.ChoiceView!.Kind, [Options(prompt)[0]]);

    private static string Print(GameFacade game) => StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount);
}
