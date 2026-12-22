using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Primitives;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class OpportunisticDragonInAGameTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ForksAndNestedForksOwnTheirOwnSourceAndTarget(bool stacked)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var ace = Put(game, game.Bob, Ace);
        var dragon = await Stacked(game, game.Carol, ace);
        if (!stacked) await game.ResolveAsync();

        var fork = Fork(game.Game);
        var child = Fork(fork.Game);
        foreach (var copy in new[] { child, fork })
        {
            var copiedDragon = (Permanent)copy.State.CardMap[dragon.InstanceId];
            var copiedAce = (Permanent)copy.State.CardMap[ace.InstanceId];
            var you = copy.Game.Players[2];
            if (stacked)
            {
                Assert.Same(copy.Game.Players[1], copiedAce.Controller);
                using (copy.UncheckedDriver.Open()) await copy.UncheckedDriver.PriorityRoundAsync();
            }

            Assert.Same(you, copiedAce.Controller);
            Assert.Empty(copiedAce.Abilities);
            Assert.True(copy.Game.Services.Effects.HasRestriction(copiedAce, CombatRestriction.CannotBlock));
            using (copy.Game.EnterScope())
                copy.Game.Services.Zones.MoveCard(copiedDragon, ZoneType.Battlefield, ZoneType.Graveyard);
            Assert.Same(copy.Game.Players[1], copiedAce.Controller);
            Assert.NotEmpty(copiedAce.Abilities);
            Assert.False(copy.Game.Services.Effects.HasRestriction(copiedAce, CombatRestriction.CannotAttack));

            // The live game has not moved.
            Assert.Same(stacked ? game.Bob : game.Carol, ace.Controller);
            Assert.Equal(ZoneType.Battlefield, dragon.Zone);
        }

        if (stacked) await game.ResolveAsync();
        Taken(game, ace, game.Carol);

        static SandboxGame Fork(Majik.Core.Game.Game original) => SandboxGame.From(original.Players, new GameRandom(31),
            _ => new ScriptedAgent { PlainAnswers = true }, original.Services.Stack, original.Services.TurnState,
            EmbeddedCardRepository.Shared);
    }

    [Fact]
    public async Task ReplaysAtTheFourthSeatsTargetChoiceWithTheTriggerStackedAndAfterItResolved()
    {
        const int seed = 350776190;
        static GameFacade Position() => LiveTable.Create(
            new Seat(Battlefield: ["Grizzly Bears"]), new Seat(Battlefield: [Ace]), new Seat(Battlefield: [Stone]),
            new Seat(Hand: [Dragon], Battlefield: ["Mountain", "Mountain", "Mountain", "Mountain"])).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 3, maxTurns: 1, rng: new GameRandom(seed));

        var actor = live.Seats[3];
        var spell = Assert.Single(actor.Zones.Hand.CardsView, card => card.Name == Dragon);
        var offer = await Next(prompts);
        for (var answer = 0; offer.TargetsView is null && answer < 32; answer++)
        {
            var command = offer.ExpectedKinds.Contains(nameof(ChooseManaCommand))
                ? new ChooseManaCommand([])
                : offer.PlayerId == actor.Id && offer.LegalActions?.CastableCardIds.Contains(spell.InstanceId) == true
                    ? LiveTable.Cast(spell)
                    : SnapshotReplayTests.NextCommand(live, offer);
            offer = await Answer(live, prompts, offer, command);
        }

        var targetId = Assert.Single(live.Seats[1].Zones.Battlefield.CardsView, card => card.Name == Ace).InstanceId;
        var artifactId = Assert.Single(live.Seats[2].Zones.Battlefield.CardsView, card => card.Name == Stone).InstanceId;
        Assert.Equal(new[] { targetId, artifactId }.Order(),
            offer.Candidates!.Select(card => card.InstanceId).Order());
        var choosing = Save(live);
        offer = await Answer(live, prompts, offer, new ChooseTargetsCommand([targetId]));
        Assert.IsType<TriggeredAbility>(live.LiveStack.Top);
        var stacked = Save(live);
        offer = await Finish(live, prompts, offer);
        var taken = Fingerprint(live);
        var resolved = Save(live);

        foreach (var (checkpoint, point) in new[] { (choosing, 0), (stacked, 1), (resolved, 2) })
        {
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            var messages = Channel.CreateUnbounded<PromptDto>();
            using var replay = await GameFacade.FromSnapshot(checkpoint, Position,
                facade => facade.SubscribePrompts(prompt => messages.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
            var restored = await Next(messages);
            while (messages.Reader.TryRead(out var later)) restored = later;
            if (point == 0) restored = await Answer(replay, messages, restored, new ChooseTargetsCommand([targetId]));
            if (point < 2) await Finish(replay, messages, restored);
            Assert.Equal(taken, Fingerprint(replay));
        }

        async Task<PromptDto> Finish(GameFacade game, Channel<PromptDto> flow, PromptDto prompt)
        {
            for (var answer = 0; !game.LiveStack.IsEmpty && answer < 32; answer++)
                prompt = await Answer(game, flow, prompt, new PassPriorityCommand());
            var held = Assert.Single(game.Seats[3].Zones.Battlefield.CardsView, card => card.InstanceId == targetId);
            Assert.Same(game.Seats[3], held.Controller);
            Assert.Empty(held.Abilities);
            return prompt;
        }
    }

    private static string Fingerprint(GameFacade game) =>
        StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);

    private static GameSnapshot Save(GameFacade game) =>
        JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(game.SaveSnapshot()))!;

    private static Task<PromptDto> Next(Channel<PromptDto> channel) =>
        channel.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> channel, PromptDto prompt, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(channel);
    }
}
