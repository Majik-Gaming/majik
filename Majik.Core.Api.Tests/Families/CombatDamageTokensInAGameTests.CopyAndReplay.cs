using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CombatDamageTokensInAGameTests
{
    [Fact]
    [ProvesFamily(Family, Scenario.Copy, Partition = Partition)]
    public async Task ACloneOfAntManGetsItsOwnFiringAndTheForkResolvesItsOwnCopy()
    {
        using var game = new TestGame(bob: new(Deck: ScenarioKit.Library), carol: new());
        var original = game.Place(game.Alice, AntMan);
        game.Script(game.Bob).QueueFromPile(original);
        var clone = (Permanent)await game.EnterAsync(game.Bob, "Clone");
        SandboxGame? fork = null;
        game.Script(game.Bob).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            var firing = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
            Assert.Equal(clone.Ref, firing.SourceObject);
            fork = SandboxGame.From(game.Players, new GameRandom(349687973), _ => new ScriptedAgent { PlainAnswers = true },
                game.Services.Stack, game.Services.TurnState, game.Services.Cards);
            Assert.True(fork.State.IsComplete);
            var carried = Assert.IsType<TriggeredAbility>(fork.Game.Services.Stack.Top);
            Assert.Equal(Receipt(firing), Receipt(carried));
            Assert.Same(fork.Game.Players[2], carried.TriggeringPlayer);
            Assert.Same(fork.Game.Players[1], carried.Controller);
            return PriorityAction.Pass;
        });

        await Attack(game, clone, game.Carol);

        AssertTokens(game.Alice, 0, tapped: false);
        AssertTokens(game.Bob, 1, tapped: false);
        var forkGame = Assert.IsType<SandboxGame>(fork);
        AssertTokens(forkGame.Game.Players[1], 0, tapped: false);
        using (forkGame.UncheckedDriver.Open()) await forkGame.UncheckedDriver.PriorityRoundAsync();
        AssertTokens(forkGame.Game.Players[1], 1, tapped: false);
        AssertTokens(game.Bob, 1, tapped: false);
    }

    [Fact]
    public async Task TheCopiedCombatTriggerModeKeepsTheDamageCountForItsNewController()
    {
        using var game = NewGame(threeSeats: true);
        var row = game.Services.Cards!.GetByName(Bandit)!;
        var line = PrintedLines.Of(row).Single(line => line.RecordText.StartsWith("Whenever ", StringComparison.Ordinal));
        var frame = Grammar.Engine.ReadLine<TriggeredAbilityDef>(line.RecordText, row, out _)!;
        var modes = new EffectDef.Modal(1, 1, Seq.Of(
            new ModeDef("Create that many tapped Treasure tokens.", default, frame.Effect),
            new ModeDef("Draw a card.", default, new EffectDef.Draw(QuantityDef.Of(1)))));
        var attacker = Put(game, new TriggeredAbilityDef(frame.When, modes));
        game.Script(game.Alice).QueueMode(0);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            var entry = Assert.Single(game.Services.Stack.TargetableEntries().OfType<StackEntry>());
            var firing = Assert.IsType<TriggeredAbility>(entry.Object);
            var copy = OntoTheStack.CopyTriggeredMode(game.Services.Stack, entry, game.Carol, game.Services.EventBus);
            Assert.Equal((firing.SourceObject, game.Bob, 2), (copy.SourceObject, copy.TriggeringPlayer, copy.TriggeringAmount));
            Assert.Same(game.Carol, copy.Controller);
            return PriorityAction.Pass;
        });

        await Attack(game, attacker, game.Bob);

        AssertTokens(game.Alice, 2, tapped: true);
        AssertTokens(game.Carol, 2, tapped: true);
        AssertTokens(game.Bob, 0, tapped: true);
    }

    [Theory]
    [InlineData(Bandit, 2, true)]
    [InlineData("Elsha, Threefold Master", 1, false)]
    public async Task AStackedHitReplaysWithTheSameReceiptAndTokens(string name, int damage, bool tappedTreasures)
    {
        const int seed = 349687973;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var livePrompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => livePrompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed));
        var attacker = live.Alice.Zones.Battlefield.GetCards().Single(card => card.Name == name);
        var offer = await Next(livePrompts);
        while (live.LiveStack.Top is not TriggeredAbility)
        {
            var command = offer.AttackOptions?.Any(option => option.AttackerId == attacker.InstanceId) == true
                ? new DeclareAttackersCommand([new(attacker.InstanceId, live.Bob.Id)])
                : SnapshotReplayTests.NextCommand(live, offer);
            offer = await Answer(live, livePrompts, offer, command);
        }

        var firing = Assert.IsType<TriggeredAbility>(live.LiveStack.Top);
        Assert.Equal(damage, firing.TriggeringAmount);
        Assert.Same(live.Bob, firing.TriggeringPlayer);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            facade => facade.SubscribePrompts(prompt => replayPrompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var restoredOffer = await Next(replayPrompts);
        while (replayPrompts.Reader.TryRead(out var newer)) restoredOffer = newer;
        Assert.Equal(Receipt(firing), Receipt(Assert.IsType<TriggeredAbility>(replay.LiveStack.Top)));

        Assert.Equal(await Finish(live, livePrompts, offer), await Finish(replay, replayPrompts, restoredOffer));

        GameFacade Position() => LiveTable.Create(new Seat(Battlefield: [name]), new Seat()).Facade;
        static Task<PromptDto> Next(Channel<PromptDto> queue) => queue.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> queue, PromptDto offer, GameCommand command)
        {
            await game.SubmitAsync(command with { PlayerId = offer.PlayerId }).WaitAsync(HangGuard.Bound);
            return await Next(queue);
        }
        async Task<string> Finish(GameFacade game, Channel<PromptDto> queue, PromptDto offer)
        {
            while (game.CurrentPhase == StepStateType.CombatDamage)
                offer = await Answer(game, queue, offer, new PassPriorityCommand());
            if (tappedTreasures) AssertTokens(game.Alice, damage, tapped: true);
            else Assert.Equal(damage, game.Alice.Zones.Battlefield.CardsView.Count(card => card.Name == "Monk Token"));
            Assert.Equal(20 - damage, game.Bob.LifeTotal);
            return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount);
        }
    }

    private static (Guid Id, ObjectRef? Source, Guid Controller, Guid? Recipient, int? Amount) Receipt(TriggeredAbility firing) =>
        (firing.Id, firing.SourceObject, firing.Controller.Id, firing.TriggeringPlayer?.Id, firing.TriggeringAmount);
}
