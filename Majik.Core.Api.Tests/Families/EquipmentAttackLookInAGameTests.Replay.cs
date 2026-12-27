using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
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

public sealed partial class EquipmentAttackLookInAGameTests
{
    private static readonly string[] LookedAt =
        [Reward, "Ambassador Oak", "Island", "Mountain", "Plains", "Swamp"];

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheAttackStackAndPrivateChoiceCanBothBeSavedAndForked(int seats)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var table = ReplayPosition(seats);
        using var live = table.Facade;
        GameSnapshot? stacked = null;
        GameSnapshot? choosing = null;
        PromptDto? originalChoice = null;
        string? expected = null;
        table.Observe = prompt =>
        {
            if (stacked is null && live.LiveStack.Top is TriggeredAbility)
                stacked = RoundTrip(live.SaveSnapshot());
            if (choosing is not null && prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand)))
                expected ??= Fingerprint(live);
        };
        table.LibraryPickAnswer = prompt =>
        {
            Assert.Equal(live.Alice.Id, prompt.PlayerId);
            Assert.Equal(LookedAt.Take(5), prompt.LibraryView!.Select(card => card.Name));
            Assert.Equal(LookedAt.Take(2), prompt.Candidates!.Select(card => card.Name));
            originalChoice = prompt;
            choosing = RoundTrip(live.SaveSnapshot());
            return Pick(prompt, take: true);
        };
        await table.RunAsync(table.InMain(() => EquipForReplay(table)), maxTurns: 1);

        Assert.Empty(table.Problems);
        Assert.NotNull(stacked);
        Assert.NotNull(choosing);
        Assert.NotNull(originalChoice);
        Assert.NotNull(expected);
        Assert.Contains(live.Alice.Zones.Battlefield.CardsView, card => card.Name == Reward);

        foreach (var save in new[] { stacked, choosing })
        foreach (var take in new[] { true, false })
        {
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
            var prompts = Channel.CreateUnbounded<PromptDto>();
            using var replay = await GameFacade.FromSnapshot(save, () => ReplayPosition(seats).Facade,
                facade => facade.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
            var prompt = await Next(prompts);
            while (prompts.Reader.TryRead(out var later)) prompt = later;
            while (prompt.LibraryView is null)
            {
                Assert.IsType<TriggeredAbility>(replay.LiveStack.Top);
                await Submit(replay, prompt, new PassPriorityCommand());
                prompt = await Next(prompts);
            }
            Assert.Equal(originalChoice.PlayerId, prompt.PlayerId);
            Assert.Equal(originalChoice.LibraryView!.Select(card => card.InstanceId),
                prompt.LibraryView.Select(card => card.InstanceId));
            Assert.Equal(originalChoice.Candidates!.Select(card => card.InstanceId),
                prompt.Candidates!.Select(card => card.InstanceId));
            await Submit(replay, prompt, Pick(prompt, take));
            Assert.Contains(nameof(PassPriorityCommand), (await Next(prompts)).ExpectedKinds);
            Assert.Equal(take, replay.Alice.Zones.Battlefield.CardsView.Any(card => card.Name == Reward));
            if (take) Assert.Equal(expected, Fingerprint(replay));
            else Assert.NotEqual(expected, Fingerprint(replay));
        }
        Assert.Contains(live.Alice.Zones.Battlefield.CardsView, card => card.Name == Reward);
    }

    [Fact]
    public async Task ConcedingDuringTheAttackLookDoesNotMoveACreature()
    {
        var table = ReplayPosition(4);
        using var live = table.Facade;
        var moved = new List<CardMovedEvent>();
        live.EventBus.Subscribe<CardMovedEvent>(moved.Add);
        Task? conceded = null;
        table.CancelPrompt = prompt =>
        {
            if (prompt.LibraryView is null) return false;
            conceded = live.ConcedeAsync(table.Alice.Id);
            return true;
        };
        await table.RunAsync(table.InMain(() => EquipForReplay(table)), maxTurns: 1);

        Assert.Empty(table.Problems);
        Assert.NotNull(conceded);
        await conceded.WaitAsync(HangGuard.Bound);
        Assert.True(table.Alice.HasLost);
        Assert.DoesNotContain(moved, move => move.FromZone == ZoneType.Library && move.ToZone == ZoneType.Battlefield);
    }

    private static LiveTable ReplayPosition(int seats)
    {
        var desired = Enumerable.Repeat("Forest", seats == 2 ? 7 : 8).Concat(LookedAt).ToArray();
        var indices = Enumerable.Range(0, desired.Length).ToArray();
        new GameRandom(Seed).Shuffle(indices);
        var library = new string[desired.Length];
        for (var i = 0; i < desired.Length; i++) library[indices[i]] = desired[i];
        var alice = new Seat(Battlefield: [Sword, "Grizzly Bears", "Wastes", "Wastes"], Library: library, Wastes: 0);
        var table = seats == 2 ? LiveTable.Create(alice, new Seat())
            : LiveTable.Create(alice, new Seat(), new Seat(), new Seat());
        table.Seed = Seed;
        table.KeepOpeningHands = true;
        var host = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears");
        table.PreferTargets.Add(host.InstanceId);
        table.AttackAnswer = _ => new DeclareAttackersCommand([new AttackerDeclarationDto(host.InstanceId, table.Bob.Id)]);
        return table;
    }

    private static ActivateAbilityCommand EquipForReplay(LiveTable table)
    {
        var sword = (Permanent)table.In(table.Alice, ZoneType.Battlefield, Sword);
        return new ActivateAbilityCommand(sword.InstanceId, Assert.Single(sword.Abilities.OfType<EquipActivatedAbility>()).Id);
    }

    private static ChooseLibraryPickCommand Pick(PromptDto prompt, bool take) =>
        new(take ? prompt.Candidates!.Single(card => card.Name == Reward).InstanceId : null);

    private static string Fingerprint(GameFacade facade) =>
        StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount);

    private static GameSnapshot RoundTrip(GameSnapshot snapshot) =>
        JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(snapshot))!;

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static Task Submit(GameFacade game, PromptDto prompt, GameCommand command) =>
        game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
}
