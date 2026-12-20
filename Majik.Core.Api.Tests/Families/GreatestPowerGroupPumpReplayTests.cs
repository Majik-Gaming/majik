using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class GreatestPowerGroupPumpReplayTests
{
    private const string Stampede = "Overwhelming Stampede";
    private const int Seed = 3846;

    [Fact]
    public async Task AFourthSeatsStackedSpellReplaysWithoutAnAnnouncedX()
    {
        static GameFacade Position() => LiveTable.Create(new Seat(), new Seat(), new Seat(),
            new Seat(Hand: [Stampede], Battlefield: ["Forest", "Forest", "Forest", "Forest", "Forest",
                "Grizzly Bears", "Hill Giant"])).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 3, maxTurns: 1, rng: new GameRandom(Seed));
        var caster = live.Seats[3];
        var spell = Assert.Single(caster.Zones.Hand.CardsView, card => card.Name == Stampede);
        var priority = await Next(prompts);
        while (live.LiveStack.IsEmpty)
        {
            Assert.DoesNotContain(nameof(ChooseXCommand), priority.ExpectedKinds);
            var action = priority.ExpectedKinds.Contains(nameof(ChooseManaCommand))
                ? new ChooseManaCommand([])
                : priority.PlayerId == caster.Id && priority.LegalActions?.CastableCardIds.Contains(spell.InstanceId) == true
                    ? LiveTable.Cast(spell)
                    : SnapshotReplayTests.NextCommand(live, priority);
            priority = await Answer(live, prompts, priority, action);
        }
        Assert.Equal(1, live.LiveStack.Count);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var expected = await Resolve(live, prompts, priority);

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var repeated = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            facade => facade.SubscribePrompts(prompt => repeated.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var restored = await Next(repeated);
        while (repeated.Reader.TryRead(out var later)) restored = later;
        Assert.Equal(priority.PlayerId, restored.PlayerId);
        Assert.Equal(priority.ExpectedKinds, restored.ExpectedKinds);
        Assert.Equal(expected, await Resolve(replay, repeated, restored));
    }

    private static async Task<string> Resolve(GameFacade game, Channel<PromptDto> prompts, PromptDto priority)
    {
        while (!game.LiveStack.IsEmpty)
        {
            Assert.DoesNotContain(nameof(ChooseXCommand), priority.ExpectedKinds);
            priority = await Answer(game, prompts, priority, new PassPriorityCommand());
        }

        var seat = game.Seats[3];
        var creatures = seat.Zones.Battlefield.CardsView.OfType<Permanent>()
            .Where(card => card.Name is "Grizzly Bears" or "Hill Giant")
            .OrderBy(card => card.Name, StringComparer.Ordinal).ToArray();
        Assert.Equal(new[] { (5, 5, true), (6, 6, true) }, creatures.Select(card =>
            (card.GetEffectivePower(), card.GetEffectiveToughness(), card.HasEffectiveKeyword("Trample"))));
        Assert.Contains(seat.Zones.Graveyard.CardsView, card => card.Name == Stampede);
        return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
    }

    private static async Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> prompts, PromptDto offer, GameCommand action)
    {
        await game.SubmitAsync(action with { PlayerId = offer.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }
}
