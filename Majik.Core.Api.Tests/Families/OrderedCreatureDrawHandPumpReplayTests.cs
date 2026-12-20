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

public sealed class OrderedCreatureDrawHandPumpReplayTests
{
    private const string Avalanche = "Become the Avalanche";
    private const int Seed = 348767951;

    [Fact]
    public async Task TheFourthSeatsReplayDrawsBeforeApplyingTheHandSizeBonus()
    {
        static GameFacade Position() => LiveTable.Create(new Seat(), new Seat(), new Seat(),
            new Seat(Hand: [Avalanche], Battlefield: ["Forest", "Forest", "Forest", "Forest", "Forest", "Forest",
                "Grizzly Bears", "Spined Wurm"])).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 3, maxTurns: 1, rng: new GameRandom(Seed));
        var caster = live.Seats[3];
        var spell = Assert.Single(caster.Zones.Hand.CardsView, card => card.Name == Avalanche);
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

        using var again = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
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
        var caster = game.Seats[3];
        var bear = Assert.IsAssignableFrom<Permanent>(Assert.Single(caster.Zones.Battlefield.CardsView, card => card.Name == "Grizzly Bears"));
        var wurm = Assert.IsAssignableFrom<Permanent>(Assert.Single(caster.Zones.Battlefield.CardsView, card => card.Name == "Spined Wurm"));
        Assert.Equal(2, bear.GetEffectivePower());
        Assert.Equal(5, wurm.GetEffectivePower());
        var top = caster.Zones.Library.CardsView[0];
        var expectedHand = caster.Zones.Hand.Count + 1;
        while (!game.LiveStack.IsEmpty)
        {
            Assert.DoesNotContain(nameof(ChooseXCommand), priority.ExpectedKinds);
            priority = await Answer(game, prompts, priority, new PassPriorityCommand());
        }

        Assert.Equal(expectedHand, caster.Zones.Hand.Count);
        Assert.Contains(top, caster.Zones.Hand.CardsView);
        Assert.Equal((2 + expectedHand, 2 + expectedHand), (bear.GetEffectivePower(), bear.GetEffectiveToughness()));
        Assert.Equal((5 + expectedHand, 4 + expectedHand), (wurm.GetEffectivePower(), wurm.GetEffectiveToughness()));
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
