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
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class ReleasedEndStepActionsReplayTests
{
    [Fact]
    public async Task ForkAndReplayRetainTheSelectedCreatureThroughTheNextEndStep()
    {
        const int seed = 1749;
        static GameFacade Position()
        {
            var seat = new Seat(Library: Enumerable.Repeat("Forest", 10).ToArray());
            return LiveTable.Create(seat with { Battlefield = ["Mogg Cannon", "Grizzly Bears"] },
                seat with { Battlefield = ["Centaur Courser"] }, seat, seat).Facade;
        }
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var watcher = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed));
        var source = InPlay(live, "Mogg Cannon");
        var creature = InPlay(live, "Grizzly Bears");
        var ability = Assert.Single(source.Abilities.OfType<ActivatedAbility>());
        var offer = await Next(prompts.Reader);
        while (offer.PlayerId != live.Alice.Id
            || offer.LegalActions?.ActivatableAbilities.Any(action => action.PermanentInstanceId == source.InstanceId) != true)
            offer = await Answer(live, prompts.Reader, offer, SnapshotReplayTests.NextCommand(live, offer));

        offer = await Answer(live, prompts.Reader, offer, new ActivateAbilityCommand(source.InstanceId, ability.Id));
        Assert.NotNull(offer.TargetsView);
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var atChoice = Fingerprint(live);
        offer = await Answer(live, prompts.Reader, offer, new ChooseTargetsCommand([creature.InstanceId]));
        while (!live.Triggers.WaitingOrDelayed.OfType<DelayedTriggeredAbility>().Any())
            offer = await Answer(live, prompts.Reader, offer, new PassPriorityCommand());
        Assert.True(creature.HasEffectiveKeyword("Flying"));
        var pending = Fingerprint(live);
        var fork = SandboxGame.From(live.Seats, new GameRandom(seed),
            _ => new ScriptedAgent { PlainAnswers = true }, live.LiveStack, live.Game.Services.TurnState, live.Game.Services.Cards);
        Assert.True(fork.State.IsComplete);
        var copy = fork.State.CardMap[creature.InstanceId];
        using (fork.Driver.Open())
        {
            var player = fork.State.PlayerFor(live.Alice);
            var waiting = Assert.Single(fork.Game.Services.Triggers.WaitingOrDelayed.OfType<DelayedTriggeredAbility>());
            Assert.Same(copy, Assert.Single(waiting.About.StillThere));
            fork.Driver.SetPosition(player, 1, StepStateType.PostCombatMain);
            fork.Driver.BeginStep(StepStateType.End);
            await fork.Driver.PriorityRoundAsync();
        }
        Assert.Equal(ZoneType.Graveyard, copy.Zone);
        Assert.Equal(ZoneType.Battlefield, creature.Zone);

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var repeated = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(snapshot, Position,
            facade => facade.SubscribePrompts(prompt => repeated.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        Assert.Equal(atChoice, Fingerprint(replay));
        var restored = await Next(repeated.Reader);
        while (repeated.Reader.TryRead(out var newest)) restored = newest;
        var restoredCreature = InPlay(replay, "Grizzly Bears");
        restored = await Answer(replay, repeated.Reader, restored, new ChooseTargetsCommand([restoredCreature.InstanceId]));
        while (!replay.Triggers.WaitingOrDelayed.OfType<DelayedTriggeredAbility>().Any())
            restored = await Answer(replay, repeated.Reader, restored, new PassPriorityCommand());
        Assert.Equal(pending, Fingerprint(replay));

        Assert.Equal(await Finish(live, prompts.Reader, offer, creature),
            await Finish(replay, repeated.Reader, restored, restoredCreature));
    }

    private static async Task<string> Finish(GameFacade game, ChannelReader<PromptDto> queue, PromptDto offer, Permanent target)
    {
        while (target.IsPresentOnBattlefield)
            offer = await Answer(game, queue, offer, SnapshotReplayTests.NextCommand(game, offer));
        Assert.Equal(ZoneType.Graveyard, target.Zone);
        return Fingerprint(game);
    }

    private static Task<PromptDto> Next(ChannelReader<PromptDto> queue) => queue.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, ChannelReader<PromptDto> queue, PromptDto prompt, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(queue);
    }

    private static Permanent InPlay(GameFacade game, string name) =>
        game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Single(card => card.Name == name);

    private static string Fingerprint(GameFacade game) =>
        StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
}
