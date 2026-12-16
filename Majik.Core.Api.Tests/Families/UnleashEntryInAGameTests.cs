
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Decisions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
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
        var choices = Choices(game);
        game.Script(game.Bob).QueueYesNo(accept);
        var observed = new List<int>();
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.Card == card && move.ToZone == ZoneType.Battlefield) observed.Add(CountersOn(card));
        });

        await Enter(game, card, game.Bob, 1);

        Assert.Equal(new[] { expected }, observed);
        Assert.Equal(expected, CountersOn(card));
        Assert.Same(game.Bob, card.Controller);
        Assert.Same(game.Bob, Assert.Single(choices).For);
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
        var choices = Choices(game);
        var script = game.Script(game.Alice);
        script.QueueReplacementOrder(unleashFirst ? 1 : 0);
        script.QueueYesNo(false);

        await Enter(game, card, game.Alice);

        Assert.Equal(2, CountersOn(card));
        Assert.Single(choices);
        Assert.Equal(2, Assert.Single(script.ReplacementOrdersAsked).Count);
        Assert.DoesNotContain(other, game.Services.Replacements.Registered<ZoneMoveIntent>());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task BloodthirstAndUnleashBothApplyInEitherOrder(int first)
    {
        using var game = new TestGame();
        var attacker = game.Place(game.Alice, "Grizzly Bears");
        BloodthirstLinesInAGameTests.Deal(game, attacker, game.Bob, 1, combat: true);
        var card = (Permanent)game.Place(game.Alice, Cackler, ZoneType.Graveyard);
        card.AddAbility(BloodthirstReplacement.Marker(card, game.Alice, 2));
        var choices = Choices(game);
        var script = game.Script(game.Alice);
        script.QueueReplacementOrder(first);
        script.QueueYesNo(true);

        await Enter(game, card, game.Alice);

        Assert.Equal(3, CountersOn(card));
        Assert.Single(choices);
        Assert.Equal(2, Assert.Single(script.ReplacementOrdersAsked).Count);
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
        var choices = Choices(game);
        var script = game.Script(game.Alice);
        script.QueueYesNo(false);
        script.QueueYesNo(true);

        await Enter(game, card, game.Alice);

        Assert.Equal(1, CountersOn(card));
        Assert.Equal(2, choices.Count);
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
        var choices = Choices(game);
        var script = game.Script(game.Alice);
        script.QueueYesNo(accept);
        script.QueueYesNo(true);

        await Enter(game, card, game.Alice);

        Assert.Equal(questions, choices.Count);
        Assert.Equal(counters, CountersOn(card));
    }

    [Fact]
    public async Task AGrantAloneOffersAChoiceOnlyToTheEntrant()
    {
        using var game = new TestGame();
        var alreadyThere = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var card = (Permanent)game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        var source = (Permanent)game.Place(game.Alice, "Wastes");
        var choices = Choices(game);
        game.Services.Effects.Register(AbilityEffects.PermanentsHave(source,
            new ObjectFilter.HasCardType(CardType.Creature), GrantedAbility.Keyword("Unleash")));
        game.Script(game.Alice).QueueYesNo(true);

        await Enter(game, card, game.Alice);

        Assert.Same(card, Assert.Single(choices).Context.Entering);
        Assert.Equal(1, CountersOn(card));
        Assert.Equal(0, CountersOn(alreadyThere));
    }

    [Fact]
    public async Task TheProspectivePermanentCanLoseUnleashBeforeEntry()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Bob, "Wastes");
        game.Services.Effects.Register(AbilityEffects.PermanentsLoseAll(source,
            new ObjectFilter.HasCardType(CardType.Creature)));
        var card = (Permanent)game.Place(game.Alice, Cackler, ZoneType.Graveyard);

        var choices = Choices(game);

        await Enter(game, card, game.Alice);

        Assert.Empty(choices);
        Assert.Equal(0, CountersOn(card));
    }

    [Fact]
    public async Task AnAsEntersCopyGetsTheAbilityAndMakesAFreshChoice()
    {
        using var game = new TestGame();
        var original = (Permanent)game.Place(game.Alice, Cackler);
        CountersService.Add(original, CounterType.PlusOnePlusOne, 3);
        var choices = Choices(game);
        var script = game.Script(game.Bob);
        script.QueueFromPile(original);
        script.QueueYesNo(true);
        var clone = (Permanent)await game.EnterAsync(game.Bob, "Clone");

        Assert.Equal(Cackler, clone.GetEffectiveName());
        Assert.Single(choices);
        Assert.Equal(1, CountersOn(clone));
        Assert.Equal(3, CountersOn(original));
    }

    [Fact]
    public async Task SimultaneousEntrantsAskInApnapOrderBeforeEitherArrives()
    {
        using var game = new TestGame(carol: new());
        var first = (Permanent)game.Place(game.Bob, Cackler, ZoneType.Graveyard);
        var second = (Permanent)game.Place(game.Alice, "Gore-House Chainwalker", ZoneType.Graveyard);
        var asked = new List<(Player, ZoneType, ZoneType)>();
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Carol).QueueYesNo(false);
        game.Services.Decisions.Decided += answer =>
        {
            if (answer.Decision is YesNo { Context.Reason: DecisionReason.AsEnters } choice)
                asked.Add((choice.For, first.Zone, second.Zone));
        };
        var entryViews = new List<(int, int)>();
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.ToZone == ZoneType.Battlefield && (move.Card == first || move.Card == second))
                entryViews.Add((CountersOn(first), CountersOn(second)));
        });

        await game.Services.Zones.MoveCardsToAsync(
            [new(second, ZoneType.Battlefield, game.Carol), new(first, ZoneType.Battlefield, game.Alice)],
            Context(game));

        Assert.Equal(new[]
        {
            (game.Alice, ZoneType.Graveyard, ZoneType.Graveyard),
            (game.Carol, ZoneType.Graveyard, ZoneType.Graveyard),
        }, asked);
        Assert.Equal(new[] { (1, 0), (1, 0) }, entryViews);
    }

    /// <summary>CR 101.4a, 101.4b — a later chooser is told the answer for a card everybody sees. For one
    /// still hidden in a hand, the question would give away its ability or what it copies.</summary>
    [Theory]
    [InlineData(Cackler, ZoneType.Graveyard, true)]
    [InlineData(Cackler, ZoneType.Hand, false)]
    [InlineData("Clone", ZoneType.Hand, false)]
    public async Task ALaterChooserIsToldTheAnswerOnlyForAVisibleCard(string name, ZoneType from, bool told)
    {
        using var game = new TestGame();
        if (name == "Clone") game.Script(game.Alice).QueueFromPile(game.Place(game.Alice, Cackler));
        var first = (Permanent)game.Place(game.Alice, name, from);
        var second = (Permanent)game.Place(game.Bob, "Gore-House Chainwalker", ZoneType.Hand);
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Bob).QueueYesNo(false);
        var choices = Choices(game);

        await game.Services.Zones.MoveCardsToAsync(
            [new(first, ZoneType.Battlefield, game.Alice), new(second, ZoneType.Battlefield, game.Bob)], Context(game));

        Assert.Equal(new[] { game.Alice, game.Bob }, choices.Select(c => c.For));
        Assert.Equal(told, choices[1].Context.EarlierEntryChoices?.Contains("chose yes to \"Unleash:") == true);
        if (!told) Assert.Null(choices[1].Context.EarlierEntryChoices);
        Assert.Equal((1, 0), (CountersOn(first), CountersOn(second)));
    }

    /// <summary>CR 707.2 — a token copy has every printed instance, and no counter of the original.</summary>
    [Fact]
    public async Task ATokenCopyAsksForEveryCopiedInstance()
    {
        using var game = new TestGame();
        var original = (Permanent)game.Place(game.Alice, Cackler);
        original.AddAbility(new KeywordAbility("Unleash", original, game.Alice));
        CountersService.Add(original, CounterType.PlusOnePlusOne, 3);
        var choices = Choices(game);
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueYesNo(true);

        await Tokens.TokenFactory.CreateCopiesAsync(original, game.Alice, Context(game), zones: game.Services.Zones);

        var token = (Permanent)game.Alice.Zones.Battlefield.GetCards().Single(c => c != original);
        Assert.Equal((2, 2), (choices.Count, CountersOn(token)));
    }

    /// <summary>CR 616.1c — the copy applies first, so the entrant no longer has its own Unleash.</summary>
    [Fact]
    public async Task AnEntrantThatCopiesACreatureWithoutUnleashIsNotAsked()
    {
        using var game = new TestGame();
        var clone = (Permanent)game.Place(game.Bob, "Clone", ZoneType.Graveyard);
        clone.AddAbility(new KeywordAbility("Unleash", clone, game.Bob));
        game.Script(game.Bob).QueueFromPile(game.Place(game.Alice, "Grizzly Bears"));
        var choices = Choices(game);

        await Enter(game, clone, game.Bob);

        Assert.Equal("Grizzly Bears", clone.GetEffectiveName());
        Assert.Equal((0, 0), (choices.Count, CountersOn(clone)));
    }

    /// <summary>CR 400.7 — a permanent that returns is a new object with a new choice.</summary>
    [Fact]
    public async Task APermanentThatReturnsAsksAgain()
    {
        using var game = new TestGame();
        var card = (Permanent)game.Place(game.Alice, Cackler, ZoneType.Graveyard);
        var choices = Choices(game);
        game.Script(game.Alice).QueueYesNo(true);
        await Enter(game, card, game.Alice);
        Assert.Equal(1, CountersOn(card));

        game.Leave(card, ZoneType.Exile);
        game.Script(game.Alice).QueueYesNo(false);
        await Enter(game, card, game.Alice);

        Assert.Equal((2, 0), (choices.Count, CountersOn(card)));
    }

    private static List<YesNo> Choices(TestGame game)
    {
        var choices = new List<YesNo>();
        game.Services.Decisions.Decided += answer =>
        {
            if (answer.Decision is YesNo { Context.Reason: DecisionReason.AsEnters } choice) choices.Add(choice);
        };
        return choices;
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
