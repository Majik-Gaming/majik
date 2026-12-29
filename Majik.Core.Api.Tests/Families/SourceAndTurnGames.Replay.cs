using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SourceAndTurnGames
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SavingAtAnUntapChoiceReplaysItsEventAndState(bool accept)
    {
        const int seed = 935;
        const string name = "Cinder Pyromancer";
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        using var live = table.Facade;
        var source = (Permanent)table.In(table.Alice, ZoneType.Battlefield, name);
        table.PreferTargets.Add(table.Bob.Id);
        table.YesNoAnswer = accept;
        GameSnapshot? saved = null;
        PromptDto? question = null;
        string? after = null;
        table.Observe = prompt =>
        {
            if (IsUntap(prompt) && saved is null)
            {
                Assert.True(source.IsTapped);
                question = prompt;
                saved = live.SaveSnapshot();
            }
            else if (saved is not null && prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand)) && after is null)
            {
                Assert.Equal(!accept, source.IsTapped);
                after = StateFingerprint.Of(live.Seats, live.LiveStack, live.Triggers.PendingCount);
            }
        };
        await table.RunAsync(table.InMain(
            () => new ActivateAbilityCommand(source.InstanceId, Assert.Single(source.Abilities.OfType<ActivatedAbility>()).Id),
            () => LiveTable.Cast(table.In(table.Alice, ZoneType.Hand, "Shock"))), maxTurns: 1);
        Assert.Empty(table.Problems);
        Assert.NotNull(saved);
        Assert.NotNull(after);

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(
            JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!,
            () => Position().Facade, f => f.SubscribePrompts(p => prompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var restored = await ReadUntil(IsUntap);
        Assert.Equal(question!.PlayerId, restored.PlayerId);
        Assert.Equal(question.YesNoView, restored.YesNoView);
        var untaps = new List<PermanentUntappedEvent>();
        replay.EventBus.Subscribe<PermanentUntappedEvent>(untaps.Add);
        await replay.SubmitAsync(new ChooseYesNoCommand(accept) { PlayerId = restored.PlayerId }).WaitAsync(HangGuard.Bound);
        await ReadUntil(prompt => prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand)));
        Assert.Equal(accept ? 1 : 0, untaps.Count);
        Assert.Equal(after, StateFingerprint.Of(replay.Seats, replay.LiveStack, replay.Triggers.PendingCount));

        async Task<PromptDto> ReadUntil(Func<PromptDto, bool> matches)
        {
            while (true)
            {
                var prompt = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
                if (matches(prompt)) return prompt;
            }
        }

        static bool IsUntap(PromptDto prompt) => prompt.YesNoView?.Question.Contains("untap this creature", StringComparison.Ordinal) == true;
        static LiveTable Position() => LiveTable.Create(
            new Seat(Hand: ["Shock"], Battlefield: [name, "Mountain"]), new Seat(), new Seat(), new Seat());
    }
}
