using System.Text.Json;
using System.Threading.Channels;
using Majik.Bot;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class OptionalCastPriceInAGameTests
{
    [Fact]
    public async Task SavedTargetChoiceRestoresThePaidOffer()
    {
        const int seed = 70227;
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 3, rng: new GameRandom(seed));
        var prompt = await Next(prompts);
        while (prompt.LegalActions?.CastOptions?.SingleOrDefault(option => option.Id == "normal-buyback") is null)
            prompt = await Submit(live, prompts, prompt, SnapshotReplayTests.NextCommand(live, prompt));
        var chosen = Assert.Single(prompt.LegalActions!.CastOptions!, option => option.Id == "normal-buyback");
        Assert.Equal("{4}{U}{U}", chosen.ManaCost);
        prompt = await Submit(live, prompts, prompt, new CastSpellCommand(chosen.CardInstanceId, [], null, null, CastOptionId: chosen.Id));

        Assert.Contains(nameof(ChooseTargetsCommand), prompt.ExpectedKinds);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            facade => facade.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var restored = await Next(replayPrompts);
        while (replayPrompts.Reader.TryRead(out var later)) restored = later;
        Assert.Contains(nameof(ChooseTargetsCommand), restored.ExpectedKinds);
        Assert.Equal(await Finish(live, prompts, prompt), await Finish(replay, replayPrompts, restored));

        static GameFacade Position()
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            return LiveTable.Create(new Seat(Hand: ["Capsize"], Battlefield: Enumerable.Repeat("Island", 6).ToArray()),
                new Seat(Battlefield: ["Grizzly Bears"])).Facade;
        }

        static async Task<string> Finish(GameFacade facade, Channel<PromptDto> queue, PromptDto pending)
        {
            var bear = Assert.Single(facade.Bob.Zones.Battlefield.GetCards());
            pending = await Submit(facade, queue, pending, new ChooseTargetsCommand([bear.InstanceId]));
            while (!facade.Alice.Zones.Hand.GetCards().Any(card => card.Name == "Capsize"))
                pending = await Submit(facade, queue, pending, pending.ExpectedKinds.Contains(nameof(ChooseManaCommand))
                    ? new ChooseManaCommand([]) : SnapshotReplayTests.NextCommand(facade, pending));
            Assert.Contains(bear, facade.Bob.Zones.Hand.GetCards());
            return StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount);
        }

        static Task<PromptDto> Next(Channel<PromptDto> queue) => queue.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        static async Task<PromptDto> Submit(GameFacade facade, Channel<PromptDto> queue, PromptDto pending, GameCommand answer)
        {
            await facade.SubmitAsync(answer with { PlayerId = pending.PlayerId }).WaitAsync(HangGuard.Bound);
            return await Next(queue);
        }
    }

    [Fact]
    public async Task EngineBotPaysForBuybackFromUntappedLands()
    {
        var seat = new TestSeat(Deck: ["Island", "Island", "Island", "Island"]);
        using var game = new TestGame(seat, seat, playersGame: true);
        var you = game.Alice;
        game.SetTurn(you, turn: 6);
        var spell = game.Place(you, "Whispers of the Muse", ZoneType.Hand);
        var lands = Enumerable.Range(0, 6).Select(_ => (Permanent)game.Place(you, "Island")).ToArray();
        var bot = new HeuristicBotAgent();
        game.SetAgent(you, bot);

        Assert.True(you.ManaPool.IsEmpty);
        var action = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(spell, action.Card);
        Assert.Contains(action.AdditionalCosts!, cost => cost is OptionalCastPayment);
        Assert.True(await game.ActAsync(you, action));
        Assert.All(lands, land => Assert.True(land.IsTapped));
        game.SetAgent(you, game.Script(you));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Hand, spell.Zone);
    }

    [Theory, InlineData(70227, false), InlineData(70242, true)]
    public async Task FourBotsFinishWithBuybackCards(int seed, bool client)
    {
        var deck = Enumerable.Repeat("Island", 24)
            .Concat(Enumerable.Range(0, 4).SelectMany(_ => new[] { "Capsize", "Whispers of the Muse", "Wind Drake", "Merfolk of the Pearl Trident" }))
            .ToArray();
        var seat = new TestSeat(Deck: deck);
        using var game = new TestGame(seat, seat, seat, seed: seed, dave: seat);
        foreach (var player in game.Players)
            game.SetAgent(player, client ? new BotPlayerAgent(player, new BotConfig("Default", Strategy: "heuristic", RandomSeed: seed))
                : new HeuristicBotAgent());
        var casts = game.Record<SpellCastEvent>();
        var result = await game.PlayFromStartAsync(turns: 160).WaitAsync(HangGuard.Bound);

        Assert.NotNull(result.Winner);
        Assert.Contains(casts, cast => cast.Spell is Spell { Card.Name: "Capsize" or "Whispers of the Muse" });
    }
}
