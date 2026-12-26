using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CombatDamageDrawInAGameTests
{
    [Fact]
    public async Task ACopyOfAnAnnouncedAbilityDrawsTheSavedAmountForItsOwnController()
    {
        using var game = new TestGame(alice: new(Deck: ScenarioKit.Library), carol: new(Deck: ScenarioKit.Library), dave: new());
        var frame = TriggerProductGame.Frame(SelfHit, Draw);
        var effect = new EffectDef.Modal(1, 1, Seq.Of(
            new ModeDef("Draw that many cards.", default, frame.Effect),
            new ModeDef("Draw a card.", default, new EffectDef.Draw(QuantityDef.Of(1)))));
        var definition = CardDefinition.Creature("Fixture Attacker", "", 3, 4)
            .WithAbility(new TriggeredAbilityDef(frame.When, effect)).Build();
        var attacker = game.Place(game.Alice, (Permanent)DefinitionBuild.Build(definition, game.Alice));
        game.Script(game.Alice).QueueMode(0);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            var entry = Assert.Single(game.Services.Stack.TargetableEntries().OfType<StackEntry>());
            var original = Assert.IsType<TriggeredAbility>(entry.Object);
            var copy = OntoTheStack.CopyTriggeredMode(game.Services.Stack, entry, game.Carol, game.Services.EventBus);
            Assert.Equal(3, original.TriggeringAmount);
            Assert.Equal(3, copy.TriggeringAmount);
            Assert.Same(game.Carol, copy.Controller);
            return PriorityAction.Pass;
        });

        await Attack(game, attacker, game.Bob);

        Assert.Equal(4, game.Alice.Zones.Hand.Count);
        Assert.Equal(3, game.Carol.Zones.Hand.Count);
        Assert.Empty(game.Bob.Zones.Hand.GetCards());
    }

    [Fact]
    public async Task ReplayRestoresThePendingHitAndDrawsTheSameCards()
    {
        const int seed = 348809157;
        static GameFacade Position() => LiveTable.Create(new Seat(Battlefield: [Fear]), new Seat(), new Seat(), new Seat()).Facade;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var sub = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed));
        var source = Assert.Single(live.Alice.Zones.Battlefield.GetCards());
        var offer = await Next(prompts);
        while (live.LiveStack.Top is not TriggeredAbility)
        {
            var command = offer.AttackOptions?.Any(option => option.AttackerId == source.InstanceId) == true
                ? new DeclareAttackersCommand([new(source.InstanceId, live.Seats[3].Id)])
                : SnapshotReplayTests.NextCommand(live, offer);
            offer = await Answer(live, prompts, offer, command);
        }

        var firing = Assert.IsType<TriggeredAbility>(live.LiveStack.Top);
        Assert.Equal(2, firing.TriggeringAmount);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            facade => facade.SubscribePrompts(prompt => replayPrompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var restored = await Next(replayPrompts);
        while (replayPrompts.Reader.TryRead(out var newer)) restored = newer;
        var restoredFiring = Assert.IsType<TriggeredAbility>(replay.LiveStack.Top);
        Assert.Equal((firing.Id, firing.SourceObject, firing.TriggeringAmount, firing.TriggeringPlayer?.Id),
            (restoredFiring.Id, restoredFiring.SourceObject, restoredFiring.TriggeringAmount, restoredFiring.TriggeringPlayer?.Id));

        Assert.Equal(await Finish(live, prompts, offer), await Finish(replay, replayPrompts, restored));

        static Task<PromptDto> Next(Channel<PromptDto> queue) => queue.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        static async Task<PromptDto> Answer(GameFacade facade, Channel<PromptDto> queue, PromptDto prompt, GameCommand command)
        {
            await facade.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            return await Next(queue);
        }

        static async Task<string> Finish(GameFacade facade, Channel<PromptDto> queue, PromptDto prompt)
        {
            var hand = facade.Alice.Zones.Hand.Count;
            while (facade.LiveStack.Count > 0)
                prompt = await Answer(facade, queue, prompt, new PassPriorityCommand());
            Assert.Equal(hand + 2, facade.Alice.Zones.Hand.Count);
            return StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount);
        }
    }
}
