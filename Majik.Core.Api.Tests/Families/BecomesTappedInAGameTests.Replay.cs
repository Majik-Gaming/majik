using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Events;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Game;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class BecomesTappedInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ASavedExploreChoiceReplaysWithEitherAnswer(int seats)
    {
        const int seed = 352986048;
        const string revealed = "Grizzly Bears";
        const string vehicle = "Sleek Schooner";
        LiveTable Position()
        {
            var alice = new Seat(Battlefield: [Sulu, vehicle], Library: [.. Enumerable.Repeat(revealed, 20)], Wastes: 0);
            var table = seats == 2 ? LiveTable.Create(alice, new Seat()) : LiveTable.Create(alice, new Seat(), new Seat(), new Seat());
            table.Seed = seed;
            table.KeepOpeningHands = true;
            return table;
        }

        static string Print(GameFacade facade) => StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount);
        static bool IsExplore(PromptDto prompt) => prompt.ChoiceView?.Kind == "YesNo" && prompt.Label?.Contains(revealed, StringComparison.Ordinal) == true;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        using var live = table.Facade;
        var vessel = table.In(table.Alice, ZoneType.Battlefield, vehicle);
        var sulu = table.In(table.Alice, ZoneType.Battlefield, Sulu);
        var crew = Assert.Single(vessel.Abilities.OfType<ActivatedAbility>());
        table.ChoiceAnswer = prompt => prompt.ChoiceOptions?.Any(option => option.Id == sulu.InstanceId) == true
            ? new ChoiceCommand(prompt.ChoiceView!.Kind, [sulu.InstanceId]) : null;

        GameSnapshot? saved = null;
        PromptDto? question = null;
        string? before = null, after = null;
        var events = new List<CreatureExploredEvent>();
        live.EventBus.Subscribe<CreatureExploredEvent>(events.Add);
        var publicReveals = new List<CardRevealedEvent>();
        live.EventBus.Subscribe<CardRevealedEvent>(e =>
        {
            if (e.Card.Name == revealed) publicReveals.Add(e);
        });
        table.Observe = prompt =>
        {
            if (saved is null && IsExplore(prompt))
            {
                Assert.Equal(1, ((Permanent)sulu).Counters.Count(CounterType.PlusOnePlusOne));
                question = prompt;
                before = Print(live);
                saved = live.SaveSnapshot();
            }
            else if (saved is not null && prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand)))
                after ??= Print(live);
        };
        await table.RunAsync(table.InMain(() => new ActivateAbilityCommand(vessel.InstanceId, crew.Id)));
        Assert.Empty(table.Problems);
        Assert.NotNull(saved);
        Assert.NotNull(after);
        Assert.Null(Assert.Single(publicReveals).Viewers);
        var explored = Assert.Single(events);
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;

        foreach (var keep in new bool?[] { true, false, null })
        {
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            var prompts = Channel.CreateUnbounded<PromptDto>();
            using var replay = await GameFacade.FromSnapshot(snapshot, () => Position().Facade,
                facade => facade.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
            var choice = await Next(IsExplore);
            Assert.Equal(before, Print(replay));
            Assert.Equal(question!.PlayerId, choice.PlayerId);
            Assert.Equal(question.Label, choice.Label);
            var replayEvents = new List<CreatureExploredEvent>();
            replay.EventBus.Subscribe<CreatureExploredEvent>(replayEvents.Add);
            var parent = Print(live);
            if (keep is null)
            {
                await replay.ConcedeAsync(choice.PlayerId).WaitAsync(HangGuard.Bound);
                Assert.True(replay.Alice.HasLost);
                Assert.Equal(parent, Print(live));
                continue;
            }

            await replay.SubmitAsync(new ChoiceCommand(choice.ChoiceView!.Kind, [], YesNo: keep.Value) { PlayerId = choice.PlayerId }).WaitAsync(HangGuard.Bound);
            await Next(prompt => prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand)));
            var action = Assert.Single(replayEvents);
            Assert.Equal(explored.ExploredObject, action.ExploredObject);
            Assert.Equal(explored.RevealedCard?.InstanceId, action.RevealedCard?.InstanceId);
            if (keep.Value) Assert.Equal(after, Print(replay));
            else
            {
                Assert.NotEqual(after, Print(replay));
                Assert.Contains(replay.Alice.Zones.Graveyard.CardsView, card => card.Name == revealed);
            }

            Assert.Equal(parent, Print(live));

            async Task<PromptDto> Next(Func<PromptDto, bool> matches)
            {
                while (true)
                {
                    var prompt = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
                    if (matches(prompt)) return prompt;
                }
            }
        }
    }
}
