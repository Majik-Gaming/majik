using FluentAssertions;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

[WholeCards.OwnCardRows("the order of draws and proliferate decisions, including a copy and a player who chooses nothing")]
public sealed class DrawSpellSiblingsInAGameTests
{
    private const string MentalJourney = "Mental Journey";

    // CR 608.2c, 701.34a, 121.1: the controller can pick zero and the
    // instructions happen in printed order, even in a three-seat game.
    [Theory]
    [InlineData("Contentious Plan", "1U", true, 1, false)]
    [InlineData("Contentious Plan", "1U", false, 1, false)]
    [InlineData("Steady Progress", "2U", true, 1, false)]
    [InlineData("Steady Progress", "2U", false, 1, false)]
    [InlineData("Vivisurgeon's Insight", "3UU", true, 3, true)]
    [InlineData("Vivisurgeon's Insight", "3UU", false, 3, true)]
    public async Task ProliferationAndDrawHappenInPrintedOrder(string name, string mana, bool choose, int drawCount, bool drawFirst)
    {
        using var game = NewGame();
        var caster = game.Alice;
        var bear = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var unmarked = (Permanent)game.Place(game.Carol, "Hill Giant");
        bear.Counters.Add(CounterType.PlusOnePlusOne, 1);
        bear.Counters.Add(CounterType.Stun, 1);
        game.Bob.AddPoisonCounters(1);
        game.Carol.GainEnergy(1);

        var top = caster.Zones.Library.GetCards().Take(drawCount).ToArray();
        var events = new List<GameEvent>();
        game.Services.EventBus.SubscribeAll(e =>
        {
            if (e is CardDrawnEvent or KeywordActionEvent) events.Add(e);
        });
        IReadOnlyList<object>? offered = null;
        int? cardsDrawnAtChoice = null;
        game.Script(caster).QueueChoice(candidates =>
        {
            offered = candidates;
            cardsDrawnAtChoice = caster.CardsDrawnThisTurn;
            return choose ? [bear, game.Bob] : [];
        });

        var card = await ScenarioKit.Cast(game, caster, name, mana);
        events.Should().BeEmpty();
        await game.ResolveAsync();

        offered.Should().BeEquivalentTo(new object[] { bear, game.Bob, game.Carol });
        cardsDrawnAtChoice.Should().Be(drawFirst ? drawCount : 0);
        events.Should().HaveCount(drawCount + 1);
        var proliferate = events[drawFirst ? drawCount : 0].Should().BeOfType<KeywordActionEvent>().Subject;
        proliferate.Player.Should().BeSameAs(caster);
        proliferate.Action.Should().Be(KeywordActionFamilies.Proliferate);
        var draws = events.OfType<CardDrawnEvent>().ToArray();
        draws.Should().OnlyContain(e => e.Player == caster);
        draws.Select(e => e.Card).Should().Equal(top);
        caster.CardsDrawnThisTurn.Should().Be(drawCount);
        caster.Zones.Hand.GetCards().Should().BeEquivalentTo(top);
        card.Zone.Should().Be(ZoneType.Graveyard);
        var expected = choose ? 2 : 1;
        bear.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(expected);
        bear.Counters.Count(CounterType.Stun).Should().Be(expected);
        game.Bob.PoisonCounters.Should().Be(expected);
        game.Carol.EnergyCounters.Should().Be(1);
        unmarked.Counters.HasAny.Should().BeFalse();
        PartialRefusalIsGone(card);
    }

    [Fact]
    public async Task ACopyProliferatesAndDrawsForItsOwnController()
    {
        using var game = NewGame();
        game.Carol.GainEnergy(1);
        game.Script(game.Bob).QueueChoice(_ => [game.Carol]);
        game.Script(game.Alice).QueueChoice(_ => []);
        var actions = game.Record<KeywordActionEvent>();
        var draws = game.Record<CardDrawnEvent>();

        await ScenarioKit.CastAndCopy(game, game.Alice, game.Bob, "Contentious Plan", "1U");

        actions.Select(e => e.Player).Should().Equal(game.Bob, game.Alice);
        draws.Select(e => e.Player).Should().Equal(game.Bob, game.Alice);
        game.Carol.EnergyCounters.Should().Be(2);
        game.Carol.CardsDrawnThisTurn.Should().Be(0);
    }

