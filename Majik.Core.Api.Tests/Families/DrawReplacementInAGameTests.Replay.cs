using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class DrawReplacementInAGameTests
{
    private const int ReplaySeed = 6604;

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheMiddleOfDrawThreeCanBeSavedReplayedAndForked(int seats)
    {
        using var live = ReplayPosition(seats);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var watch = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var first = await OpenDrawThree(live, prompts);
        var middle = await Answer(live, prompts, first, new ChooseYesNoCommand(false));

        Assert.Equal(Question, middle.YesNoView?.Question);
        Assert.Equal(1, live.Seats[1].CardsDrawnThisTurn);
        var pending = Fingerprint(live);
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var restoredPrompts = Channel.CreateUnbounded<PromptDto>();
        using var restored = await Restore();
        var replayMiddle = await Current(restoredPrompts);
        Assert.Equal(middle.YesNoView, replayMiddle.YesNoView);
        Assert.Equal(live.LiveStack.CurrentlyResolving!.Id, restored.LiveStack.CurrentlyResolving!.Id);
        Assert.Equal(pending, Fingerprint(restored));

        var forkPrompts = Channel.CreateUnbounded<PromptDto>();
        using var fork = await GameFacade.FromSnapshot(snapshot, () => ReplayPosition(seats),
            facade => facade.SubscribePrompts(next => forkPrompts.Writer.TryWrite(next))).WaitAsync(HangGuard.Bound);
        var forkMiddle = await Current(forkPrompts);
        var forkLast = await Answer(fork, forkPrompts, forkMiddle, new ChooseYesNoCommand(false));
        await Answer(fork, forkPrompts, forkLast, new ChooseYesNoCommand(false));
        Assert.Equal(3, fork.Seats[1].CardsDrawnThisTurn);
        Assert.Equal(pending, Fingerprint(live));

        var liveDraws = ObserveDraws(live);
        var replayDraws = ObserveDraws(restored);
        var liveLast = await Answer(live, prompts, middle, new ChooseYesNoCommand(true));
        var replayLast = await Answer(restored, restoredPrompts, replayMiddle, new ChooseYesNoCommand(true));
        Assert.Equal(liveLast.YesNoView, replayLast.YesNoView);
        await Answer(live, prompts, liveLast, new ChooseYesNoCommand(false));
        await Answer(restored, restoredPrompts, replayLast, new ChooseYesNoCommand(false));

        Assert.Equal(24, live.Seats[1].LifeTotal);
        Assert.Equal(2, live.Seats[1].CardsDrawnThisTurn);
        Assert.Single(liveDraws, draw => draw.Player == live.Seats[1].Id);
        Assert.Equal(liveDraws, replayDraws);
        Assert.Equal(Fingerprint(live), Fingerprint(restored));

        Task<GameFacade> Restore() => GameFacade.FromSnapshot(snapshot, () => ReplayPosition(seats),
            facade => facade.SubscribePrompts(next => restoredPrompts.Writer.TryWrite(next))).WaitAsync(HangGuard.Bound);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ConcedingInTheFacadeRetiresTheDrawersPromptAndRemainingDraws(int seats)
    {
        using var game = ReplayPosition(seats);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var watching = game.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var offer = await OpenDrawThree(game, prompts);
        var drawer = game.Seats[1];
        var drawn = ObserveDraws(game);
        Assert.Equal(drawer.Id, offer.PlayerId);

        await game.ConcedeAsync(drawer.Id).WaitAsync(HangGuard.Bound);

        Assert.True(drawer.HasLost);
        Assert.Equal(0, drawer.CardsDrawnThisTurn);
        if (seats > 2)
        {
            var next = await Current(prompts);
            Assert.NotEqual(drawer.Id, next.PlayerId);
            Assert.NotEqual(Question, next.YesNoView?.Question);
        }
        Assert.DoesNotContain(drawn, draw => draw.Player == drawer.Id);
    }

    private static GameFacade ReplayPosition(int seats, bool reveal = false)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(ReplaySeed));
        var repo = EmbeddedCardRepository.Shared;
        var setup = Enumerable.Range(0, seats).Select(seat => new SeatSetup($"Seat {seat + 1}",
            Enumerable.Range(0, 24).Select(_ => DeckCardShellBuilder.Build(repo.GetByName("Forest")!)).ToArray())).ToArray();
        var game = GameFacade.Create(new GameSetup(setup, repo, new GameOptions()));
        var effect = new EffectDef.PlayersDraw(new Drawers.Each(DamagedPlayers.Each), QuantityDef.Of(3));
        game.Game.Place(game.Alice, DefinitionBuild.Build(DrawSpell(effect), game.Alice), ZoneType.Hand);
        var drawer = game.Seats[1];
        var replacement = reveal ? game.Game.CreateCard(drawer, Chekov)
            : ReplacementCard(drawer, "Life instead", GainLife(4), Question);
        game.Game.Place(drawer, replacement, ZoneType.Battlefield);
        return game;
    }

    private static async Task<PromptDto> OpenDrawThree(GameFacade game, Channel<PromptDto> prompts,
        Func<PromptDto, bool>? offered = null)
    {
        offered ??= static prompt => prompt.YesNoView?.Question == Question;
        await game.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(ReplaySeed));
        var prompt = await Current(prompts);
        var spell = game.Alice.Zones.Hand.CardsView.Single(card => card.Name == "Draw fixture");
        for (var attempt = 0; !offered(prompt); attempt++)
        {
            Assert.True(attempt < 60);
            var command = prompt.PlayerId == game.Alice.Id && spell.Zone == ZoneType.Hand
                && prompt.ExpectedKinds.Contains(nameof(CastSpellCommand))
                ? LiveTable.Cast(spell)
                : SnapshotReplayTests.NextCommand(game, prompt);
            prompt = await Answer(game, prompts, prompt, command);
        }
        return prompt;
    }

    private static async Task<PromptDto> Current(Channel<PromptDto> prompts)
    {
        var prompt = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        while (prompts.Reader.TryRead(out var next)) prompt = next;
        return prompt;
    }

    private static async Task<PromptDto> Answer(GameFacade facade, Channel<PromptDto> prompts, PromptDto prompt, GameCommand command)
    {
        await facade.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Current(prompts);
    }

    private static string Fingerprint(GameFacade game) =>
        StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);

    private static List<(Guid Player, Guid Card, int Ordinal)> ObserveDraws(GameFacade game)
    {
        var draws = new List<(Guid, Guid, int)>();
        game.EventBus.Subscribe<CardDrawnEvent>(e => draws.Add((e.Player.Id, e.Card.InstanceId, e.Ordinal)));
        return draws;
    }
}
