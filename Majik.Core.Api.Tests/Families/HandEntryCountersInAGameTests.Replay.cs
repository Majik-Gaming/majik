using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Game;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class HandEntryCountersInAGameTests
{
    private const int Seed = 152026;
    private const string Entrant = "Stonecoil Serpent";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AReplayAtThePrivateChoiceCanTakeOrDeclineIndependently(int seats)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var table = Position(seats);
        using var live = table.Facade;
        GameSnapshot? saved = null;
        PromptDto? original = null;
        string? pending = null, resolved = null;
        table.ChoiceAnswer = prompt => IsEntryChoice(prompt) ? Answer(prompt, true) : null;
        table.Observe = prompt =>
        {
            if (IsEntryChoice(prompt))
            {
                original = prompt;
                Assert.Equal(table.Alice.Id, prompt.PlayerId);
                Assert.Equal(Entrant, Assert.Single(prompt.ChoiceOptions!).Label);
                pending = Fingerprint(live);
                saved = live.SaveSnapshot();
            }
            else if (saved is not null && prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand)))
                resolved ??= Fingerprint(live);
        };
        await table.RunAsync(table.InMain(() => StartScott(table)));

        Assert.Empty(table.Problems);
        Assert.NotNull(original);
        Assert.NotNull(saved);
        Assert.NotNull(resolved);
        var parent = Fingerprint(live);
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        foreach (var accept in new[] { true, false })
        {
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
            var prompts = Channel.CreateUnbounded<PromptDto>();
            using var replay = await GameFacade.FromSnapshot(snapshot, () => Position(seats).Facade,
                facade => facade.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
            Assert.Equal(pending, Fingerprint(replay));
            var question = await Next();
            Assert.Equal(original.PlayerId, question.PlayerId);
            Assert.Equal(original.Label, question.Label);
            Assert.Equal(original.ChoiceOptions!.Select(option => (option.Id, option.Label)),
                question.ChoiceOptions!.Select(option => (option.Id, option.Label)));

            await replay.SubmitAsync(Answer(question, accept) with { PlayerId = question.PlayerId }).WaitAsync(HangGuard.Bound);
            Assert.Contains(nameof(PassPriorityCommand), (await Next()).ExpectedKinds);
            Assert.Equal(accept, resolved == Fingerprint(replay));
            Assert.Equal(parent, Fingerprint(live));
            var zone = accept ? ZoneType.Battlefield : ZoneType.Hand;
            var card = Assert.IsAssignableFrom<Permanent>(Assert.Single(replay.Alice.Zones.GetZone(zone).CardsView, c => c.Name == Entrant));
            Assert.Equal(accept ? 2 : 0, card.Counters.Count(CounterType.PlusOnePlusOne));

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
    public async Task TheControllerCanLeaveBeforeOrDuringTheChoice(int seats, bool during)
    {
        var table = Position(seats);
        using var live = table.Facade;
        var held = table.In(table.Alice, ZoneType.Hand, Entrant);
        Task? concession = null;
        PromptDto? retired = null;
        table.CancelPrompt = prompt => ReferenceEquals(retired, prompt);
        table.Observe = prompt =>
        {
            if (concession is not null || prompt.PlayerId != table.Alice.Id) return;
            if (during ? !IsEntryChoice(prompt) : live.LiveStack.Top is not StackActivation) return;
            retired = prompt;
            concession = live.ConcedeAsync(table.Alice.Id);
        };
        await table.RunAsync(table.InMain(() => StartScott(table)));

        Assert.Empty(table.Problems);
        Assert.NotNull(concession);
        await concession.WaitAsync(HangGuard.Bound);
        Assert.True(table.Alice.HasLost);
        Assert.NotEqual(ZoneType.Battlefield, held.Zone);
    }

    private static LiveTable Position(int seats)
    {
        var mine = new Seat(Hand: [Entrant, "Sol Ring"], Battlefield: [Scott, "Island", "Forest", "Forest", "Forest", "Forest", "Forest"]);
        var other = new Seat();
        var table = seats == 2 ? LiveTable.Create(mine, other) : LiveTable.Create(mine, other, other, other);
        table.Seed = Seed;
        table.KeepOpeningHands = true;
        return table;
    }

    private static ActivateAbilityCommand StartScott(LiveTable table)
    {
        var source = (Permanent)table.In(table.Alice, ZoneType.Battlefield, Scott);
        return new ActivateAbilityCommand(source.InstanceId, Ability(source).Id);
    }

    private static bool IsEntryChoice(PromptDto prompt) =>
        prompt.Label == SliceInfo.Sentence(Qualified) + ", or choose none" && prompt.ChoiceView is not null;

    private static ChoiceCommand Answer(PromptDto prompt, bool accept) =>
        new(prompt.ChoiceView!.Kind, accept ? [Assert.Single(prompt.ChoiceOptions!).Id] : []);

    private static string Fingerprint(GameFacade game) => StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount);
}
