using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class PairedDrawInAGameTests
{
    private const int ReplaySeed = 348967017;

    [Fact]
    public async Task ATargetedDrawChoiceCanBeSavedAndReplayedWithTheSameOrADifferentAnswer()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(ReplaySeed));
        var table = ReplayTable();
        using var live = table.Facade;
        GameSnapshot? saved = null;
        string? resolved = null;
        var events = new List<(Guid Player, Guid Card)>();
        table.Observe = prompt =>
        {
            if (IsDredge(prompt) && saved is null)
            {
                Assert.Equal(live.Seats[^1].Id, prompt.PlayerId);
                saved = live.SaveSnapshot();
                live.EventBus.Subscribe<CardDrawnEvent>(draw => events.Add((draw.Player.Id, draw.Card.InstanceId)));
            }
            else if (saved is not null && prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand)))
                resolved ??= Fingerprint(live);
        };
        await table.RunAsync(table.InMain(() => ActivateRiker(table)));

        Assert.Empty(table.Problems);
        Assert.NotNull(saved);
        Assert.NotNull(resolved);
        Assert.Single(events);
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        var final = Fingerprint(live);
        foreach (var answer in new[] { true, false })
        {
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(ReplaySeed));
            var stream = Channel.CreateUnbounded<PromptDto>();
            using var replay = await GameFacade.FromSnapshot(snapshot, () => ReplayTable().Facade,
                game => game.SubscribePrompts(prompt => stream.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
            var replayEvents = new List<(Guid Player, Guid Card)>();
            replay.EventBus.Subscribe<CardDrawnEvent>(draw => replayEvents.Add((draw.Player.Id, draw.Card.InstanceId)));
            var prompt = await Next(stream);
            Assert.True(IsDredge(prompt));
            do
            {
                await replay.SubmitAsync(new ChooseYesNoCommand(answer) { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
                prompt = await Next(stream);
            }
            while (IsDredge(prompt));

            Assert.Equal(answer, resolved == Fingerprint(replay));
            if (answer) Assert.Equal(events, replayEvents);
            else Assert.Equal(2, replayEvents.Count);
            Assert.Equal(final, Fingerprint(live));
        }
    }

    [Fact]
    public async Task TheTargetCanConcedeDuringTheirDrawChoice()
    {
        var table = ReplayTable();
        using var game = table.Facade;
        var target = game.Seats[^1];
        Task? conceded = null;
        table.CancelPrompt = IsDredge;
        table.Observe = prompt =>
        {
            if (!IsDredge(prompt)) return;
            Assert.Equal(target.Id, prompt.PlayerId);
            conceded = game.ConcedeAsync(target.Id);
        };
        await table.RunAsync(table.InMain(() => ActivateRiker(table)));

        Assert.Empty(table.Problems);
        Assert.NotNull(conceded);
        await conceded.WaitAsync(HangGuard.Bound);
        Assert.True(target.HasLost);
        Assert.Equal(0, target.CardsDrawnThisTurn);
    }

    private static LiveTable ReplayTable()
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Commander William Riker", "Island"]),
            new Seat(), new Seat(), new Seat(Graveyard: ["Stinkweed Imp"]));
        table.Seed = ReplaySeed;
        table.KeepOpeningHands = true;
        table.PreferTargets.Add(table.Facade.Seats[^1].Id);
        return table;
    }

    private static ActivateAbilityCommand ActivateRiker(LiveTable table)
    {
        var riker = table.In(table.Alice, ZoneType.Battlefield, "Commander William Riker");
        return new ActivateAbilityCommand(riker.InstanceId, Assert.Single(riker.Abilities.OfType<ActivatedAbility>()).Id);
    }

    private static bool IsDredge(PromptDto prompt) =>
        prompt.YesNoView?.Question.StartsWith("Dredge ", StringComparison.Ordinal) == true;

    private static string Fingerprint(GameFacade game) =>
        StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);

    private static async Task<PromptDto> Next(Channel<PromptDto> stream)
    {
        var prompt = await stream.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        while (stream.Reader.TryRead(out var later)) prompt = later;
        return prompt;
    }
}
