using System.Text.Json;
using System.Threading.Channels;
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

public sealed class SourceBoundExileReplayTests
{
    [Fact]
    public async Task AReplayKeepsTheHoldAndReturnsTheSameCard()
    {
        const int seed = 1817;
        using var originalIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(seed));
        var prompt = await Next(prompts);
        var source = Named(live.Alice.Zones.Hand.GetCards(), "Malfunctioning Holodeck");
        var victim = Named(live.Bob.Zones.Battlefield.GetCards(), "Grizzly Bears");

        while (victim.Zone != ZoneType.Exile)
        {
            var command = prompt.LegalActions?.CastableCardIds.Contains(source.InstanceId) == true
                ? LiveTable.Cast(source)
                : DefaultAnswer(live, prompt, victim);
            prompt = await Answer(live, prompts, prompt, command);
        }

        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var atSave = Fingerprint(live);
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(snapshot, Position,
            game => game.SubscribePrompts(next => replayPrompts.Writer.TryWrite(next))).WaitAsync(HangGuard.Bound);
        var restored = await Next(replayPrompts);
        while (replayPrompts.Reader.TryRead(out var later)) restored = later;
        Assert.Equal(prompt.ExpectedKinds, restored.ExpectedKinds);
        Assert.Equal(atSave, Fingerprint(replay));

        Assert.Equal(await Finish(live, prompts, prompt), await Finish(replay, replayPrompts, restored));

        static GameFacade Position() => LiveTable.Create(
            new Seat(Hand: ["Malfunctioning Holodeck", "Disenchant"],
                Battlefield: ["Plains", "Plains", "Plains", "Plains", "Plains"]),
            new Seat(Battlefield: ["Grizzly Bears"])).Facade;
    }

    private static async Task<(string Fingerprint, string Moves)> Finish(GameFacade table, Channel<PromptDto> prompts, PromptDto prompt)
    {
        var holder = Named(table.Alice.Zones.Battlefield.GetCards(), "Malfunctioning Holodeck");
        var release = Named(table.Alice.Zones.Hand.GetCards(), "Disenchant");
        var victim = Named(table.Bob.Zones.Exile.GetCards(), "Grizzly Bears");
        var trace = new List<string>();
        void Record(CardMovedEvent move)
        {
            if (ReferenceEquals(move.Card, holder) || ReferenceEquals(move.Card, victim))
                trace.Add($"{move.Card.Name} {move.FromZone} {move.ToZone}");
        }
        table.EventBus.Subscribe<CardMovedEvent>(Record);
        try
        {
            while (victim.Zone == ZoneType.Exile)
            {
                var command = prompt.LegalActions?.CastableCardIds.Contains(release.InstanceId) == true
                    ? LiveTable.Cast(release)
                    : DefaultAnswer(table, prompt, holder);
                prompt = await Answer(table, prompts, prompt, command);
            }
            Assert.Equal(ZoneType.Graveyard, holder.Zone);
            Assert.Equal(ZoneType.Battlefield, victim.Zone);
            Assert.Same(table.Bob, victim.Controller);
            return (Fingerprint(table), string.Join(Environment.NewLine, trace));
        }
        finally
        {
            table.EventBus.Unsubscribe<CardMovedEvent>(Record);
        }
    }

    private static GameCommand DefaultAnswer(GameFacade table, PromptDto prompt, ICard target) =>
        prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)) ? new ChooseTargetsCommand([target.InstanceId])
        : prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
        : SnapshotReplayTests.NextCommand(table, prompt);

    private static ICard Named(IEnumerable<ICard> cards, string name) => cards.Single(card => card.Name == name);

    private static string Fingerprint(GameFacade game) =>
        StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) => prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }
}
