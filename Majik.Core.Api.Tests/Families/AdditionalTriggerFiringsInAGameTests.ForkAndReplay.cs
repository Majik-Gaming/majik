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

public sealed partial class AdditionalTriggerFiringsInAGameTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task ForkCarriesBothDistinctFiringsAndResolvesThemOnItsOwnBoard(bool stacked, bool entry)
    {
        using var live = new TestGame();
        live.SetTurn(live.Alice);
        var source = (Creature)live.Place(live.Alice, entry ? "Sporemound" : Veyran);
        if (entry) live.Place(live.Alice, "Yarok, the Desecrated");
        var held = live.Place(live.Alice, entry ? "Forest" : "Fog", ZoneType.Hand);
        if (!entry) live.AddMana(live.Alice, "G");
        var before = Fork(live.Game);
        using (before.Driver.Open())
        {
            Assert.True(await before.Driver.ActAsync(before.State.PlayerFor(live.Alice),
                Act(before.State.CardMap[held.InstanceId])));
            Assert.Equal(2, before.Game.Services.Triggers.PendingCount);
        }
        Assert.Equal(0, live.Services.Triggers.PendingCount);

        Assert.True(await live.ActAsync(live.Alice, Act(held)));
        if (stacked)
            Assert.True(await live.Services.Triggers.PutPendingTriggersOnStackAsync(live.Alice,
                live.Players.ToDictionary(seat => seat, seat => (IPlayerAgent)live.Script(seat)), live.Context()));

        var copy = Fork(live.Game);
        var originalIds = Firings(live.Game).Select(trigger => trigger.Id).ToArray();
        Assert.Equal(2, originalIds.Distinct().Count());
        Assert.Equal(originalIds, Firings(copy.Game).Select(trigger => trigger.Id));
        using (copy.Driver.Open())
        {
            var clone = (Creature)copy.State.CardMap[source.InstanceId];
            copy.Game.Services.Zones.MoveCardTo(clone, ZoneType.Exile);
            await copy.Driver.PriorityRoundAsync();
            Assert.Empty(Firings(copy.Game));
            Assert.Equal(ZoneType.Exile, clone.Zone);
            if (entry) Assert.Equal(2, Tokens(clone.Owner!));
        }

        Assert.Equal(originalIds, Firings(live.Game).Select(trigger => trigger.Id));
        await live.ResolveAsync();
        if (entry) Assert.Equal(2, Tokens(live.Alice));
        else Assert.Equal((4, 4), (source.GetEffectivePower(), source.GetEffectiveToughness()));

        PriorityAction Act(ICard card) => entry ? new PriorityAction.PlayLand(card) : new PriorityAction.CastSpell(card, []);
    }

    private static int Tokens(Players.Player player) =>
        player.Zones.Battlefield.CardsView.OfType<Permanent>().Count(card => card.IsToken);

    private static SandboxGame Fork(Game.Game table) => SandboxGame.From(table.Players, new GameRandom(70),
        _ => new ScriptedAgent { PlainAnswers = true }, table.Services.Stack, table.Services.TurnState, table.Services.Cards);

    private static IEnumerable<TriggeredAbility> Firings(Game.Game game) =>
        game.Services.Stack.GetAll().OfType<TriggeredAbility>()
            .Concat(game.Services.Triggers.WaitingOrDelayed.OfType<TriggeredAbility>());

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task SavedTriggerOrderAndStackReplayTheSameFirings(bool stacked, bool entry)
    {
        const int seed = 703;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var actionCard = live.Alice.Zones.Hand.CardsView.Single(card => card.Name == (entry ? "Forest" : "Lightning Bolt"));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(seed));

        var prompt = await Next(prompts);
        while (prompt.TriggerOptions is null)
        {
            var command = entry && prompt.LegalActions?.PlayableLandIds.Contains(actionCard.InstanceId) == true
                ? new PlayLandCommand(actionCard.InstanceId)
                : !entry && prompt.LegalActions?.CastableCardIds.Contains(actionCard.InstanceId) == true
                    ? LiveTable.Cast(actionCard)
                    : prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand))
                    ? new ChooseTargetsCommand([live.Bob.Id])
                    : prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand))
                        ? new ChooseManaCommand([])
                        : SnapshotReplayTests.NextCommand(live, prompt);
            prompt = await Answer(live, prompts, prompt, command);
        }

        var triggerOrder = prompt.TriggerOptions.Select(option => option.TriggerId).Reverse().ToArray();
        Assert.Equal(2, triggerOrder.Distinct().Count());
        if (stacked) prompt = await Answer(live, prompts, prompt, new OrderTriggersCommand(triggerOrder));
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var atSave = Fingerprint(live);

        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var replay = await GameFacade.FromSnapshot(snapshot, Position,
            game => game.SubscribePrompts(next => replayPrompts.Writer.TryWrite(next))).WaitAsync(HangGuard.Bound);
        var restored = await Next(replayPrompts);
        while (replayPrompts.Reader.TryRead(out var later)) restored = later;

        Assert.Equal(prompt.PlayerId, restored.PlayerId);
        Assert.Equal(prompt.ExpectedKinds, restored.ExpectedKinds);
        Assert.Equal(atSave, Fingerprint(replay));
        Assert.Equal(await Finish(live, prompts, prompt), await Finish(replay, replayPrompts, restored));

        async Task<(string Announced, string Resolved, string OrderReceipt)> Finish(GameFacade game, Channel<PromptDto> queue, PromptDto current)
        {
            if (!stacked)
            {
                Assert.Equal(triggerOrder, current.TriggerOptions!.Select(option => option.TriggerId).Reverse());
                current = await Answer(game, queue, current, new OrderTriggersCommand(triggerOrder));
            }

            Assert.Equal(triggerOrder, game.LiveStack.GetAll().OfType<TriggeredAbility>().Select(trigger => trigger.Id));
            var announced = Fingerprint(game);
            while (game.LiveStack.Count > 0) current = await Answer(game, queue, current, new PassPriorityCommand());
            if (entry) Assert.Equal(2, Tokens(game.Alice));
            else
            {
                var veyran = (Creature)game.Alice.Zones.Battlefield.CardsView.Single(card => card.Name == Veyran);
                Assert.Equal((4, 4), (veyran.GetEffectivePower(), veyran.GetEffectiveToughness()));
            }
            var order = Assert.Single(game.SaveSnapshot().Log, entry => entry.Command is OrderTriggersCommand);
            Assert.Equal(2, order.TriggerEntries?.Count);
            return (announced, Fingerprint(game), JsonSerializer.Serialize(order.TriggerEntries));
        }

        GameFacade Position() => LiveTable.Create(
            entry
                ? new Seat(Hand: ["Forest"], Battlefield: ["Yarok, the Desecrated", "Sporemound"], Library: ["Forest"])
                : new Seat(Hand: ["Lightning Bolt"], Battlefield: [Veyran, "Mountain"], Library: ["Mountain"]),
            new Seat(Library: ["Forest"])).Facade;

        static string Fingerprint(GameFacade game) =>
            StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);

        static Task<PromptDto> Next(Channel<PromptDto> queue) => queue.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> queue, PromptDto current, GameCommand command)
        {
            await game.SubmitAsync(command with { PlayerId = current.PlayerId }).WaitAsync(HangGuard.Bound);
            return await Next(queue);
        }
    }
}
