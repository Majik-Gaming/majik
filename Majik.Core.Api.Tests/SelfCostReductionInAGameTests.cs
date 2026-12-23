using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Cards.Types;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

public partial class FactorySpellsInAGameTests
{
    /// <summary>CR 601.2f, 601.2h — the cost is locked in before it is paid: a Lotus Petal sacrificed for mana is one of
    /// the two artifacts that lowered Frogmite to {2}, and the cost stays {2}.</summary>
    [Fact]
    public async Task SelfReduction_AnArtifactSacrificedToPayStaysCounted()
    {
        var alice = new Seat { Hand = ["Frogmite"], Battlefield = ["Darksteel Relic", "Lotus Petal"], Lands = Lands(CardSubtype.Island, 1), AutoPay = true };
        var bob = new Seat();
        var table = Build(alice, bob);
        var watch = new CostWatch(table, "Frogmite", "Normal");
        table.Observe = watch.Observe;

        await Play(table, alice, bob, 1, 0, new Step(true, "Frogmite", () => true));

        watch.Totals.Should().Equal("{2}");
        table.Find(table.Alice, "Frogmite", ZoneType.Battlefield).Should().NotBeNull();
        table.Find(table.Alice, "Lotus Petal", ZoneType.Graveyard).Should().NotBeNull();
    }

    /// <summary>A game saved before the cast offers and charges the reduced price on replay, as the original does, and a bot
    /// is offered that price.</summary>
    [Fact]
    public async Task SelfReduction_ReplayBeforeTheCast_OffersAndChargesTheSamePrice()
    {
        GameFacade Position() => Build(new Seat
        {
            Hand = ["Frogmite"], Battlefield = ["Darksteel Relic"], Lands = Lands(CardSubtype.Island, 3),
        }, new Seat()).Facade;

        using var originalIds = DeterministicIdScope.Push(new DeterministicIdSource(31));
        using var original = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using (original.SubscribePrompts(p => prompts.Writer.TryWrite(p)))
        {
            await original.StartFullGameAsync(firstPlayerSlot: 1, rng: new GameRandom(31)).WaitAsync(HangGuard.Bound);
            while (true)
            {
                var p = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
                if (p.LegalActions is not null) break;
                await original.SubmitAsync(new MulliganCommand(true) { PlayerId = p.PlayerId }).WaitAsync(HangGuard.Bound);
            }
        }

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(31));
        using var replay = await GameFacade.FromSnapshot(original.SaveSnapshot(), Position).WaitAsync(HangGuard.Bound);
        var result = await Finish(replay);
        (await Finish(original)).Should().Be(result);

        static async Task<string> Finish(GameFacade game)
        {
            var prompts = Channel.CreateUnbounded<PromptDto>();
            using var sub = game.SubscribePrompts(p => prompts.Writer.TryWrite(p));
            async Task<PromptDto> Answer(Guid seat, GameCommand answer)
            {
                await game.SubmitAsync(answer with { PlayerId = seat }).WaitAsync(HangGuard.Bound);
                return await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            }

            var frogmite = game.Alice.Zones.Hand.GetCards().Single(c => c.Name == "Frogmite");
            var offer = await Answer(game.Bob.Id, new PassPriorityCommand());
            // Pass to Alice's own main phase, where a creature spell can be cast.
            CastOptionDto? option;
            while ((option = offer.LegalActions?.CastOptions?.FirstOrDefault(o => o.CardInstanceId == frogmite.InstanceId && o.Kind == "Normal")) is null)
                offer = await Answer(offer.PlayerId, new PassPriorityCommand());
            option.ManaCost.Should().Be("{3}", "one artifact is on the battlefield");
            var payment = await Answer(game.Alice.Id, new CastSpellCommand(frogmite.InstanceId, [], null, null, option.Id));
            payment.ManaPayment!.TotalCost.Should().Be("{3}");
            var next = await Answer(game.Alice.Id, new ChooseManaCommand([]));
            while (game.LiveStack.Count > 0)
                next = await Answer(next.PlayerId, new PassPriorityCommand());
            LandsTapped(game.Alice).Should().Be(3);
            return StateFingerprint.Of(game.Seats, game.LiveStack, game.Services.Triggers.PendingCount, includeStackIdentity: true);
        }
    }
}
