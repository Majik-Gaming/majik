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

public sealed partial class OptionalTopRevealInAGameTests
{
    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task SaveAtEitherQuestionAndReplayOrChooseACounterBranch(int seats, bool atReveal)
    {
        const int seed = 91402;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        using var live = table.Facade;
        var source = (Creature)table.In(table.Alice, ZoneType.Battlefield, Torres);
        GameSnapshot? saved = null;
        PromptDto? savedPrompt = null;
        string? atSave = null;
        string? resolved = null;
        var revealed = ObserveReveals(live);

        table.Observe = prompt =>
        {
            if (saved is null && live.LiveStack.CurrentlyResolving is StackActivation
                && (atReveal ? IsReveal(prompt) : prompt.SurveilView is not null))
            {
                savedPrompt = prompt;
                atSave = Print(live);
                saved = live.SaveSnapshot();
            }
            else if (saved is not null && prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand)))
                resolved ??= Print(live);
        };

        await table.RunAsync(table.InMain(() => new ActivateAbilityCommand(source.InstanceId, Ability(source).Id)));
        Assert.Empty(table.Problems);
        Assert.NotNull(saved);
        Assert.NotNull(savedPrompt);
        Assert.NotNull(resolved);
        var liveReveal = Assert.Single(revealed);
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;

        bool?[] answers = seats == 4 ? [true, false, null] : [true, false];
        foreach (var accept in answers)
        {
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            var prompts = Channel.CreateUnbounded<PromptDto>();
            using var restored = await GameFacade.FromSnapshot(snapshot, () => Position().Facade,
                game => game.SubscribePrompts(p => prompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
            var replayed = ObserveReveals(restored);
            Assert.Equal(atSave, Print(restored));
            var prompt = await Next();
            Assert.Equal(savedPrompt.PlayerId, prompt.PlayerId);
            Assert.Equal(savedPrompt.ExpectedKinds, prompt.ExpectedKinds);
            Assert.Equal(savedPrompt.SurveilView?.Select(c => c.InstanceId), prompt.SurveilView?.Select(c => c.InstanceId));
            if (accept is null)
            {
                await restored.ConcedeAsync(prompt.PlayerId).WaitAsync(HangGuard.Bound);
                Assert.True(restored.Alice.HasLost);
                Assert.Empty(replayed);
                Assert.NotEqual(restored.Alice.Id, (await Next()).PlayerId);
                continue;
            }
            if (prompt.SurveilView is { } peeked)
            {
                await restored.SubmitAsync(new ChooseSurveilCommand([], peeked.Select(c => c.InstanceId).ToArray())
                    { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
                prompt = await Next();
            }

            Assert.True(IsReveal(prompt));
            Assert.Null(prompt.SurveilView);
            Assert.Null(prompt.LibraryView);
            await restored.SubmitAsync(new ChooseYesNoCommand(accept.Value) { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            Assert.Contains(nameof(PassPriorityCommand), (await Next()).ExpectedKinds);

            var replaySource = Assert.IsAssignableFrom<Permanent>(
                restored.Alice.Zones.Battlefield.CardsView.Single(c => c.InstanceId == source.InstanceId));
            Assert.Equal(accept.Value ? 0 : 2, Counters(replaySource));
            if (accept.Value)
            {
                Assert.Equal(resolved, Print(restored));
                Assert.Equal(liveReveal, Assert.Single(replayed));
            }
            else Assert.Empty(replayed);

            async Task<PromptDto> Next()
            {
                var next = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
                while (prompts.Reader.TryRead(out var later)) next = later;
                return next;
            }
        }

        LiveTable Position()
        {
            var alice = new Seat(Battlefield: [Torres, "Island", "Mountain"],
                Library: Enumerable.Repeat("Ornithopter", 24).ToArray(), Wastes: 0);
            var bob = new Seat();
            var game = seats == 2 ? LiveTable.Create(alice, bob) : LiveTable.Create(alice, bob, new Seat(), new Seat());
            game.Seed = seed;
            game.KeepOpeningHands = true;
            return game;
        }

        static bool IsReveal(PromptDto p) => p.YesNoView?.Question == "Reveal the top card of your library?";

        static string Print(GameFacade game) =>
            StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);

        static List<Guid> ObserveReveals(GameFacade game)
        {
            var reveals = new List<Guid>();
            game.EventBus.Subscribe<CardRevealedEvent>(e =>
            {
                if (e.Viewers is null && game.LiveStack.CurrentlyResolving is StackActivation) reveals.Add(e.Card.InstanceId);
            });
            return reveals;
        }
    }
}
