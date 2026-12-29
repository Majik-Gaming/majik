using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class LifeRecipientGames
{
    [Fact]
    public async Task AReplayedLifeOfferKeepsItsSeatAndItsChoice()
    {
        const int seed = 487;
        const string source = "Soul's Attendant";
        const string entrant = "Grizzly Bears";
        static LiveTable Position()
        {
            var table = LiveTable.Create(new Seat(Hand: [entrant], Battlefield: [source, "Forest", "Forest"]),
                new Seat(), new Seat(), new Seat());
            table.KeepOpeningHands = true;
            table.YesNoAnswer = false;
            return table;
        }

        static bool Offer(PromptDto prompt) => prompt.YesNoView?.SourceCardName == source;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        using var original = table.Facade;
        var bears = table.In(table.Alice, ZoneType.Hand, entrant);
        GameSnapshot? saved = null;
        PromptDto? shown = null;
        string? waiting = null;
        table.Observe = prompt =>
        {
            if (!Offer(prompt) || saved is not null) return;
            Assert.Equal(original.Alice.Id, prompt.PlayerId);
            shown = prompt;
            waiting = StateFingerprint.Of(original.Seats, original.LiveStack, original.Triggers.PendingCount);
            saved = original.SaveSnapshot();
        };
        await table.RunAsync(table.InMain(() => LiveTable.Cast(bears)));
        Assert.Empty(table.Problems);
        Assert.NotNull(saved);
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;

        var outcomes = new Dictionary<bool, string>();
        foreach (var accept in new[] { false, true, true, false })
        {
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            var prompts = Channel.CreateUnbounded<PromptDto>();
            var changes = new List<LifeChangedEvent>();
            using var branch = await GameFacade.FromSnapshot(snapshot, () => Position().Facade, facade =>
            {
                facade.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
                facade.EventBus.Subscribe<LifeChangedEvent>(changes.Add);
            }).WaitAsync(HangGuard.Bound);
            PromptDto offer;
            do { offer = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound); } while (!Offer(offer));
            Assert.Equal(shown!.PlayerId, offer.PlayerId);
            Assert.Equal(shown.YesNoView, offer.YesNoView);
            Assert.Equal(waiting, StateFingerprint.Of(branch.Seats, branch.LiveStack, branch.Triggers.PendingCount));

            changes.Clear();
            var before = branch.Alice.LifeTotal;
            await branch.SubmitAsync(new ChooseYesNoCommand(accept) { PlayerId = offer.PlayerId }).WaitAsync(HangGuard.Bound);
            PromptDto next;
            do { next = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound); }
            while (!next.ExpectedKinds.Contains(nameof(PassPriorityCommand)));
            Assert.Equal(before + (accept ? 1 : 0), branch.Alice.LifeTotal);
            if (accept) Assert.Same(branch.Alice, Assert.Single(changes).Player);
            else Assert.Empty(changes);

            var after = StateFingerprint.Of(branch.Seats, branch.LiveStack, branch.Triggers.PendingCount);
            if (outcomes.TryGetValue(accept, out var previous)) Assert.Equal(previous, after);
            else outcomes.Add(accept, after);
        }
    }
}
