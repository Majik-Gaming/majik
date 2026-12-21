using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class LinkedCreatureTypeLibraryInAGameTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACopiedHornsChoiceAndItsWaitingOrStackedFiringSurviveNestedForks(bool stacked)
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var you = game.Carol;
        var original = await CastHorn(game, game.Alice, "Dragon");
        game.Script(you).QueueFromPile(original);
        ChooseType(game, you, "Giant");
        var copy = Assert.IsAssignableFrom<Permanent>(await game.EnterAsync(you, "Sculpting Steel"));
        var spell = game.Place(you, "Hill Giant", ZoneType.Hand);
        var top = PutOnTop(game, you, "Hill Giant");
        game.SetTurn(you);
        game.Services.EventBus.Publish(new StepStartedEvent(StepStateType.Upkeep, you));
        var firing = Assert.IsType<TriggeredAbility>(Assert.Single(game.Services.Triggers.WaitingOrDelayed));
        Assert.Equal(copy.Ref, firing.SourceObject);
        if (stacked) await Announce(game, you);

        var fork = Copy(game.Game);
        var child = Copy(fork.Game);
        var childActor = child.Game.Players[2];
        var childCopy = (Permanent)child.State.CardMap[copy.InstanceId];
        var childTop = child.State.CardMap[top.InstanceId];
        var childSpell = child.State.CardMap[spell.InstanceId];
        var childFiring = Assert.IsType<TriggeredAbility>(stacked
            ? child.Game.Services.Stack.Top
            : Assert.Single(child.Game.Services.Triggers.WaitingOrDelayed));

        Assert.Equal(copy.Ref, childFiring.SourceObject);
        Assert.Same(childCopy, childFiring.Source);
        Assert.Same(childActor, childFiring.Controller);
        Assert.Equal("Giant", CreatureTypes.ChosenFor(childCopy));
        using (child.Game.EnterScope())
            Assert.Equal(ManaCost.Parse("2R"), CostReduction.GetEffectiveCost(childSpell, childActor, child.Game.Players));

        using (child.UncheckedDriver.Open()) await child.UncheckedDriver.PriorityRoundAsync();
        Assert.Equal(ZoneType.Hand, childTop.Zone);
        Assert.Equal(ZoneType.Library, fork.State.CardMap[top.InstanceId].Zone);
        Assert.Equal(ZoneType.Library, top.Zone);

        SandboxGame Copy(Majik.Core.Game.Game prior)
        {
            var result = SandboxGame.From(prior.Players, new GameRandom(304),
                _ => new ScriptedAgent { PlainAnswers = true }, prior.Services.Stack, prior.Services.TurnState,
                EmbeddedCardRepository.Shared);
            Assert.True(result.State.IsComplete);
            return result;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheFourthSeatsPrivateUpkeepPickReplaysWithItsChosenType(bool take)
    {
        const int seed = 349453094;
        static GameFacade Position() => LiveTable.Create(new Seat(), new Seat(), new Seat(),
            new Seat(Hand: [Horn], Battlefield: ["Forest", "Forest", "Forest"],
                Library: [.. Enumerable.Repeat("Shivan Dragon", 20)], Wastes: 0)).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var actor = live.Seats[3];
        var horn = Assert.Single(actor.Zones.Hand.CardsView, card => card.Name == Horn);
        await live.StartFullGameAsync(firstPlayerSlot: 3, maxTurns: 5, rng: new GameRandom(seed));

        var offer = await Next(prompts);
        for (var answer = 0; offer.LibraryView is null && answer < 256; answer++)
        {
            var command = offer.ChoiceOptions?.SingleOrDefault(option => option.Label == "Dragon") is { } dragon
                ? new ChoiceCommand(offer.ChoiceView!.Kind, [dragon.Id])
                : offer.ExpectedKinds.Contains(nameof(ChooseManaCommand))
                    ? new ChooseManaCommand([])
                    : offer.PlayerId == actor.Id && offer.LegalActions?.CastableCardIds.Contains(horn.InstanceId) == true
                        && horn.Zone == ZoneType.Hand
                        ? LiveTable.Cast(horn)
                        : SnapshotReplayTests.NextCommand(live, offer);
            offer = await Answer(live, prompts, offer, command);
        }

        var top = Assert.Single(Assert.IsAssignableFrom<IReadOnlyList<CardSnapshotDto>>(offer.LibraryView));
        Assert.Equal(actor.Id, offer.PlayerId);
        Assert.Equal("Shivan Dragon", top.Name);
        Assert.Equal("Dragon", CreatureTypes.ChosenFor(horn));
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var repeated = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(snapshot, Position,
            facade => facade.SubscribePrompts(prompt => repeated.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var restored = await Next(repeated);
        while (repeated.Reader.TryRead(out var newer)) restored = newer;

        Assert.Equal(await Finish(live, prompts, offer), await Finish(replay, repeated, restored));

        async Task<string> Finish(GameFacade game, Channel<PromptDto> channel, PromptDto choice)
        {
            var who = game.Seats[3];
            var lookedAt = who.Zones.Library.CardsView[0];
            var source = Assert.Single(who.Zones.Battlefield.CardsView, card => card.InstanceId == horn.InstanceId);
            Assert.Equal("Dragon", CreatureTypes.ChosenFor(source));
            Assert.Equal(top.InstanceId, lookedAt.InstanceId);
            Assert.Equal(top.InstanceId, Assert.Single(choice.LibraryView!).InstanceId);
            Assert.Equal(top.InstanceId, Assert.Single(choice.Candidates!).InstanceId);
            Assert.Same(who, Assert.IsType<TriggeredAbility>(game.LiveStack.CurrentlyResolving).Controller);
            Assert.Equal(who.Id, choice.PlayerId);
            Assert.True(HiddenZoneReveals.GrantsSight(lookedAt, who));
            Assert.All(game.Seats.Take(3), viewer => Assert.False(HiddenZoneReveals.GrantsSight(lookedAt, viewer)));
            await Answer(game, channel, choice, new ChooseLibraryPickCommand(take ? top.InstanceId : null));
            Assert.Equal(take ? ZoneType.Hand : ZoneType.Library, lookedAt.Zone);
            return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
        }
    }

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }
}