    [Fact]
    public async Task CounteringTheSpellStopsBothInstructions()
    {
        using var game = NewGame();
        game.Carol.GainEnergy(1);
        game.Script(game.Alice).QueueChoice(_ => [game.Carol]);
        var actions = game.Record<KeywordActionEvent>();
        var draws = game.Record<CardDrawnEvent>();
        var card = await ScenarioKit.Cast(game, game.Alice, "Steady Progress", "2U");
        var spell = game.Services.Stack.GetAll().Single();
        await ScenarioKit.Cast(game, game.Bob, "Counterspell", "UU", spell);

        await game.ResolveAsync();

        actions.Should().BeEmpty();
        draws.Should().BeEmpty();
        game.Carol.EnergyCounters.Should().Be(1);
        card.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CastingMentalJourneyDrawsThreeWithoutSearching(bool castFromExile)
    {
        using var game = NewGame();
        var caster = castFromExile ? game.Bob : game.Alice;
        var card = game.Place(game.Alice, MentalJourney, castFromExile ? ZoneType.Exile : ZoneType.Hand);
        if (castFromExile)
            ExilePlayPermission.Grant(card, caster, PermittedCastPrice.ItsManaCost);
        var top = caster.Zones.Library.GetCards().Take(3).ToArray();
        var draws = game.Record<CardDrawnEvent>();
        var reveals = game.Record<CardRevealedEvent>();
        var shuffles = game.Record<LibraryShuffledEvent>();
        var cycling = game.Record<CardCycledEvent>();

        game.AddMana(caster, "4UU");
        var cast = castFromExile
            ? game.ActAsync(caster, new PriorityAction.CastSpell(card, [], AlternativeCost:
                PlayPermissions.Casts(caster, game.Players, game.Alice, 1).Single(way => way.Card == card).Cost))
            : game.CastAsync(caster, card);
        (await cast).Should().BeTrue();
        caster.ManaPool.Total.Should().Be(0);
        draws.Should().BeEmpty();
        await game.ResolveAsync();

        draws.Select(e => e.Player).Should().Equal(caster, caster, caster);
        draws.Select(e => e.Card).Should().Equal(top);
        caster.Zones.Hand.GetCards().Should().BeEquivalentTo(top);
        caster.CardsDrawnThisTurn.Should().Be(3);
        game.Alice.Zones.Graveyard.GetCards().Should().Contain(card);
        reveals.Should().BeEmpty();
        shuffles.Should().BeEmpty();
        cycling.Should().BeEmpty();
        PartialRefusalIsGone(card);
    }

    // CR 702.29e, 701.23b: a hidden-zone search may fail even with a match.
    // Breeding Pool has basic land subtypes but lacks the basic supertype.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task BasicLandcyclingRevealsOnlyAChosenBasic_AndAlwaysShuffles(bool find)
    {
        using var game = new TestGame(alice: new(Deck: ["Breeding Pool", "Island", "Grizzly Bears", "Swamp"]));
        var caster = game.Alice;
        var card = game.Place(caster, MentalJourney, ZoneType.Hand);
        var ability = ZoneKeywords.AbilityOf(card, "Basic landcycling");
        ability.Should().NotBeNull();
        var revealed = game.Record<CardRevealedEvent>();
        var shuffled = game.Record<LibraryShuffledEvent>();
        var cycled = game.Record<CardCycledEvent>();
        var drawn = game.Record<CardDrawnEvent>();
        IReadOnlyList<ICard>? offered = null;
        var basic = caster.Zones.Library.GetCards().Single(c => c.Name == "Swamp");
        caster.Zones.Library.GetCards().Should().Contain(c => c.Name == "Breeding Pool");
        game.Script(caster).QueueLibraryPick(options =>
        {
            offered = options;
            return find ? basic : null;
        });

        game.AddMana(caster, "1U");
        (await game.ActivateAsync(caster, ability!)).Should().BeTrue();
        caster.ManaPool.Total.Should().Be(0);
        card.Zone.Should().Be(ZoneType.Graveyard);
        cycled.Should().ContainSingle();
        revealed.Should().BeEmpty();
        shuffled.Should().BeEmpty();
        await game.ResolveAsync();

        offered.Should().NotBeNull();
        offered!.Select(c => c.Name).Should().BeEquivalentTo("Island", "Swamp");
        shuffled.Should().ContainSingle().Which.CardCount.Should().Be(find ? 3 : 4);
        drawn.Should().BeEmpty();
        caster.CardsDrawnThisTurn.Should().Be(0);
        if (find)
        {
            revealed.Should().ContainSingle().Which.Card.Should().BeSameAs(basic);
            caster.Zones.Hand.GetCards().Should().ContainSingle().Which.Should().BeSameAs(basic);
        }
        else
        {
            revealed.Should().BeEmpty();
            caster.Zones.Hand.GetCards().Should().BeEmpty();
        }
    }

    private static TestGame NewGame() =>
        new(alice: new(Deck: ScenarioKit.Library), bob: new(Deck: ScenarioKit.Library),
            carol: new(Deck: ScenarioKit.Library));

    private static void PartialRefusalIsGone(Card card) =>
        (CardPlayability.Of(card).Reason ?? "").Should().NotContain("#4229");
}
