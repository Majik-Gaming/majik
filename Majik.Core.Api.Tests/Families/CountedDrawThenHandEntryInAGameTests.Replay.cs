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
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CountedDrawThenHandEntryInAGameTests
{
    private const int Seed = 42561;

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ThePrivateEntryDecisionReplaysAndCanTakeADifferentBranch(int seats)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var table = ReplayPosition(seats);
        using var live = table.Facade;
        GameSnapshot? choosing = null;
        PromptDto? original = null;
        string? fingerprint = null;
        table.Observe = prompt =>
        {
            if (choosing is not null && prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand)))
                fingerprint ??= Fingerprint(live);
        };
        table.ChoiceAnswer = prompt =>
        {
            if (!IsEntry(prompt)) return null;
            Assert.Equal(live.Alice.Id, prompt.PlayerId);
            Assert.Equal(1, prompt.ChoiceView!.Max);
            original = prompt;
            choosing = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()));
            return Pick(prompt, take: true);
        };
        await table.RunAsync(_ => null, maxTurns: 1);

        Assert.Empty(table.Problems);
        Assert.NotNull(original);
        Assert.NotNull(choosing);
        Assert.NotNull(fingerprint);
        Assert.Contains(live.Alice.Zones.Battlefield.CardsView, card => card.Name == "Island");

        foreach (var take in new[] { true, false })
        {
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
            var prompts = Channel.CreateUnbounded<PromptDto>();
            using var replay = await GameFacade.FromSnapshot(choosing, () => ReplayPosition(seats).Facade,
                facade => facade.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
            var prompt = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            while (prompts.Reader.TryRead(out var later)) prompt = later;
            Assert.True(IsEntry(prompt));
            Assert.Equal(original.PlayerId, prompt.PlayerId);
            Assert.Equal(original.ChoiceOptions!.Select(option => (option.Id, option.Label)),
                prompt.ChoiceOptions!.Select(option => (option.Id, option.Label)));
            await replay.SubmitAsync(Pick(prompt, take) with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            var next = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            Assert.Contains(nameof(PassPriorityCommand), next.ExpectedKinds);
            Assert.Equal(take, replay.Alice.Zones.Battlefield.CardsView.Any(card => card.Name == "Island"));
            Assert.Equal(take, fingerprint == Fingerprint(replay));
        }
        Assert.Contains(live.Alice.Zones.Battlefield.CardsView, card => card.Name == "Island");
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task ConcedingBeforeOrDuringThePrivateChoiceDoesNotPutALandIn(int seats, bool duringChoice)
    {
        var table = ReplayPosition(seats);
        using var live = table.Facade;
        var moved = new List<CardMovedEvent>();
        live.EventBus.Subscribe<CardMovedEvent>(moved.Add);
        Task? conceded = null;
        table.CancelPrompt = prompt =>
        {
            if (duringChoice ? !IsEntry(prompt) : live.LiveStack.Top is not TriggeredAbility) return false;
            conceded = live.ConcedeAsync(table.Alice.Id);
            return true;
        };
        await table.RunAsync(_ => null, maxTurns: 1);

        Assert.Empty(table.Problems);
        Assert.NotNull(conceded);
        await conceded.WaitAsync(HangGuard.Bound);
        Assert.True(table.Alice.HasLost);
        Assert.DoesNotContain(moved, move => move.FromZone == ZoneType.Hand && move.ToZone == ZoneType.Battlefield);
    }

    private static LiveTable ReplayPosition(int seats)
    {
        var alice = new Seat(Battlefield: [Communicator, Combadge, "Grizzly Bears", "Goblin Piker", "Reliquary Tower"],
            Library: Enumerable.Repeat("Island", 12).ToArray(), Wastes: 0);
        var table = seats == 2 ? LiveTable.Create(alice, new Seat())
            : LiveTable.Create(alice, new Seat(), new Seat(), new Seat());
        table.Seed = Seed;
        table.KeepOpeningHands = true;
        var host = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears");
        var other = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Goblin Piker");
        using var scope = table.Facade.Game.EnterScope();
        ((Permanent)table.In(table.Alice, ZoneType.Battlefield, Communicator)).AttachTo(host);
        ((Permanent)table.In(table.Alice, ZoneType.Battlefield, Combadge)).AttachTo(other);
        table.AttackAnswer = _ => new DeclareAttackersCommand([new AttackerDeclarationDto(host.InstanceId, table.Bob.Id)]);
        return table;
    }

    private static bool IsEntry(PromptDto prompt) => prompt.ChoiceView is { Kind: "PickN" }
        && prompt.Label?.StartsWith("You may put up to ", StringComparison.Ordinal) == true
        && prompt.ChoiceOptions?.Any(option => option.Label == "Island") == true;

    private static ChoiceCommand Pick(PromptDto prompt, bool take) =>
        new(prompt.ChoiceView!.Kind, take ? [prompt.ChoiceOptions!.First(option => option.Label == "Island").Id] : []);

    private static string Fingerprint(GameFacade facade) =>
        StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount);
}
