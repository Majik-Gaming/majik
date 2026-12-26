using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class PyreswipeHawkInAGameTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AWaitingOrStackedFiringAndItsActiveDurationAreIndependentInNestedForks(bool stacked)
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var you = game.Carol;
        var source = (Permanent)game.Place(you, Hawk);
        var target = (Permanent)game.Place(game.Bob, "Mind Stone");
        await SpendFive(game, you);
        await CastCrossingSpell(game, you);
        var waiting = Assert.IsType<TriggeredAbility>(Assert.Single(game.Services.Triggers.WaitingOrDelayed));
        if (stacked)
        {
            game.Script(you).QueueTargets([target]);
            await Announce(game, you);
        }

        var fork = Copy(game.Game);
        var forkTarget = (Permanent)fork.State.CardMap[target.InstanceId];
        var forkSource = (Permanent)fork.State.CardMap[source.InstanceId];
        var forkOwner = fork.Game.Players[1];
        var forkYou = fork.Game.Players[2];
        var occurrence = Assert.IsType<TriggeredAbility>(stacked
            ? fork.Game.Services.Stack.Top : Assert.Single(fork.Game.Services.Triggers.WaitingOrDelayed));
        Assert.Equal(waiting.Id, occurrence.Id);
        Assert.Equal(source.Ref, occurrence.SourceObject);
        Assert.Same(forkSource, occurrence.Source);
        Assert.Same(forkYou, occurrence.Controller);
        if (stacked)
            Assert.Same(forkTarget, Assert.Single(Assert.Single(occurrence.ChosenTargets)));

        using (fork.UncheckedDriver.Open()) await fork.UncheckedDriver.PriorityRoundAsync();
        Assert.Same(forkYou, forkTarget.Controller);
        Assert.Same(game.Bob, target.Controller);

        var child = Copy(fork.Game);
        var childSource = (Permanent)child.State.CardMap[source.InstanceId];
        var childTarget = child.State.CardMap[target.InstanceId];
        using (child.Game.EnterScope())
        {
            childSource.ChangeController(child.Game.Players[0]);
            Assert.Same(child.Game.Players[1], childTarget.Controller);
            childSource.ChangeController(child.Game.Players[2]);
        }
        Assert.Same(child.Game.Players[1], childTarget.Controller);
        Assert.Same(forkYou, forkTarget.Controller);

        using (fork.Game.EnterScope())
            fork.Game.Services.Zones.MoveCard(forkSource, ZoneType.Battlefield, ZoneType.Exile);
        Assert.Same(forkOwner, forkTarget.Controller);
        Assert.Same(you, source.Controller);
        Assert.Same(game.Bob, target.Controller);

        SandboxGame Copy(Majik.Core.Game.Game original)
        {
            var agents = new Dictionary<Guid, ScriptedAgent>();
            var copy = SandboxGame.From(original.Players, new GameRandom(17), seat =>
            {
                var script = new ScriptedAgent { PlainAnswers = true };
                agents.Add(seat.Id, script);
                return script;
            }, original.Services.Stack, original.Services.TurnState, EmbeddedCardRepository.Shared);
            Assert.True(copy.State.IsComplete);
            if (!stacked && copy.Game.Services.Triggers.PendingCount > 0)
                agents[you.Id].QueueTargets([copy.State.CardMap[target.InstanceId]]);
            return copy;
        }
    }

    [Fact]
    public async Task AStackedAttackUsesTheForksOwnCurrentArtifacts()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var source = Table.Of(game).Put(Hawk);
        game.Place(game.Alice, "Mind Stone");
        var creature = (Permanent)game.Place(game.Alice, "Colossal Dreadmaw");
        SandboxGame? held = null;
        await VerifyAttack(game, game.Alice, source, expectedPower: 6,
            respond: () => held = CopyAttack(game.Game));
        var fork = Assert.IsType<SandboxGame>(held);
        var child = CopyAttack(fork.Game);
        var childSource = (Permanent)child.State.CardMap[source.InstanceId];
        var childArtifact = (Permanent)child.State.CardMap[creature.InstanceId];
        var trigger = Assert.IsType<TriggeredAbility>(child.Game.Services.Stack.Top);
        Assert.Same(childSource, trigger.Source);
        Assert.Equal(source.Ref, trigger.SourceObject);
        using (child.Game.EnterScope())
            child.Game.Services.Effects.Register(TypeEffects.AddType(childArtifact, CardType.Artifact));

        using (child.UncheckedDriver.Open()) await child.UncheckedDriver.PriorityRoundAsync();
        Assert.Equal(10, childSource.GetEffectivePower());
        Assert.False(CurrentCharacteristics.HasType(creature, CardType.Artifact));
        Assert.Equal(4, source.GetEffectivePower());
        Assert.IsType<TriggeredAbility>(fork.Game.Services.Stack.Top);

        static SandboxGame CopyAttack(Majik.Core.Game.Game game) =>
            SandboxGame.From(game.Players, new GameRandom(289),
                _ => new ScriptedAgent { PlainAnswers = true }, game.Services.Stack, game.Services.TurnState,
                EmbeddedCardRepository.Shared);
    }

    [Fact]
    public async Task ExpendReplaysAtTheFourthSeatTargetChoiceAndWithTheOccurrenceStacked()
    {
        const int seed = 349421858;
        const string cast = "Colossal Dreadmaw";
        const string prize = "Mind Stone";
        static GameFacade Position() => LiveTable.Create(
            new Seat(Battlefield: ["Darksteel Ingot"]), new Seat(Battlefield: ["Grizzly Bears"]),
            new Seat(Battlefield: [prize]),
            new Seat(Hand: [cast], Battlefield: [Hawk, "Forest", "Forest", "Forest", "Forest", "Forest", "Forest"])).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 3, maxTurns: 1, rng: new GameRandom(seed));

        var actor = live.Seats[3];
        var spell = Assert.Single(actor.Zones.Hand.CardsView, card => card.Name == cast);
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

        var targetId = Assert.Single(live.Seats[2].Zones.Battlefield.CardsView, card => card.Name == prize).InstanceId;
        AssertPrompt(live, offer);
        var choosing = Save(live);
        offer = await Answer(live, prompts, offer, new ChooseTargetsCommand([targetId]));
        var firing = AssertStacked(live);
        var stacked = Save(live);
        var expected = await Finish(live, prompts, offer);

        foreach (var (checkpoint, beforeChoice) in new[] { (choosing, true), (stacked, false) })
        {
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            var messages = Channel.CreateUnbounded<PromptDto>();
            using var replay = await GameFacade.FromSnapshot(checkpoint, Position,
                facade => facade.SubscribePrompts(prompt => messages.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
            var restored = await Next(messages);
            while (messages.Reader.TryRead(out var later)) restored = later;
            if (beforeChoice)
            {
                AssertPrompt(replay, restored);
                restored = await Answer(replay, messages, restored, new ChooseTargetsCommand([targetId]));
            }
            var occurrence = AssertStacked(replay);
            Assert.Equal((firing.Id, firing.SourceObject, firing.Controller.Id),
                (occurrence.Id, occurrence.SourceObject, occurrence.Controller.Id));
            Assert.Equal(expected, await Finish(replay, messages, restored));
        }

        void AssertPrompt(GameFacade game, PromptDto prompt)
        {
            Assert.Equal(game.Seats[3].Id, prompt.PlayerId);
            var targets = Assert.IsType<TargetsViewDto>(prompt.TargetsView);
            Assert.Equal((0, 1), (targets.MinTargets, targets.MaxTargets));
            var other = Assert.Single(game.Seats[0].Zones.Battlefield.CardsView, card => card.Name == "Darksteel Ingot");
            Assert.Equivalent(new[] { targetId, other.InstanceId },
                prompt.Candidates!.Select(card => card.InstanceId).ToArray(), strict: true);
            Assert.Equal(6, game.Seats[3].ManaSpentOnSpellsThisTurn);
        }

        TriggeredAbility AssertStacked(GameFacade game)
        {
            var ability = Assert.IsType<TriggeredAbility>(game.LiveStack.Top);
            Assert.Same(game.Seats[3], ability.Controller);
            var target = Assert.IsAssignableFrom<Card>(Assert.Single(Assert.Single(ability.ChosenTargets)));
            Assert.Equal(targetId, target.InstanceId);
            Assert.Equal(target.Ref, Assert.Single(Assert.Single(ability.HeldTargetsForChange.Slots)).Object);
            return ability;
        }

        async Task<string> Finish(GameFacade game, Channel<PromptDto> flow, PromptDto prompt)
        {
            for (var answer = 0; !game.LiveStack.IsEmpty && answer < 32; answer++)
                prompt = await Answer(game, flow, prompt, new PassPriorityCommand());
            Assert.True(game.LiveStack.IsEmpty);
            var taken = Assert.Single(game.Seats[3].Zones.Battlefield.CardsView, card => card.InstanceId == targetId);
            Assert.Same(game.Seats[3], taken.Controller);
            Assert.Same(game.Seats[2], taken.Owner);
            return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
        }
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
}
