using System.Text.Json;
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

public sealed partial class LookAndTakeTriggerInAGameTests
{
    private const int Seed = 34873;
    private static readonly string[] Hidden =
        ["Grizzly Bears", "Pacifism", "Memnite", "Hill Giant", "Ornithopter", "Giant Growth", "Shock"];

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task OnlyTheChosenCardIsPublicAndTheOpenQuestionReplays(int seats)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var table = Position(seats);
        using var live = table.Facade;
        var reveals = new List<CardRevealedEvent>();
        live.EventBus.Subscribe<CardRevealedEvent>(reveals.Add);
        var otherViews = new List<string>();
        using var events = live.SubscribeEnvelopes(envelope =>
        {
            lock (otherViews)
            {
                otherViews.Add(JsonSerializer.Serialize(envelope.Spectator ?? envelope.Public));
                foreach (var seat in live.Seats.Skip(1))
                    otherViews.Add(JsonSerializer.Serialize(envelope.PerPlayer?.GetValueOrDefault(seat.Id) ?? envelope.Public));
            }
        });

        string? before = null, resolved = null;
        GameSnapshot? saved = null;
        table.LibraryPickAnswer = prompt =>
        {
            Assert.Equal(live.Alice.Id, prompt.PlayerId);
            Assert.Equal(Hidden.Take(4), prompt.LibraryView!.Select(card => card.Name));
            Assert.Equal(["Pacifism", "Memnite"], prompt.Candidates!.Select(card => card.Name));
            foreach (var seat in live.Seats.Skip(1))
                otherViews.Add(JsonSerializer.Serialize(live.GetStateFor(seat.Id)));

            // The simulation fork reports a suspended operation. A snapshot fork can answer the open question.
            before = Fingerprint(live);
            var fork = SandboxGame.From(live.Seats, new GameRandom(Seed), _ => new ScriptedAgent { PlainAnswers = true },
                live.LiveStack, live.Game.Services.TurnState, EmbeddedCardRepository.Shared);
            var occurrence = Assert.Single(fork.State.OccurrenceIssues);
            Assert.Equal(TriggerOccurrenceLocation.Resolving, occurrence.Location);
            Assert.Equal(StackCopyReason.SuspendedOperation, occurrence.Reasons);
            Assert.Equal(before, Fingerprint(live));
            saved = live.SaveSnapshot();
            return Pick(prompt);
        };
        table.Observe = prompt =>
        {
            if (saved is not null && prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand)))
            {
                lock (otherViews)
                    if (resolved is null)
                    {
                        Assert.Equal(Hidden.Skip(4), live.Alice.Zones.Library.CardsView.Take(3).Select(card => card.Name));
                        resolved = Fingerprint(live);
                    }
            }
        };
        var owl = table.In(table.Alice, ZoneType.Hand, Owl);
        await table.RunAsync(table.InMain(() => LiveTable.Cast(owl)));

        Assert.True(table.Problems.Count == 0, string.Join(Environment.NewLine, table.Problems));
        Assert.NotNull(resolved);
        Assert.NotNull(saved);
        var shown = Assert.Single(reveals);
        Assert.Equal("Pacifism", shown.Card.Name);
        Assert.Null(shown.Viewers);
        Assert.Contains(otherViews, view => view.Contains("Pacifism", StringComparison.Ordinal));
        foreach (var hidden in Hidden.Where(name => name != "Pacifism"))
            Assert.All(otherViews, view => Assert.DoesNotContain(hidden, view, StringComparison.Ordinal));

        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        var replay = await Resume(snapshot, seats, Pick, before!);
        var declined = await Resume(snapshot, seats, _ => new ChooseLibraryPickCommand(null), before!);

        Assert.Equal(resolved, replay);
        Assert.NotEqual(replay, declined);
    }

    [Fact]
    public async Task APlayerLeavingAtTheLookMovesNoCardToHand()
    {
        var table = Position(4);
        using var live = table.Facade;
        var reveals = new List<CardRevealedEvent>();
        live.EventBus.Subscribe<CardRevealedEvent>(reveals.Add);
        var moved = new List<CardMovedEvent>();
        live.EventBus.Subscribe<CardMovedEvent>(moved.Add);
        Task? concession = null;
        table.CancelPrompt = prompt =>
        {
            if (prompt.LibraryView is null) return false;
            concession = live.ConcedeAsync(live.Alice.Id);
            return true;
        };
        var owl = table.In(table.Alice, ZoneType.Hand, Owl);

        await table.RunAsync(table.InMain(() => LiveTable.Cast(owl)));

        Assert.NotNull(concession);
        await concession.WaitAsync(HangGuard.Bound);
        Assert.True(live.Alice.HasLost);
        Assert.True(table.Problems.Count == 0, string.Join(Environment.NewLine, table.Problems));
        Assert.Empty(reveals);
        Assert.DoesNotContain(moved, move => Hidden.Take(4).Contains(move.Card.Name) && move.ToZone == ZoneType.Hand);
    }

    private static async Task<string> Resume(GameSnapshot snapshot, int seats, Func<PromptDto, ChooseLibraryPickCommand> answer,
        string before)
    {
        var asked = new TaskCompletionSource<PromptDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        var next = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var replay = await GameFacade.FromSnapshot(snapshot, () => Position(seats).Facade,
            facade => facade.SubscribePrompts(prompt =>
            {
                if (prompt.LibraryView is not null) asked.TrySetResult(prompt);
                else if (asked.Task.IsCompleted && prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand)))
                    next.TrySetResult(Fingerprint(facade));
            })).WaitAsync(HangGuard.Bound);
        var question = await asked.Task.WaitAsync(HangGuard.Bound);
        Assert.Equal(before, Fingerprint(replay));
        Assert.Equal(Hidden.Take(4), question.LibraryView!.Select(card => card.Name));
        await replay.SubmitAsync(answer(question) with { PlayerId = question.PlayerId }).WaitAsync(HangGuard.Bound);
        return await next.Task.WaitAsync(HangGuard.Bound);
    }

    private static ChooseLibraryPickCommand Pick(PromptDto prompt) =>
        new(prompt.Candidates!.Single(card => card.Name == "Pacifism").InstanceId);

    private static string Fingerprint(GameFacade facade) =>
        StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount);

    private static LiveTable Position(int seats)
    {
        // Arrange the input to the seeded opening shuffle, so the opening hand leaves these exact cards to look at.
        // CR 103.8: the first player draws in multiplayer.
        string[] opening = [.. Enumerable.Repeat("Forest", seats == 2 ? 7 : 8), .. Hidden];
        var permutation = Enumerable.Range(0, opening.Length).ToArray();
        new GameRandom(Seed).Shuffle(permutation);
        var library = new string[opening.Length];
        for (var i = 0; i < opening.Length; i++) library[permutation[i]] = opening[i];

        var alice = new Seat(Hand: [Owl], Battlefield: ["Island", "Island", "Island", "Island"], Library: library, Wastes: 0);
        var table = seats == 2 ? LiveTable.Create(alice, new Seat()) : LiveTable.Create(alice, new Seat(), new Seat(), new Seat());
        table.KeepOpeningHands = true;
        table.Seed = Seed;
        return table;
    }
}
