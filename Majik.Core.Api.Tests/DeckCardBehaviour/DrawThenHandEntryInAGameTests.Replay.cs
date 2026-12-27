using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

public sealed partial class DrawThenHandEntryInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ARecordedChoiceCanReplayOrTakeAnotherAnswerIndependently(int seats)
    {
        const int seed = 352984521;
        LiveTable Position() => ChoicePosition(seats);
        static string Print(GameFacade game) => StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount);
        static ChoiceCommand Choose(PromptDto prompt, string label) =>
            new(prompt.ChoiceView!.Kind, [prompt.ChoiceOptions!.Single(option => option.Label == label).Id]);

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        using var live = table.Facade;
        GameSnapshot? saved = null;
        PromptDto? question = null;
        string? pending = null, resolved = null;
        table.ChoiceAnswer = prompt => IsChoice(live, prompt) ? Choose(prompt, "Forest") : null;
        table.Observe = prompt =>
        {
            if (saved is null && IsChoice(live, prompt))
            {
                question = prompt;
                pending = Print(live);
                saved = live.SaveSnapshot();
            }
            else if (saved is not null && prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand)))
                resolved ??= Print(live);
        };
        await table.RunAsync(table.InMain(() => LiveTable.Cast(table.In(table.Alice, ZoneType.Hand, Arex))));

        Assert.Empty(table.Problems);
        Assert.NotNull(saved);
        Assert.NotNull(resolved);
        Assert.NotEqual(pending, resolved);
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        foreach (var answer in new[] { "Forest", "Island" })
        {
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            var prompts = Channel.CreateUnbounded<PromptDto>();
            using var replay = await GameFacade.FromSnapshot(snapshot, () => Position().Facade,
                facade => facade.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
            Assert.Equal(pending, Print(replay));
            var choice = await Next();
            Assert.Equal(question!.PlayerId, choice.PlayerId);
            Assert.Equal(question.ChoiceOptions!.Select(option => (option.Id, option.Label)),
                choice.ChoiceOptions!.Select(option => (option.Id, option.Label)));
            var liveBefore = Print(live);
            await replay.SubmitAsync(Choose(choice, answer) with { PlayerId = choice.PlayerId }).WaitAsync(HangGuard.Bound);
            Assert.Contains(nameof(PassPriorityCommand), (await Next()).ExpectedKinds);
            if (answer == "Forest")
                Assert.Equal(resolved, Print(replay));
            else
            {
                Assert.NotEqual(resolved, Print(replay));
                Assert.Contains(replay.Alice.Zones.Hand.GetCards(), card => card.Name == "Forest");
                Assert.DoesNotContain(replay.Alice.Zones.Hand.GetCards(), card => card.Name == "Island");
            }
            Assert.Equal(liveBefore, Print(live));

            async Task<PromptDto> Next()
            {
                var prompt = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
                while (prompts.Reader.TryRead(out var later)) prompt = later;
                return prompt;
            }
        }
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task APlayerWhoConcedesBeforeOrDuringTheChoicePutsNoLands(int seats, bool during)
    {
        var table = ChoicePosition(seats);
        using var live = table.Facade;
        var land = table.In(table.Alice, ZoneType.Hand, "Forest");
        var entered = new List<CardMovedEvent>();
        live.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.Card == land && move.ToZone == ZoneType.Battlefield) entered.Add(move);
        });
        Task? concession = null;
        PromptDto? retired = null;
        table.CancelPrompt = prompt => ReferenceEquals(prompt, retired);
        table.Observe = prompt =>
        {
            if (concession is not null || prompt.PlayerId != table.Alice.Id) return;
            if (during ? !IsChoice(live, prompt) : live.LiveStack.Top is not TriggeredAbility) return;
            retired = prompt;
            concession = live.ConcedeAsync(table.Alice.Id);
        };

        await table.RunAsync(table.InMain(() => LiveTable.Cast(table.In(table.Alice, ZoneType.Hand, Arex))));

        Assert.Empty(table.Problems);
        Assert.NotNull(concession);
        await concession.WaitAsync(HangGuard.Bound);
        Assert.True(table.Alice.HasLost);
        Assert.Empty(entered);
    }

    private static LiveTable ChoicePosition(int seats)
    {
        var mine = new Seat(Hand: [Arex, "Forest", "Island"], Battlefield: ["Forest", "Island", "Wastes", "Wastes",
            "Wastes", "Wastes", "Wastes"], Library: [.. Enumerable.Repeat("Grizzly Bears", 16)]);
        var other = new Seat();
        var table = seats == 2 ? LiveTable.Create(mine, other) : LiveTable.Create(mine, other, other, other);
        table.KeepOpeningHands = true;
        return table;
    }

    private static bool IsChoice(GameFacade game, PromptDto prompt) => game.LiveStack.CurrentlyResolving is not null
        && prompt.ChoiceView is not null && prompt.ChoiceOptions?.Any(option => option.Label == "Forest") == true;
}
