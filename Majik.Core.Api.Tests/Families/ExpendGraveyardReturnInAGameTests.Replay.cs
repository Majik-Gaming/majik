using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class ExpendGraveyardReturnInAGameTests
{
    [Fact]
    public async Task TheFourthSeatChoiceReplaysAndTheStackedFiringRetainsItsTargetInAFork()
    {
        const int seed = 349059535;
        const string cast = "Crash of Rhinos";
        static GameFacade Position() => LiveTable.Create(new Seat(), new Seat(), new Seat(Graveyard: ["Forest"]),
            new Seat(Hand: [cast],
                Battlefield: [Scout, "Forest", "Forest", "Forest", "Forest", "Forest", "Forest", "Forest"],
                Graveyard: ["Ornithopter", "Forest", "Lightning Bolt"])).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 3, maxTurns: 1, rng: new GameRandom(seed));
        var caster = live.Seats[3];
        var spell = Assert.Single(caster.Zones.Hand.CardsView, card => card.Name == cast);
        var offer = await Next(prompts);
        while (offer.TargetsView is null)
        {
            var command = offer.ExpectedKinds.Contains(nameof(ChooseManaCommand))
                ? new ChooseManaCommand([])
                : offer.PlayerId == caster.Id && offer.LegalActions?.CastableCardIds.Contains(spell.InstanceId) == true
                    ? LiveTable.Cast(spell)
                    : SnapshotReplayTests.NextCommand(live, offer);
            offer = await Answer(live, prompts, offer, command);
        }

        var target = Target(live);
        CheckPrompt(live, offer);
        Assert.Equal(8, caster.ManaSpentOnSpellsThisTurn);
        var pending = Save(live);
        offer = await Answer(live, prompts, offer, new ChooseTargetsCommand([target.InstanceId]));
        var firing = CheckStacked(live);
        var stacked = Save(live);

        var fork = SandboxGame.From(live.Seats, new GameRandom(seed),
            _ => new ScriptedAgent { PlainAnswers = true }, live.LiveStack, live.Game.Services.TurnState);
        Assert.True(fork.State.IsComplete);
        var forkFiring = Assert.IsType<TriggeredAbility>(fork.Game.Services.Stack.Top);
        var targetCopy = fork.State.CardMap[target.InstanceId];
        Assert.NotSame(target, targetCopy);
        Assert.Equal(firing.Id, forkFiring.Id);
        Assert.Same(targetCopy, Assert.Single(Assert.Single(forkFiring.ChosenTargets)));
        Assert.Equal(target.Ref, Assert.Single(Assert.Single(forkFiring.HeldTargetsForChange.Slots)).Object);
        using (fork.UncheckedDriver.Open()) await fork.UncheckedDriver.PriorityRoundAsync();
        Assert.Equal(ZoneType.Hand, targetCopy.Zone);
        Assert.Equal(ZoneType.Graveyard, target.Zone);

        var expected = await Resolve(live, prompts, offer);
        foreach (var (snapshot, choosing) in new[] { (pending, true), (stacked, false) })
        {
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            var repeated = Channel.CreateUnbounded<PromptDto>();
            using var replay = await GameFacade.FromSnapshot(snapshot, Position,
                facade => facade.SubscribePrompts(prompt => repeated.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
            var restored = await Next(repeated);
            while (repeated.Reader.TryRead(out var later)) restored = later;
            if (choosing)
            {
                CheckPrompt(replay, restored);
                restored = await Answer(replay, repeated, restored, new ChooseTargetsCommand([Target(replay).InstanceId]));
            }
            var restoredFiring = CheckStacked(replay);
            Assert.Equal((firing.Id, firing.SourceObject, firing.Controller.Id),
                (restoredFiring.Id, restoredFiring.SourceObject, restoredFiring.Controller.Id));
            Assert.Equal(expected, await Resolve(replay, repeated, restored));
        }
    }

    private static Card Target(GameFacade game) =>
        Assert.IsAssignableFrom<Card>(Assert.Single(game.Seats[3].Zones.Graveyard.CardsView, card => card.Name == "Ornithopter"));

    private static void CheckPrompt(GameFacade game, PromptDto prompt)
    {
        Assert.Equal(game.Seats[3].Id, prompt.PlayerId);
        Assert.Equal((0, 1), (prompt.TargetsView!.MinTargets, prompt.TargetsView.MaxTargets));
        Assert.Equivalent(game.Seats[3].Zones.Graveyard.CardsView.Where(card => card.Name != "Lightning Bolt")
            .Select(card => card.InstanceId).ToArray(), prompt.Candidates!.Select(candidate => candidate.InstanceId).ToArray(),
            strict: true);
    }

    private static TriggeredAbility CheckStacked(GameFacade game)
    {
        var firing = Assert.IsType<TriggeredAbility>(game.LiveStack.Top);
        var target = Target(game);
        Assert.Same(game.Seats[3], firing.Controller);
        Assert.Same(target, Assert.Single(Assert.Single(firing.ChosenTargets)));
        Assert.Equal(target.Ref, Assert.Single(Assert.Single(firing.HeldTargetsForChange.Slots)).Object);
        return firing;
    }

    private static GameSnapshot Save(GameFacade game) =>
        JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(game.SaveSnapshot()))!;

    private static Task<PromptDto> Next(Channel<PromptDto> channel) =>
        channel.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> channel, PromptDto prompt, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(channel);
    }

    private static async Task<string> Resolve(GameFacade game, Channel<PromptDto> prompts, PromptDto offer)
    {
        var target = Target(game);
        while (!game.LiveStack.IsEmpty)
            offer = await Answer(game, prompts, offer, new PassPriorityCommand());
        Assert.Equal(ZoneType.Hand, target.Zone);
        Assert.Contains(game.Seats[3].Zones.Graveyard.CardsView, card => card.Name == "Forest");
        return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
    }
}
