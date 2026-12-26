using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class NogiInAGameTests
{
    [Fact]
    public async Task AStackedFourthSeatAttackReplaysTheSameFormAndCombatHit()
    {
        const int seed = 348836134;
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 3, maxTurns: 1, rng: new GameRandom(seed));

        var offer = await Next(prompts);
        while (live.LiveStack.Top is not TriggeredAbility)
        {
            var command = offer.AttackOptions is null ? SnapshotReplayTests.NextCommand(live, offer)
                : new DeclareAttackersCommand([new(Bearer(live).InstanceId, live.Alice.Id)]);
            offer = await Answer(live, prompts, offer, command);
        }

        var original = Assert.IsType<TriggeredAbility>(live.LiveStack.Top);
        live.CurrentPhase.Should().Be(StepStateType.DeclareAttackers);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var repeated = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            facade => facade.SubscribePrompts(prompt => repeated.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var restoredOffer = await Next(repeated);
        while (repeated.Reader.TryRead(out var newer)) restoredOffer = newer;
        var restored = Assert.IsType<TriggeredAbility>(replay.LiveStack.Top);
        (restored.Id, restored.SourceObject, restored.Controller.Id, replay.LiveStack.TopEntryId)
            .Should().Be((original.Id, original.SourceObject, original.Controller.Id, live.LiveStack.TopEntryId));

        var expected = await Finish(live, prompts, offer);
        (await Finish(replay, repeated, restoredOffer)).Should().Be(expected);

        static GameFacade Position()
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            return LiveTable.Create(new Seat(), new Seat(), new Seat(),
                new Seat(Battlefield: [Nogi, "Universal Automaton", "Thunderbreak Regent", "Drakuseth, Maw of Flames"])).Facade;
        }

        static Permanent Bearer(GameFacade game) =>
            game.Seats[3].Zones.Battlefield.CardsView.OfType<Permanent>().Single(card => card.Name == Nogi);

        static Task<PromptDto> Next(Channel<PromptDto> channel) =>
            channel.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> channel, PromptDto prompt, GameCommand command)
        {
            await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            return await Next(channel);
        }

        static async Task<string> Finish(GameFacade game, Channel<PromptDto> channel, PromptDto prompt)
        {
            var bearer = Bearer(game);
            CurrentCharacteristics.HasSubtype(bearer, CardSubtype.Dragon).Should().BeFalse();
            var life = game.Alice.LifeTotal;
            while (game.CurrentPhase != StepStateType.PostCombatMain)
                prompt = await Answer(game, channel, prompt, SnapshotReplayTests.NextCommand(game, prompt));

            bearer.GetEffectiveSubtypes().Should().BeEquivalentTo([CardSubtype.Dragon]);
            (bearer.GetEffectivePower(), bearer.GetEffectiveToughness()).Should().Be((5, 5));
            bearer.HasEffectiveKeyword("Flying").Should().BeTrue();
            game.Alice.LifeTotal.Should().Be(life - 5);
            return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
        }
    }
}
