using System.Text.Json;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class LookForSubtypeCreatureInAGameTests
{
    private static readonly string[] Hidden =
        ["Warship Flight Crew", "Goblin Piker", "Defense Force Aggressor", "Universal Automaton", "Nameless Inversion", "Plains", "Swamp"];

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task APrivateChoiceCanBeSavedAndReplayedOrAnsweredDifferently(int seats)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var table = Position(seats);
        using var live = table.Facade;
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
        var reveals = new List<CardRevealedEvent>();
        live.EventBus.Subscribe<CardRevealedEvent>(reveals.Add);

        GameSnapshot? saved = null;
        string? finished = null;
        table.LibraryPickAnswer = prompt =>
        {
            CheckPrompt(live, prompt);
            lock (otherViews)
                foreach (var seat in live.Seats.Skip(1))
                    otherViews.Add(JsonSerializer.Serialize(live.GetStateFor(seat.Id)));
            saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
            return Pick(prompt, take: true);
        };
        table.Observe = prompt =>
        {
            if (saved is not null && prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand)))
                finished ??= Fingerprint(live);
        };

        await table.RunAsync(table.InMain(() => Activation(table)), maxTurns: 1);

        Assert.Empty(table.Problems);
        Assert.NotNull(saved);
        Assert.NotNull(finished);
        Assert.Empty(reveals);
        lock (otherViews)
        {
            Assert.Contains(otherViews, view => view.Contains(Hidden[1], StringComparison.Ordinal));
            foreach (var name in Hidden.Where(name => name != Hidden[1]))
                Assert.All(otherViews, view => Assert.DoesNotContain(name, view, StringComparison.Ordinal));
        }

        Assert.Equal(finished, await Replay(saved, seats, take: true));
        Assert.NotEqual(finished, await Replay(saved, seats, take: false));
    }

    [Fact]
    public async Task APlayerLeavingDuringThePrivateChoicePutsNothingOntoTheBattlefield()
    {
        var table = Position(4);
        using var live = table.Facade;
        var moved = new List<CardMovedEvent>();
        live.EventBus.Subscribe<CardMovedEvent>(moved.Add);
        Task? departure = null;
        table.CancelPrompt = prompt =>
        {
            if (prompt.LibraryView is null) return false;
            departure = live.ConcedeAsync(table.Alice.Id);
            return true;
        };
        await table.RunAsync(table.InMain(() => Activation(table)), maxTurns: 1);

        Assert.Empty(table.Problems);
        Assert.NotNull(departure);
        await departure.WaitAsync(HangGuard.Bound);
        Assert.True(table.Alice.HasLost);
        Assert.DoesNotContain(moved, move => move.FromZone == ZoneType.Library && move.ToZone == ZoneType.Battlefield);
    }

    private static async Task<string> Replay(GameSnapshot snapshot, int seats, bool take)
    {
        var asked = new TaskCompletionSource<PromptDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        var next = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var restored = await GameFacade.FromSnapshot(snapshot, () => Position(seats).Facade,
            facade => facade.SubscribePrompts(prompt =>
            {
                if (prompt.LibraryView is not null) asked.TrySetResult(prompt);
                else if (asked.Task.IsCompleted && prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand)))
                    next.TrySetResult(Fingerprint(facade));
            })).WaitAsync(HangGuard.Bound);
        var question = await asked.Task.WaitAsync(HangGuard.Bound);
        CheckPrompt(restored, question);
        await restored.SubmitAsync(Pick(question, take) with { PlayerId = question.PlayerId }).WaitAsync(HangGuard.Bound);
        return await next.Task.WaitAsync(HangGuard.Bound);
    }

    private static void CheckPrompt(GameFacade facade, PromptDto prompt)
    {
        Assert.Equal(facade.Alice.Id, prompt.PlayerId);
        Assert.Equal(Hidden.Take(5), prompt.LibraryView!.Select(card => card.Name));
        Assert.Equal(Hidden.Take(4), prompt.Candidates!.Select(card => card.Name));
    }

    private static ChooseLibraryPickCommand Pick(PromptDto prompt, bool take) =>
        new(take ? prompt.Candidates!.Single(card => card.Name == Hidden[1]).InstanceId : null);

    private static string Fingerprint(GameFacade facade) =>
        StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount);

    private static LiveTable Position(int seats)
    {
        string[] opening = [.. Enumerable.Repeat("Forest", seats == 2 ? 7 : 8), .. Hidden];
        var indices = Enumerable.Range(0, opening.Length).ToArray();
        new GameRandom(Seed).Shuffle(indices);
        var library = new string[opening.Length];
        for (var i = 0; i < opening.Length; i++) library[indices[i]] = opening[i];
        var alice = new Seat(Battlefield: ["Mountain", "Ornithopter"], Library: library, Wastes: 0);
        var table = seats == 2 ? LiveTable.Create(alice, new Seat()) : LiveTable.Create(alice, new Seat(), new Seat(), new Seat());
        table.Seed = Seed;
        table.KeepOpeningHands = true;
        Install((Permanent)table.In(table.Alice, ZoneType.Battlefield, "Ornithopter"), Effect());
        return table;
    }

    private static ActivateAbilityCommand Activation(LiveTable table)
    {
        var source = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Ornithopter");
        return new ActivateAbilityCommand(source.InstanceId, Assert.Single(source.Abilities.OfType<Majik.Core.Abilities.ActivatedAbility>()).Id);
    }
}
