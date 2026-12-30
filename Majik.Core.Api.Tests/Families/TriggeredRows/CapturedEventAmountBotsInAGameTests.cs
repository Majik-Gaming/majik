using Majik.Bot;
using Majik.Bot.Heuristic;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

public sealed class CapturedEventAmountBotsInAGameTests(ITestOutputHelper output)
{
    [Fact]
    public async Task BothBotsReadThePublicAmountFromEachWaitingFiring()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var frame = TriggerProductGame.Frame(PlayerDiscardsEventGame.YouDiscard, CapturedEventAmountInAGameTests.Counters);
        var creature = CardDefinition.Creature("Discard Witness", "", 1, 4).WithAbility(frame).Build();
        var source = (Permanent)game.Place(game.Alice, (Card)DefinitionBuild.Build(creature, game.Alice));
        for (var i = 0; i < 20; i++) game.Place(game.Alice, "Forest");
        for (var i = 0; i < 41; i++) game.Place(game.Alice, "Forest", ZoneType.Hand);

        PlayerDiscardsEventGame.Discard(game, game.Alice, 0);
        Assert.Equal(0, game.Services.Triggers.PendingCount);
        PlayerDiscardsEventGame.Discard(game, game.Alice, 1);
        PlayerDiscardsEventGame.Discard(game, game.Alice, 100);

        var firings = game.Services.Triggers.QueuedSince(0).OfType<TriggeredAbility>().ToArray();
        var one = Assert.Single(firings, firing => firing.TriggeringAmount == 1);
        var many = Assert.Single(firings, firing => firing.TriggeringAmount == 100);
        Assert.Equal(1d, TriggerOrderPolicy.ScoreTrigger(one));
        Assert.Equal(100d, TriggerOrderPolicy.ScoreTrigger(many));
        var remembered = 0d;
        var allocated = AllocationMeasurement.MeasureBytes(() =>
        {
            for (var i = 0; i < 100; i++) remembered += TriggerOrderPolicy.ScoreTrigger(many);
        }).AtMost(0, "100 reads of a waiting firing on a full table");
        Assert.True(remembered >= 10_000);
        output.WriteLine($"100 reads of a waiting firing allocated {allocated} bytes.");
        var context = game.Context(game.Alice);
        var core = new HeuristicBotAgent();
        var desktop = new BotPlayerAgent(game.Alice, new BotConfig("Midrange"));
        Assert.Same(many, (await core.OrderTriggersAsync(context, firings))[0]);
        Assert.Same(many, (await desktop.OrderTriggersAsync(context, firings))[^1]);

        game.Leave(source, ZoneType.Exile);
        Assert.Equal(0d, TriggerOrderPolicy.ScoreTrigger(one));
        Assert.Equal(0d, TriggerOrderPolicy.ScoreTrigger(many));
    }

    /// <summary>Counters on a creature an opponent has taken help them, and three tapped 2/2 Zombies are worth more than
    /// three counters.</summary>
    [Fact]
    public void ATakenCreatureAndTappedTokensHaveTheirOwnWorth()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var mako = (Permanent)game.Place(game.Alice, "Marauding Mako");
        game.Place(game.Alice, "Cryptcaller Chariot");
        PlayerDiscardsEventGame.Discard(game, game.Alice, 3);
        var firings = game.Services.Triggers.QueuedSince(0).OfType<TriggeredAbility>().ToArray();
        var counters = Assert.Single(firings, firing => firing.Source == mako);
        var tokens = Assert.Single(firings, firing => firing.Source != mako);

        Assert.Equal(3d, TriggerOrderPolicy.ScoreTrigger(counters));
        Assert.Equal(9d, TriggerOrderPolicy.ScoreTrigger(tokens));
        using (game.Game.EnterScope()) game.Services.Effects.Register(Majik.Core.Effects.ControlEffects.Gain(mako, game.Bob));
        Assert.Equal(-3d, TriggerOrderPolicy.ScoreTrigger(counters));
    }

    [Fact]
    public async Task FiveCardsAreCastInASeededFourSeatBotGame()
    {
        const int seed = 41;
        var lands = new TestSeat(Deck: Enumerable.Repeat("Forest", 12).ToArray());
        using var game = new TestGame(lands, lands, lands, seed, dave: lands, playersGame: true);
        for (var i = 0; i < game.Players.Count; i++)
        {
            var seat = game.Players[i];
            game.SetAgent(seat, i % 2 == 0
                ? new BotPlayerAgent(seat, new BotConfig("Default", RandomSeed: seed + i, Strategy: "heuristic"))
                : new HeuristicBotAgent());
        }
        var cards = new[]
        {
            game.Place(game.Alice, "Cryptcaller Chariot", ZoneType.Hand),
            game.Place(game.Bob, "Kavu Predator", ZoneType.Hand),
            game.Place(game.Alice, "Marauding Mako", ZoneType.Hand),
            game.Place(game.Bob, "Scrounging Skyray", ZoneType.Hand),
            game.Place(game.Carol, "Sunbond", ZoneType.Hand),
        };
        foreach (var seat in game.Players)
        {
            foreach (var name in new[] { "Mountain", "Island", "Plains", "Swamp", "Forest", "Forest" }) game.Place(seat, name);
            game.Place(seat, "Grizzly Bears");
        }
        game.Place(game.Carol, "Hill Giant");
        game.Place(game.Players[^1], "Craw Wurm");

        var casts = game.Record<SpellCastEvent>();
        var result = await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 36).WaitAsync(HangGuard.Bound);
        Assert.All(cards, card => Assert.Contains(casts, cast => ReferenceEquals(cast.Spell.Card, card)));
        Assert.NotNull(result.Winner);
        Assert.Equal(4, result.Standing.Rows.Count);
    }
}
