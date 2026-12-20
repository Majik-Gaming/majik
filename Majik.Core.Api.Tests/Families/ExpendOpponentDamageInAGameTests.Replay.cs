using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class ExpendOpponentDamageInAGameTests
{
    [Theory]
    [InlineData(Slinger, "Hill Giant", 2)]
    [InlineData(FirespitterWhelpInAGameTests.Whelp, "Sol Ring", 1)]
    public async Task AStackedFourthSeatFiringReplaysTheSameDamageToTheSameOpponents(string source, string spellName, int amount)
    {
        const int seed = 348816815;
        GameFacade Position() => LiveTable.Create(new Seat(), new Seat(), new Seat(),
            new Seat(Hand: [spellName], Battlefield: [source, "Mountain", "Mountain", "Mountain", "Mountain"])).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 3, maxTurns: 1, rng: new GameRandom(seed));
        var caster = live.Seats[3];
        var spell = Assert.Single(caster.Zones.Hand.CardsView, card => card.Name == spellName);
        var offer = await Next(prompts);
        while (live.LiveStack.Top is not TriggeredAbility)
        {
            var command = offer.ExpectedKinds.Contains(nameof(ChooseManaCommand))
                ? new ChooseManaCommand([])
                : offer.PlayerId == caster.Id && offer.LegalActions?.CastableCardIds.Contains(spell.InstanceId) == true
                    ? LiveTable.Cast(spell)
                    : SnapshotReplayTests.NextCommand(live, offer);
            offer = await Answer(live, prompts, offer, command);
        }

        var firing = Assert.IsType<TriggeredAbility>(live.LiveStack.Top);
        Assert.Equal(2, live.LiveStack.Count);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var expected = await Resolve(live, prompts, offer);

        using var again = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var repeated = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            facade => facade.SubscribePrompts(prompt => repeated.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var restoredOffer = await Next(repeated);
        while (repeated.Reader.TryRead(out var newer)) restoredOffer = newer;
        var restored = Assert.IsType<TriggeredAbility>(replay.LiveStack.Top);
        Assert.Equal((firing.Id, firing.SourceObject, firing.Controller.Id),
            (restored.Id, restored.SourceObject, restored.Controller.Id));
        Assert.Equal(expected, await Resolve(replay, repeated, restoredOffer));

        static Task<PromptDto> Next(Channel<PromptDto> channel) =>
            channel.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> channel, PromptDto prompt, GameCommand command)
        {
            await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            return await Next(channel);
        }

        async Task<string> Resolve(GameFacade game, Channel<PromptDto> channel, PromptDto offer)
        {
            var hits = new List<DamageDealtEvent>();
            game.EventBus.Subscribe<DamageDealtEvent>(hits.Add);
            var life = game.Seats.Select(seat => seat.LifeTotal).ToArray();
            while (!game.LiveStack.IsEmpty)
            {
                Assert.Contains(nameof(PassPriorityCommand), offer.ExpectedKinds);
                offer = await Answer(game, channel, offer, new PassPriorityCommand());
            }
            Assert.Equal(3, hits.Count);
            Assert.All(hits, hit =>
            {
                Assert.Equal(source, hit.SourceCard!.Name);
                Assert.Equal(amount, hit.Amount);
                Assert.Equal(DamageType.Ability, hit.DamageType);
            });
            Assert.Equal(game.Seats.Take(3).Select(seat => seat.Id).Order(),
                hits.Select(hit => hit.TargetPlayer!.Id).Order());
            Assert.Equal(life.Take(3).Select(value => value - amount).Append(life[3]), game.Seats.Select(seat => seat.LifeTotal));
            return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
        }
    }
}
