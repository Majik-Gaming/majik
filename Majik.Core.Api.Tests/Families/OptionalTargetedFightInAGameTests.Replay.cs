using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class OptionalTargetedFightInAGameTests
{
    private const int ReplaySeed = 317;
    private const string Fighter = "Craw Wurm";
    private const string OpposingFighter = "Grizzly Bears";

    [Theory]
    [InlineData(2, true)]
    [InlineData(4, false)]
    public async Task AChoiceCanBeReplayedAndForkedWithADifferentAnswer(int seats, bool accepts)
    {
        using var live = FightPosition(seats);
        var livePrompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => livePrompts.Writer.TryWrite(prompt));
        var offer = await FightOffer(live, livePrompts);
        var refs = FightTargets(live);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;

        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, () => FightPosition(seats),
            facade => facade.SubscribePrompts(prompt => replayPrompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var restored = await Current(replayPrompts);
        Assert.Equal(offer.YesNoView, restored.YesNoView);
        Assert.Equal(offer.PlayerId, restored.PlayerId);
        Assert.Equal(refs, FightTargets(replay));

        var forkPrompts = Channel.CreateUnbounded<PromptDto>();
        using var fork = await GameFacade.FromSnapshot(saved, () => FightPosition(seats),
            facade => facade.SubscribePrompts(prompt => forkPrompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var forkOffer = await Current(forkPrompts);
        Assert.Equal(offer.YesNoView, forkOffer.YesNoView);
        await Answer(fork, forkPrompts, forkOffer, new ChooseYesNoCommand(!accepts));
        Assert.Equal(accepts ? ZoneType.Battlefield : ZoneType.Graveyard, OpponentZone(fork));
        Assert.Equal(ZoneType.Battlefield, OpponentZone(live));

        await Answer(live, livePrompts, offer, new ChooseYesNoCommand(accepts));
        await Answer(replay, replayPrompts, restored, new ChooseYesNoCommand(accepts));
        Assert.Equal(accepts ? ZoneType.Graveyard : ZoneType.Battlefield, OpponentZone(live));
        Assert.Equal(StateFingerprint.Of(live.Seats, live.LiveStack, live.Triggers.PendingCount),
            StateFingerprint.Of(replay.Seats, replay.LiveStack, replay.Triggers.PendingCount));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ReplayingTheFightChoiceRecreatesBothDeathFirings(int seats)
    {
        using var live = FightPosition(seats, watchDeaths: true);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscribe = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var offer = await FightOffer(live, prompts, watchDeaths: true);
        var refs = FightTargets(live);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;

        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, () => FightPosition(seats, watchDeaths: true),
            facade => facade.SubscribePrompts(prompt => replayPrompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var replayOffer = await Current(replayPrompts);
        Assert.Equal(offer.YesNoView, replayOffer.YesNoView);
        Assert.Equal(refs, FightTargets(replay));

        var liveDraws = await AcceptAndDraw(live, prompts, offer);
        var replayDraws = await AcceptAndDraw(replay, replayPrompts, replayOffer);
        Assert.Equal(2, liveDraws.Count);
        Assert.Equal(liveDraws, replayDraws);
        Assert.Equal(StateFingerprint.Of(live.Seats, live.LiveStack, live.Triggers.PendingCount),
            StateFingerprint.Of(replay.Seats, replay.LiveStack, replay.Triggers.PendingCount));
    }

    private static async Task<List<ObjectRef>> AcceptAndDraw(GameFacade facade, Channel<PromptDto> prompts, PromptDto offer)
    {
        List<ObjectRef> draws = [];
        facade.EventBus.Subscribe<CardDrawnEvent>(draw =>
        {
            if (draw.Player == facade.Alice && draw.Card is Card card) draws.Add(card.Ref);
        });
        var prompt = await Answer(facade, prompts, offer, new ChooseYesNoCommand(true));
        while (facade.LiveStack.Count > 0 || facade.Triggers.PendingCount > 0
            || prompt.ExpectedKinds.Contains(nameof(OrderTriggersCommand)))
            prompt = await Answer(facade, prompts, prompt, SnapshotReplayTests.NextCommand(facade, prompt));
        return draws;
    }

    [Fact]
    public async Task OpponentConcedingDuringTheResolutionChoiceCancelsTheFight()
    {
        using var live = FightPosition(4);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await FightOffer(live, prompts);

        await live.ConcedeAsync(live.Seats[^1].Id).WaitAsync(HangGuard.Bound);
        var next = await Next(prompts);

        Assert.True(live.Seats[^1].HasLost);
        Assert.Null(next.YesNoView);
        var fighter = Assert.IsAssignableFrom<Permanent>(live.Alice.Zones.Battlefield.CardsView.Single(card => card.Name == Fighter));
        Assert.Equal(0, fighter.MarkedDamage);
    }

    [Fact]
    public async Task ACreatureThatComesBackAsItsControllerConcedesCanStillFight()
    {
        // CR 608.2b judged both targets before the question; the change of controller comes after it (CR 800.4a, 701.14b).
        using var live = FightPosition(4, borrowed: true);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await FightOffer(live, prompts);

        await live.ConcedeAsync(live.Seats[^1].Id).WaitAsync(HangGuard.Bound);
        var again = await Next(prompts);

        Assert.Equal($"Have {Fighter} fight {OpposingFighter}?", again.YesNoView?.Question);
        Assert.Contains(live.Alice.Zones.Battlefield.CardsView, card => card.Name == OpposingFighter);
        await Answer(live, prompts, again, new ChooseYesNoCommand(true));
        Assert.Contains(live.Alice.Zones.Graveyard.CardsView, card => card.Name == OpposingFighter);
    }

    private static GameFacade FightPosition(int seats, bool borrowed = false, bool watchDeaths = false)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(ReplaySeed));
        var mine = new Seat(Battlefield: borrowed ? ["Forest", Fighter, OpposingFighter]
            : ["Forest", watchDeaths ? OpposingFighter : Fighter]);
        var theirs = borrowed ? new Seat() : new Seat(Battlefield: [OpposingFighter]);
        var table = (seats == 2 ? LiveTable.Create(mine, theirs) : LiveTable.Create(mine, new Seat(), new Seat(), theirs)).Facade;
        if (borrowed)
            table.Game.Services.Effects.Register(ControlEffects.Gain(
                (Permanent)table.Alice.Zones.Battlefield.CardsView.Single(card => card.Name == OpposingFighter), table.Seats[^1]));
        var frame = watchDeaths ? Frame(TargetedFightInstructionGame.FightAndWatch) : Frame();
        var source = DefinitionBuild.Build(CardDefinition.Creature(Fixture, "{G}", 1, 4).WithAbility(frame).Build(), table.Alice);
        StartingPosition.Put(table, table.Alice, source, ZoneType.Hand);
        return table;
    }

    private static async Task<PromptDto> FightOffer(GameFacade game, Channel<PromptDto> prompts, bool watchDeaths = false)
    {
        var source = game.Alice.Zones.Hand.CardsView.Single(card => card.Name == Fixture);
        await game.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(ReplaySeed));
        var prompt = await Next(prompts);
        while (prompt.YesNoView is null)
        {
            var command = prompt.LegalActions?.CastableCardIds.Contains(source.InstanceId) == true ? LiveTable.Cast(source)
                : prompt.TargetsView is not null ? new ChooseTargetsCommand([Assert.Single(prompt.Candidates!).InstanceId])
                : prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
                : SnapshotReplayTests.NextCommand(game, prompt);
            prompt = await Answer(game, prompts, prompt, command);
        }

        Assert.Equal($"Have {(watchDeaths ? OpposingFighter : Fighter)} fight {OpposingFighter}?", prompt.YesNoView.Question);
        return prompt;
    }

    private static ObjectRef[] FightTargets(GameFacade game) =>
        Assert.IsType<TriggeredAbility>(game.LiveStack.CurrentlyResolving).ChosenTargets
            .Select(slot => Assert.IsAssignableFrom<Card>(Assert.Single(slot)).Ref).ToArray();

    private static ZoneType OpponentZone(GameFacade game)
    {
        var owner = game.Seats[^1];
        return owner.Zones.Graveyard.CardsView.Any(card => card.Name == OpposingFighter) ? ZoneType.Graveyard
            : Assert.Single(owner.Zones.Battlefield.CardsView, card => card.Name == OpposingFighter).Zone;
    }

    private static async Task<PromptDto> Current(Channel<PromptDto> prompts)
    {
        var result = await Next(prompts);
        while (prompts.Reader.TryRead(out var newer)) result = newer;
        return result;
    }

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, GameCommand answer)
    {
        await game.SubmitAsync(answer with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }
}
