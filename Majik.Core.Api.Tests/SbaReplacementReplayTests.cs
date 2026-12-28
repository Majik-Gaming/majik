using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

[Collection(FuzzCollection.Name)]
public sealed class SbaReplacementReplayTests
{
    [Theory]
    [InlineData(4, 0, false)]
    [InlineData(4, 1, false)]
    [InlineData(4, 2, false)]
    [InlineData(4, 0, true)]
    [InlineData(4, 1, true)]
    [InlineData(4, 2, true)]
    [InlineData(2, 1, false)]
    [InlineData(2, 1, true)]
    public async Task ConcessionRestartsOrEndsThePassForEitherReplacementQuestion(int seats, int leaving, bool order)
    {
        using var game = Build(seats, order);
        var cards = Victims(game);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var watch = game.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        var first = await Start(game, prompts.Reader);
        Assert.Equal(game.Alice.Id, first.PlayerId);
        await Answer(game, first);
        var second = await Next(prompts.Reader);
        Assert.Equal(game.Bob.Id, second.PlayerId);
        Assert.All(cards, card => Assert.Equal(ZoneType.Battlefield, card.Zone));

        await game.ConcedeAsync(game.Seats[leaving].Id).WaitAsync(HangGuard.Bound);
        if (seats == 2)
        {
            Assert.Same(game.Alice, game.Standing.Winner);
            Assert.All(cards, card => Assert.Equal(ZoneType.Battlefield, card.Zone));
            return;
        }
        foreach (var index in new[] { 1, 2 }.Where(index => index != leaving))
        {
            var next = await Next(prompts.Reader);
            Assert.Equal(game.Seats[index].Id, next.PlayerId);
            await Answer(game, next);
        }
        Assert.Same(game.Seats[leaving], Assert.Single(game.Game.Departures).Player);
        Assert.All(cards.Where((_, i) => i != leaving),
            card => Assert.Equal(order ? ZoneType.Hand : ZoneType.Command, card.Zone));
        Assert.True(cards[leaving].HasLeftTheGame);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task ForkAndSaveDuringAReplacementReproduceTheQuestionsAndMoves(int seats, bool order)
    {
        using var live = Build(seats, order);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var watch = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await Answer(live, await Start(live, prompts.Reader));
        var pending = await Next(prompts.Reader);
        var original = Victims(live);
        Assert.All(original, card => Assert.Equal(ZoneType.Battlefield, card.Zone));

        var fork = SandboxGame.From(live.Seats, new GameRandom(583), _ =>
        {
            var agent = new ScriptedAgent { PlainAnswers = true };
            if (order) agent.QueueReplacementOrder(0);
            else agent.QueueYesNo(true);
            return agent;
        }, liveStack: live.LiveStack, liveTurnState: live.Game.Services.TurnState);
        var asked = new List<string>();
        fork.Game.Services.Decisions.Decided += entry =>
        {
            if (entry.Decision is YesNo || entry.Decision.Context.Reason == DecisionReason.ReplacementOrder)
                asked.Add(entry.Decision.For.Name);
        };
        fork.Driver.SetPosition(fork.Game.Players[0], 1, StepStateType.PreCombatMain);
        using (fork.Driver.Open())
            await fork.Driver.PriorityRoundAsync().WaitAsync(HangGuard.Bound);
        Assert.Equal(original.Select(card => card.Owner!.Name), asked);
        Assert.All(fork.Game.Players.Take(3), player => Assert.Contains(
            order ? player.Zones.Hand.CardsView : player.Zones.Command.CardsView, card => card.Name != "Mountain"));
        Assert.All(original, card => Assert.Equal(ZoneType.Battlefield, card.Zone));

        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(snapshot, () => Build(seats, order),
            f => f.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        _ = await Next(replayPrompts.Reader);
        var replayPending = await Next(replayPrompts.Reader);
        for (var i = 1; i < original.Length; i++)
        {
            Assert.Equal(pending.YesNoView?.SourceCardName, replayPending.YesNoView?.SourceCardName);
            Assert.Equal(pending.ModeOptions, replayPending.ModeOptions);
            await Answer(live, pending);
            await Answer(replay, replayPending);
            if (i + 1 == original.Length) break;
            pending = await Next(prompts.Reader);
            replayPending = await Next(replayPrompts.Reader);
        }
        Assert.All(original, card => Assert.Equal(order ? ZoneType.Hand : ZoneType.Command, card.Zone));
        Assert.Equal(Fingerprint(live), Fingerprint(replay));
    }

    private static string Fingerprint(GameFacade game) =>
        Regex.Replace(StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount), "#[a-f0-9]{6}", "");

    private static Permanent[] Victims(GameFacade game) =>
        game.Seats.Take(3).Select(player => player.Zones.Battlefield.CardsView.OfType<Permanent>().Single()).ToArray();

    private static GameFacade Build(int seats, bool order = false)
    {
        var game = GameFacade.Create(CommanderGameThroughTheFacadeTests.Table(seats));
        using var scope = game.Game.EnterScope();
        foreach (var player in game.Seats.Take(3))
        {
            var card = order ? game.Game.CreateCard(player, "Grizzly Bears") : player.Zones.Command.CardsView.Single();
            Fx.DealDamage((Permanent)game.Place(player, card, ZoneType.Battlefield), 2);
        }
        game.Game.Services.Replacements.Register(Redirect(ZoneType.Hand));
        if (order) game.Game.Services.Replacements.Register(Redirect(ZoneType.Library));
        return game;
    }

    private static LambdaReplacement<ZoneMoveIntent> Redirect(ZoneType to) =>
        new(static (move, _) => move.FromZone == ZoneType.Battlefield && move.ToZone == ZoneType.Graveyard,
            (move, _) => move with { ToZone = to }, tag: $"Move to {to}");

    private static async Task<PromptDto> Start(GameFacade game, ChannelReader<PromptDto> prompts)
    {
        await game.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(583)).WaitAsync(HangGuard.Bound);
        while (true)
        {
            var next = await prompts.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            if (!next.ExpectedKinds.Contains(nameof(MulliganCommand))) return next;
            await game.SubmitAsync(new MulliganCommand(true) { PlayerId = next.PlayerId }).WaitAsync(HangGuard.Bound);
        }
    }

    private static async Task<PromptDto> Next(ChannelReader<PromptDto> prompts)
    {
        while (true)
        {
            var next = await prompts.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            if (next.ExpectedKinds.Contains(nameof(ChooseYesNoCommand)) || next.ExpectedKinds.Contains(nameof(ChooseModeCommand)))
                return next;
        }
    }

    private static Task Answer(GameFacade game, PromptDto prompt) => game.SubmitAsync(
        (prompt.YesNoView is not null ? (GameCommand)new ChooseYesNoCommand(true) : new ChooseModeCommand(0))
        with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
}
