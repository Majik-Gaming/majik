using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class TargetPowerAndGreatestTieReplayTests
{
    private const string Thicket = TargetPowerAndGreatestTieInAGameTests.Thicket;
    private const int Seed = 348777005;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheFourthSeatReplaysEachFiringWithItsOwnTargetOrDraw(bool saveAtEnd)
    {
        static GameFacade Position() => LiveTable.Create(new Seat(Battlefield: ["Centaur Courser"]), new Seat(), new Seat(),
            new Seat(Hand: [Thicket], Battlefield: ["Forest", "Forest", "Forest", "Forest", "Forest", "Grizzly Bears"])).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 3, maxTurns: 1, rng: new GameRandom(Seed));

        var caster = live.Seats[3];
        var bear = BearOf(caster);
        var card = Assert.Single(caster.Zones.Hand.CardsView, held => held.Name == Thicket);
        var priority = await Next(prompts);
        while (!priority.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)))
        {
            Assert.DoesNotContain(nameof(ChooseXCommand), priority.ExpectedKinds);
            var action = priority.ExpectedKinds.Contains(nameof(ChooseManaCommand))
                ? new ChooseManaCommand([])
                : priority.PlayerId == caster.Id && priority.LegalActions?.CastableCardIds.Contains(card.InstanceId) == true
                    ? LiveTable.Cast(card)
                    : SnapshotReplayTests.NextCommand(live, priority);
            priority = await Answer(live, prompts, priority, action);
        }

        Assert.Equal(caster.Id, priority.PlayerId);
        priority = await Answer(live, prompts, priority, new ChooseTargetsCommand([bear.InstanceId]));
        Assert.IsType<TriggeredAbility>(live.LiveStack.Top);
        Assert.Equal(0, bear.Counters.Count(CounterType.PlusOnePlusOne));
        if (saveAtEnd) priority = await FindEndTrigger(live, prompts, priority);
        var entries = live.LiveStack.GetEntryIds();
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var expected = await Resolve(live, prompts, priority);

        using var repeatedIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var repeated = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            facade => facade.SubscribePrompts(prompt => repeated.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var restored = await Next(repeated);
        while (repeated.Reader.TryRead(out var later)) restored = later;
        Assert.Equal(priority.PlayerId, restored.PlayerId);
        Assert.Equal(priority.ExpectedKinds, restored.ExpectedKinds);
        Assert.Equal(entries, replay.LiveStack.GetEntryIds());
        Assert.Equal(expected, await Resolve(replay, repeated, restored));
    }

    private static Permanent BearOf(Majik.Core.Players.Player player) =>
        Assert.IsAssignableFrom<Permanent>(Assert.Single(player.Zones.Battlefield.CardsView, card => card.Name == "Grizzly Bears"));

    private static async Task<PromptDto> FindEndTrigger(GameFacade game, Channel<PromptDto> prompts, PromptDto priority)
    {
        while (game.CurrentPhase != StepStateType.End || game.LiveStack.Top is not TriggeredAbility)
            priority = await Answer(game, prompts, priority, SnapshotReplayTests.NextCommand(game, priority));
        Assert.Equal(2, BearOf(game.Seats[3]).Counters.Count(CounterType.PlusOnePlusOne));
        return priority;
    }

    private static async Task<string> Resolve(GameFacade game, Channel<PromptDto> prompts, PromptDto priority)
    {
        var caster = game.Seats[3];
        priority = await FindEndTrigger(game, prompts, priority);
        var hand = caster.Zones.Hand.Count;
        var top = caster.Zones.Library.CardsView.Take(2).ToArray();
        while (!game.LiveStack.IsEmpty)
            priority = await Answer(game, prompts, priority, new PassPriorityCommand());

        Assert.Equal(hand + 2, caster.Zones.Hand.Count);
        Assert.All(top, card => Assert.Contains(card, caster.Zones.Hand.CardsView));
        return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
    }

    private static async Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> prompts, PromptDto offer, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = offer.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }
}
