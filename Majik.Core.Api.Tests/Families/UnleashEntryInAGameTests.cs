
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Moq;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>CR 702.98a, 614.12 — the optional counter, including the prospective object's abilities.</summary>
public sealed partial class UnleashEntryInAGameTests
{
    private const string Cackler = "Rakdos Cackler";

    [Theory]
    [InlineData(true, null, 2)]
    [InlineData(false, null, 1)]
    [InlineData(true, "Branching Evolution", 4)]
    [InlineData(true, "Solemnity", 0)]
    public async Task AnEntryObserverSeesTheFinalCounters(bool accept, string? replacement, int expected)
    {
        using var game = new TestGame();
        if (replacement is not null) await game.EnterAsync(game.Bob, replacement);
        var card = (Permanent)game.Place(game.Alice, Cackler, ZoneType.Graveyard);
        var script = game.Script(game.Bob);
        script.QueueYesNo(accept);
        var observed = new List<int>();
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.Card == card && move.ToZone == ZoneType.Battlefield) observed.Add(CountersOn(card));
        });

        await Enter(game, card, game.Bob, 1);

        Assert.Equal(new[] { expected }, observed);
        Assert.Equal(expected, CountersOn(card));
        Assert.Same(game.Bob, card.Controller);
        Assert.Single(script.YesNoAsked);
        Assert.Empty(game.Script(game.Alice).YesNoAsked);
        Assert.Equal(0, game.Services.Triggers.PendingCount);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ADeclinedOccurrenceIsConsumedEvenWhenAnotherReplacementChangesTheMove(bool unleashFirst)
    {
        using var game = new TestGame();
        var card = (Permanent)game.Place(game.Alice, Cackler, ZoneType.Graveyard);
        var other = new LambdaReplacement<ZoneMoveIntent>(
            (entry, _) => entry.Card == card && entry.ToZone == ZoneType.Battlefield,
            (entry, _) => entry with { PlusOneCountersOnEnter = entry.PlusOneCountersOnEnter + 2 },
            oneShot: true, tag: "Other entry counters");
        game.Services.Replacements.Register(other);
        var script = game.Script(game.Alice);
        script.QueueReplacementOrder(unleashFirst ? 1 : 0);
        script.QueueYesNo(false);

        await Enter(game, card, game.Alice);

        Assert.Equal(2, CountersOn(card));
        Assert.Single(script.YesNoAsked);
        Assert.Equal(2, Assert.Single(script.ReplacementOrdersAsked).Count);
        Assert.DoesNotContain(other, game.Services.Replacements.Registered<ZoneMoveIntent>());
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task EveryPrintedOrGrantedInstanceHasItsOwnAnswer(bool granted, bool project)
    {
        using var game = new TestGame();
        var card = (Permanent)game.Place(game.Alice, Cackler, ZoneType.Hand);
        if (!granted) card.AddAbility(new KeywordAbility("Unleash", card, game.Alice));
        if (project)
        {
            var source = (Permanent)game.Place(game.Alice, "Wastes");
            game.Services.Effects.Register(AbilityEffects.PermanentsHave(source,
                new ObjectFilter.HasCardType(CardType.Creature), GrantedAbility.Keyword(granted ? "Unleash" : "Flying")));
        }
        var script = game.Script(game.Alice);
        script.QueueYesNo(false);
        script.QueueYesNo(true);

        await Enter(game, card, game.Alice);

        Assert.Equal(1, CountersOn(card));
        Assert.Equal(2, script.YesNoAsked.Count);
        Assert.Empty(script.ReplacementOrdersAsked);
    }

    [Theory]
    [InlineData(false, 1, 0)]
    [InlineData(true, 2, 2)]
    public async Task AnAcceptedCounterCanMakeAnotherGrantApply(bool accept, int questions, int counters)
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, "Wastes");
        game.Services.Effects.Register(AbilityEffects.PermanentsHave(source,
            new ObjectFilter.WithCounters(CounterType.PlusOnePlusOne), GrantedAbility.Keyword("Unleash")));
        var card = (Permanent)game.Place(game.Alice, Cackler, ZoneType.Graveyard);
        var script = game.Script(game.Alice);
        script.QueueYesNo(accept);
        script.QueueYesNo(true);

        await Enter(game, card, game.Alice);

        Assert.Equal(questions, script.YesNoAsked.Count);
        Assert.Equal(counters, CountersOn(card));
    }

    [Fact]
    public async Task TheProspectivePermanentCanLoseUnleashBeforeEntry()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Bob, "Wastes");
        game.Services.Effects.Register(AbilityEffects.PermanentsLoseAll(source,
            new ObjectFilter.HasCardType(CardType.Creature)));
        var card = (Permanent)game.Place(game.Alice, Cackler, ZoneType.Graveyard);

        await Enter(game, card, game.Alice);

        Assert.Empty(game.Script(game.Alice).YesNoAsked);
        Assert.Equal(0, CountersOn(card));
    }

    [Fact]
    public async Task AnAsEntersCopyGetsTheAbilityAndMakesAFreshChoice()
    {
        using var game = new TestGame();
        var original = (Permanent)game.Place(game.Alice, Cackler);
        CountersService.Add(original, CounterType.PlusOnePlusOne, 3);
        var script = game.Script(game.Bob);
        script.QueueFromPile(original);
        script.QueueYesNo(true);
        var clone = (Permanent)await game.EnterAsync(game.Bob, "Clone");

        Assert.Equal(Cackler, clone.GetEffectiveName());
        Assert.Single(script.YesNoAsked);
        Assert.Equal(1, CountersOn(clone));
        Assert.Equal(3, CountersOn(original));
    }

    [Fact]
    public async Task SimultaneousEntrantsAskInApnapOrderBeforeEitherArrives()
    {
        using var game = new TestGame(carol: new());
        var first = (Permanent)game.Place(game.Bob, Cackler, ZoneType.Graveyard);
        var second = (Permanent)game.Place(game.Alice, "Gore-House Chainwalker", ZoneType.Graveyard);
        var asked = new List<Player>();
        game.SetAgent(game.Alice, Answer(game.Alice, true));
        game.SetAgent(game.Carol, Answer(game.Carol, false));
        var entryViews = new List<(int, int)>();
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.ToZone == ZoneType.Battlefield && (move.Card == first || move.Card == second))
                entryViews.Add((CountersOn(first), CountersOn(second)));
        });

        await game.Services.Zones.MoveCardsToAsync(
            [new(second, ZoneType.Battlefield, game.Carol), new(first, ZoneType.Battlefield, game.Alice)],
            Context(game));

        Assert.Equal(new[] { game.Alice, game.Carol }, asked);
        Assert.Equal(new[] { (1, 0), (1, 0) }, entryViews);

        IPlayerAgent Answer(Player player, bool yes)
        {
            var agent = new Mock<IPlayerAgent>(MockBehavior.Strict);
            agent.Setup(a => a.ChooseYesNoAsync(It.IsAny<Majik.Core.Game.GameContext>(), It.IsAny<string>(),
                    It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(() =>
                {
                    Assert.Equal(ZoneType.Graveyard, first.Zone);
                    Assert.Equal(ZoneType.Graveyard, second.Zone);
                    asked.Add(player);
                    return yes;
                });
            return agent.Object;
        }
    }

    private static int CountersOn(Permanent card) => card.Counters.Count(CounterType.PlusOnePlusOne);

    private static ResolutionContext Context(TestGame game, CancellationToken ct = default) =>
        ResolutionContext.For(game.Alice, null, game.Context(), null, ct);

    private static async Task Enter(TestGame game, Permanent card, Player controller, int counters = 0)
    {
        await game.Services.Zones.MoveCardAsync(card, card.Zone, ZoneType.Battlefield, Context(game), controller,
            entersWith: counters == 0 ? null : (CounterType.PlusOnePlusOne, counters));
        Assert.Equal(ZoneType.Battlefield, card.Zone);
    }
}
