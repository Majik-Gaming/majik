using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class MillHandPromptTests
{
    private const string Harvest = "Wasteful Harvest";

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ThePublicBatchCanBeSavedAndReplayedWithoutMillingAgain(bool hit)
    {
        const int seed = 7031;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position(4, hit);
        using var live = table.Facade;
        table.KeepOpeningHands = true;
        var events = Track(live);
        var old = table.In(table.Alice, ZoneType.Graveyard, "Memnite");
        var secret = table.In(table.Bob, ZoneType.Hand, "Lightning Bolt");
        GameSnapshot? saved = null;
        string? fingerprint = null;
        string? resolved = null;
        PromptDto? original = null;
        table.Observe = prompt =>
        {
            if (prompt.RevealView is { } view && saved is null)
            {
                Assert.Equal(table.Alice.Id, prompt.PlayerId);
                Assert.Equal(5, view.Revealed.Count);
                Assert.True(view.Optional);
                Assert.Equal(hit ? 5 : 0, view.EligibleInstanceIds.Count);
                Assert.DoesNotContain(old.InstanceId, view.EligibleInstanceIds);
                Assert.DoesNotContain(secret.InstanceId, view.EligibleInstanceIds);
                var opponent = live.GetStateFor(table.Bob.Id)!.Players.Single(player => player.Id == table.Alice.Id);
                Assert.All(view.Revealed, card => Assert.Contains(opponent.Graveyard.Cards, publicCard => publicCard.InstanceId == card.InstanceId));
                Assert.DoesNotContain(opponent.Hand.Cards, card => card.Name == Harvest);
                saved = live.SaveSnapshot();
                fingerprint = Fingerprint(live);
                original = prompt;
            }
            else if (saved is not null && prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand)))
                resolved ??= Fingerprint(live);
        };
        table.RevealAnswer = Pick;
        await table.RunAsync(table.InMain(() => LiveTable.Cast(table.In(table.Alice, ZoneType.Hand, Harvest))));

        Assert.Empty(table.Problems);
        Assert.NotNull(saved);
        Assert.NotNull(original);
        Assert.NotNull(resolved);
        Assert.Equal(hit ? 1 : 0, events.Count);

        var copy = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        var replay = await Restore(keep: true);
        Assert.Equal(resolved, replay.Fingerprint);
        Assert.Equal(events, replay.Events);
        var fork = await Restore(keep: false);
        if (hit) Assert.NotEqual(resolved, fork.Fingerprint);
        else Assert.Equal(resolved, fork.Fingerprint);
        Assert.Empty(fork.Events);

        async Task<(string Fingerprint, List<Guid> Events)> Restore(bool keep)
        {
            var prompts = Channel.CreateUnbounded<PromptDto>();
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            using var replay = await GameFacade.FromSnapshot(copy, () => Position(4, hit).Facade,
                facade => facade.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
            var replayed = Track(replay);
            Assert.Equal(fingerprint, Fingerprint(replay));
            var ask = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            while (prompts.Reader.TryRead(out var later)) ask = later;
            Assert.Equal(original.RevealView!.Revealed.Select(card => card.InstanceId),
                ask.RevealView!.Revealed.Select(card => card.InstanceId));
            var answer = keep ? Pick(ask) : new ChooseFromRevealedCommand(null);
            await replay.SubmitAsync(answer with { PlayerId = ask.PlayerId }).WaitAsync(HangGuard.Bound);

            var after = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            Assert.Contains(nameof(PassPriorityCommand), after.ExpectedKinds);
            return (Fingerprint(replay), replayed);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASeatCanConcedeWhileTheMillChoiceIsWaiting(bool controllerLeaves)
    {
        var table = Position(3);
        using var live = table.Facade;
        var leaving = controllerLeaves ? table.Alice : table.Carol;
        var events = Track(live);
        Task? concession = null;
        PromptDto? retired = null;
        table.CancelPrompt = prompt => ReferenceEquals(prompt, retired);
        table.RevealAnswer = Pick;
        table.Observe = prompt =>
        {
            if (prompt.RevealView is null || concession is not null) return;
            retired = prompt;
            concession = live.ConcedeAsync(leaving.Id);
        };
        await table.RunAsync(table.InMain(() => LiveTable.Cast(table.In(table.Alice, ZoneType.Hand, Harvest))));

        Assert.Empty(table.Problems);
        Assert.NotNull(concession);
        await concession.WaitAsync(HangGuard.Bound);
        Assert.True(leaving.HasLost);
        Assert.Equal(controllerLeaves ? 0 : 1, events.Count);
    }

    [Fact]
    public async Task UnsealOffersZeroToTwoOnlyToItsCaster()
    {
        const string spell = "Unseal the Necropolis";
        var table = LiveTable.Create(new Seat(Hand: [spell], Battlefield: ["Swamp", "Swamp", "Swamp"],
            Graveyard: ["Memnite", "Hill Giant", "Grizzly Bears"]), new Seat(), new Seat(), new Seat());
        using var live = table.Facade;
        var questions = 0;
        table.ChoiceAnswer = ask =>
        {
            if (ask.ChoiceView is not { Kind: "PickN" } choice) return null;
            questions++;
            Assert.Equal(table.Alice.Id, ask.PlayerId);
            Assert.Equal(0, choice.Min);
            Assert.Equal(2, choice.Max);
            Assert.Equal(3, ask.ChoiceOptions!.Count);
            return new ChoiceCommand(choice.Kind, []);
        };
        await table.RunAsync(table.InMain(() => LiveTable.Cast(table.In(table.Alice, ZoneType.Hand, spell))));
        Assert.Empty(table.Problems);
        Assert.Equal(1, questions);
    }

    private static LiveTable Position(int seats, bool hit = true)
    {
        var alice = new Seat(Hand: [Harvest], Battlefield: ["Forest", "Forest", "Forest"], Graveyard: ["Memnite"],
            Library: Enumerable.Repeat(hit ? "Grizzly Bears" : "Lightning Bolt", 20).ToArray(), Wastes: 0);
        var bob = new Seat(Hand: ["Lightning Bolt"]);
        return seats == 3 ? LiveTable.Create(alice, bob, new Seat()) : LiveTable.Create(alice, bob, new Seat(), new Seat());
    }

    private static GameCommand Pick(PromptDto prompt) =>
        new ChooseFromRevealedCommand(prompt.RevealView!.EligibleInstanceIds is { Count: > 0 } options ? options.First() : null);

    private static string Fingerprint(GameFacade game) =>
        StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount);

    private static List<Guid> Track(GameFacade game)
    {
        var events = new List<Guid>();
        game.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.FromZone == ZoneType.Graveyard && move.ToZone == ZoneType.Hand)
                events.Add(move.Card.InstanceId);
        });
        return events;
    }
}
