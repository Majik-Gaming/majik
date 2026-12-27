using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Definitions;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class ActivatedDrawThenHandEntryInAGameTests
{
    private const int Seed = 142026;

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheChoosingSeatCanReplayTheSaveWithTheSameOrADifferentAnswer(int seats)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var table = Position(seats);
        using var live = table.Facade;
        GameSnapshot? saved = null;
        PromptDto? original = null;
        string? pending = null, resolved = null;
        table.ChoiceAnswer = prompt => IsEntryChoice(prompt) ? Choose(prompt, "Island") : null;
        table.Observe = prompt =>
        {
            if (IsEntryChoice(prompt))
            {
                Assert.Equal(table.Alice.Id, prompt.PlayerId);
                original = prompt;
                pending = Fingerprint(live);
                saved = live.SaveSnapshot();
            }
            else if (saved is not null && prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand)))
                resolved ??= Fingerprint(live);
        };
        await table.RunAsync(table.InMain(() => StartDraw(table)));

        Assert.Empty(table.Problems);
        Assert.NotNull(pending);
        Assert.NotNull(resolved);
        Assert.NotNull(saved);
        Assert.NotNull(original);
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        var parent = Fingerprint(live);
        foreach (var answer in new string?[] { "Island", null })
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

            await replay.SubmitAsync(Choose(question, answer) with { PlayerId = question.PlayerId }).WaitAsync(HangGuard.Bound);
            Assert.Contains(nameof(PassPriorityCommand), (await Next()).ExpectedKinds);
            Assert.Equal(answer is not null, resolved == Fingerprint(replay));
            Assert.Equal(parent, Fingerprint(live));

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
        var island = table.In(table.Alice, ZoneType.Hand, "Island");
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
        await table.RunAsync(table.InMain(() => StartDraw(table)));

        Assert.Empty(table.Problems);
        Assert.NotNull(concession);
        await concession.WaitAsync(HangGuard.Bound);
        Assert.True(table.Alice.HasLost);
        Assert.NotEqual(ZoneType.Battlefield, island.Zone);
    }

    private static LiveTable Position(int seats)
    {
        var mine = new Seat(Hand: ["Island"], Battlefield: [Tube, "Forest", "Forest", "Forest", "Forest"]);
        var other = new Seat();
        var table = seats == 2 ? LiveTable.Create(mine, other) : LiveTable.Create(mine, other, other, other);
        table.Seed = Seed;
        table.KeepOpeningHands = true;
        return table;
    }

    private static ActivateAbilityCommand StartDraw(LiveTable table)
    {
        var tube = (Permanent)table.In(table.Alice, ZoneType.Battlefield, Tube);
        var draw = Ability(tube, effect => effect is EffectDef.Instructions);
        return new ActivateAbilityCommand(tube.InstanceId, draw.Id);
    }

    private static bool IsEntryChoice(PromptDto prompt) => prompt.Label == Single && prompt.ChoiceView is not null;

    private static ChoiceCommand Choose(PromptDto prompt, string? name) => new(prompt.ChoiceView!.Kind,
        name is null ? [] : [prompt.ChoiceOptions!.Single(option => option.Label == name).Id]);

    private static string Fingerprint(GameFacade game) => StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount);
}
