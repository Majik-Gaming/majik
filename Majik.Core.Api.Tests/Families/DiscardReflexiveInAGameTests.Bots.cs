using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Primitives;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class DiscardReflexiveInAGameTests
{
    /// <summary>A free loot is worth its tap with nothing to put counters on, whatever the hand holds.</summary>
    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task ABotLootsWithoutAnyUseForTheCounters(bool clientBot, int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(new TestSeat(Deck: ScenarioKit.Library));
        var source = (Permanent)game.Place(game.Alice, Seven);
        source.ClearSummoningSickness();
        for (var i = 0; i < 3; i++) Fx.Tap((Permanent)game.Place(game.Alice, "Island"), game.Alice);
        game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        game.SetTurn(game.Alice);

        var action = await Seat(game, clientBot).ChoosePriorityActionAsync(game.Context(game.Alice));

        Assert.Same(source, Assert.IsType<PriorityAction.ActivateAbility>(action).Ability.Source);
    }

    /// <summary>The damage is the discarded card's mana value, so a bot throws a card whose value kills.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ABotDiscardsACardWhoseManaValueKills(bool clientBot, bool giantFirst)
    {
        using var game = new TestGame(new TestSeat(Deck: ScenarioKit.Library));
        for (var i = 0; i < 8; i++) game.Place(game.Alice, "Mountain");
        if (!giantFirst) game.Place(game.Alice, "Elvish Mystic", ZoneType.Hand);
        var giant = game.Place(game.Alice, "Hill Giant", ZoneType.Hand);
        if (giantFirst) game.Place(game.Alice, "Elvish Mystic", ZoneType.Hand);
        var bear = game.Place(game.Bob, "Grizzly Bears");
        var spell = game.Place(game.Alice, "Fiery Encore", ZoneType.Hand);
        var discards = game.Record<DiscardedEvent>();
        game.SetTurn(game.Alice);
        game.SetAgent(game.Alice, Seat(game, clientBot));

        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();

        Assert.Same(giant, Assert.Single(discards).Card);
        Assert.Equal(ZoneType.Graveyard, bear.Zone);
    }

    /// <summary>CR 603.12. The later ability may never exist, so no forecast counts on what it would give.</summary>
    [Theory]
    [InlineData(3, 0)]
    [InlineData(-3, -3)]
    public void AForecastCountsOnlyWhatTheLaterAbilityWouldTake(int life, int expected)
    {
        using var game = new TestGame();
        EffectDef then = life > 0 ? new EffectDef.GainLife(QuantityDef.Of(life)) : new EffectDef.LoseLife(LifeLosers.You, QuantityDef.Of(-life));
        var effect = new EffectDef.WhenYouDo(new EffectDef.Discard(1), new ActionResultCondition(),
            new TriggeredAbilityDef(new TriggerDef.Reflexive(), then));
        var probe = new LibraryTakeProbe(game.Alice, game.Place(game.Alice, "Sol Ring"), 0, game.Context(game.Alice), []);

        Assert.Equal(expected, effect.LifeChange(probe, game.Alice));
    }

    private static IPlayerAgent Seat(TestGame game, bool clientBot) => clientBot
        ? new BotPlayerAgent(game.Alice, new BotConfig("Midrange", Strategy: "heuristic", RandomSeed: 183))
        : new HeuristicBotAgent();
}
