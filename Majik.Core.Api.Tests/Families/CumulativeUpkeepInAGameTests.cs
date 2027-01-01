using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Mana;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[CatalogOwner(typeof(CumulativeUpkeepKeywordFamily))]
[PlaysFamily(CumulativeUpkeepKeywordFamily.FamilyName)]
public sealed partial class CumulativeUpkeepInAGameTests
{
    private static readonly CumulativeUpkeepKeywordFamily Family = new();
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();
    public static bool Selects(CardEntity card) => NamedCardFactory.DeclaredDefinitionOf(card.Name) is not null;
    public static TheoryData<string> Cards() => Family.Cards();
    public static IPlaysLine LineGame => CardLineGame.OfCard(PlayPrintedPrice);

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task EachPrintedPriceIsPaidAtTwoAndFourSeats(string name)
    {
        await PlayPrintedPrice(name);
        using var floor = Table.SeatAtLeast(4);
        await PlayPrintedPrice(name);
    }

    private static async Task PlayPrintedPrice(string name)
    {
        using var game = Table.New();
        var you = Table.Of(game).You;
        var source = (Permanent)Table.Of(game).Put(name);
        var line = Family.LinesOf(name).Single().Text;
        var printed = LineText.Bare(line)["Cumulative upkeep".Length..].TrimStart(' ', '—').TrimEnd('.');
        CountersService.Add(source, CounterType.Age);
        var tokens = new List<ICard>();
        if (printed.StartsWith("Sacrifice ", StringComparison.Ordinal))
            for (var i = 0; i < 2; ++i)
                tokens.Add(game.Place(you, printed == "Sacrifice a land" ? "Forest" : "Grizzly Bears"));
        var sacrifices = game.Record<PermanentSacrificedEvent>();
        var questions = new List<string>();
        game.Script(you).OtherDeclarativeYesNoAnswer = question => { questions.Add(question); return true; };
        game.SetTurn(you);
        game.Script(you).QueuePriorityAt(StepStateType.Upkeep, _ =>
        {
            game.AddMana(you, "20WWWWUUUUBBBBRRRRGGGG");
            return PriorityAction.Pass;
        });
        var life = you.LifeTotal;
        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Equal(ZoneType.Battlefield, source.Zone);
        Assert.Equal(2, source.Counters.Count(CounterType.Age));
        string price;
        if (tokens.Count > 0)
        {
            Assert.Equal(2, sacrifices.Count);
            Assert.All(sacrifices, paid => Assert.Contains(paid.SacrificedCard, tokens));
            price = $"sacrifice 2 {(printed == "Sacrifice a land" ? "lands" : "creatures")}";
        }
        else if (printed is "Pay 1 life" or "Pay 2 life")
        {
            var paid = printed == "Pay 1 life" ? 2 : 4;
            Assert.Equal(life - paid, you.LifeTotal);
            price = $"pay {paid} life";
        }
        else
        {
            var mana = ManaCost.Parse(printed);
            var paid = mana.Combine(mana);
            price = $"pay {paid.ToBraceString()}";
            Assert.Equal(40 - paid.TotalValue, you.ManaPool.Total);
        }
        Assert.Contains($"{name}: {price} or sacrifice {name}?", questions);
    }

    [Theory]
    [ProvesKeywordMechanism(KeywordEnforcement.BinderTrigger, "Arctic Wolves", "Cumulative upkeep")]
    [InlineData(4, true, true)]
    [InlineData(4, false, false)]
    [InlineData(3, true, false)]
    public async Task ArcticWolvesPaysFourOrSacrificesWithoutTappingLands(int lands, bool accept, bool survives)
    {
        const string name = "Arctic Wolves";
        using var game = Table.New();
        var you = game.Alice;
        var wolf = (Permanent)game.Place(you, name, ZoneType.Hand);
        game.SetTurn(you);
        game.Place(you, "Forest", ZoneType.Library);
        game.AddMana(you, "3GG");
        var before = you.Zones.Hand.Count;
        Assert.True(await game.CastAsync(you, wolf));
        await game.ResolveAsync();
        Assert.Equal(before, you.Zones.Hand.Count); // The card cast was replaced by its entry draw.
        CountersService.Add(wolf, CounterType.Age);
        var sources = Enumerable.Range(0, lands).Select(_ => (Land)game.Place(you, "Wastes")).ToArray();
        var asked = 0;
        var ageAtOffer = 0;
        game.Script(you).OtherDeclarativeYesNoAnswer = _ =>
        {
            asked++;
            ageAtOffer = wolf.Counters.Count(CounterType.Age);
            return accept;
        };
        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Equal(lands == 4 ? 1 : 0, asked);
        Assert.Equal(lands == 4 ? 2 : 0, ageAtOffer);
        Assert.Equal(survives ? ZoneType.Battlefield : ZoneType.Graveyard, wolf.Zone);
        Assert.All(sources, land => Assert.Equal(survives, land.IsTapped));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SnowUpkeepCannotUseNonsnowMana(bool snow)
    {
        using var game = WithPrintedUpkeep("Cover of Winter");
        var you = game.Alice;
        var enchantment = (Permanent)game.Place(you, "Cover of Winter");
        game.Script(you).OtherDeclarativeYesNoAnswer = _ => true;
        var land = (Land)game.Place(you, snow ? "Snow-Covered Plains" : "Plains");
        game.SetTurn(you);
        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Equal(snow, land.IsTapped);
        Assert.Equal(snow ? ZoneType.Battlefield : ZoneType.Graveyard, enchantment.Zone);
    }

    [Fact]
    public async Task TwoAgeCountersCanBePaidWithDifferentAlternatives()
    {
        using var game = WithPrintedUpkeep("Arctic Nishoba");
        var you = game.Alice;
        var source = (Permanent)game.Place(you, "Arctic Nishoba");
        CountersService.Add(source, CounterType.Age);
        var forest = (Land)game.Place(you, "Forest");
        var plains = (Land)game.Place(you, "Plains");
        game.Script(you).QueueMode(1);
        game.Script(you).OtherDeclarativeYesNoAnswer = _ => true;
        game.SetTurn(you);
        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Equal(2, source.Counters.Count(CounterType.Age));
        Assert.True(forest.IsTapped);
        Assert.True(plains.IsTapped);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task APreventedCounterLeavesAnOptionalZeroCost(bool accept)
    {
        using var game = Table.New();
        var you = game.Alice;
        var source = (Permanent)game.Place(you, "Arctic Wolves");
        game.Place(game.Bob, "Solemnity");
        var questions = new List<string>();
        game.Script(you).OtherDeclarativeYesNoAnswer = question => { questions.Add(question); return accept; };
        game.SetTurn(you);
        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Equal(0, source.Counters.Count(CounterType.Age));
        Assert.Equal("Arctic Wolves: pay {0} or sacrifice Arctic Wolves?", Assert.Single(questions));
        Assert.Equal(accept ? ZoneType.Battlefield : ZoneType.Graveyard, source.Zone);
    }

    [Fact]
    public async Task TwoInstancesCountTheSameCountersAndUseRestrictedMana()
    {
        using var game = WithPrintedUpkeep("Arctic Wolves", copies: 2);
        var you = game.Alice;
        var source = (Permanent)game.Place(you, "Arctic Wolves");
        var questions = new List<string>();
        game.Script(you).OtherDeclarativeYesNoAnswer = question => { questions.Add(question); return true; };
        game.SetTurn(you);
        game.Script(you).QueuePriorityAt(StepStateType.Upkeep, _ =>
        {
            StartingMana.AddManaToPool(you, ManaCost.Parse("{6}"), SpendRestriction.CumulativeUpkeepOnly);
            return PriorityAction.Pass;
        });
        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Equal(2, source.Counters.Count(CounterType.Age));
        Assert.Equal(["Arctic Wolves: pay {2} or sacrifice Arctic Wolves?", "Arctic Wolves: pay {4} or sacrifice Arctic Wolves?"], questions);
        Assert.Equal(ZoneType.Battlefield, source.Zone);
    }

    [Fact]
    public async Task AShortageOfLandsDoesNotPartiallyPayTheCost()
    {
        using var game = Table.New();
        var you = game.Alice;
        var source = (Permanent)game.Place(you, "Polar Kraken");
        var land = game.Place(you, "Forest");
        CountersService.Add(source, CounterType.Age);
        var sacrifices = game.Record<PermanentSacrificedEvent>();
        game.SetTurn(you);
        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Equal(ZoneType.Graveyard, source.Zone);
        Assert.Equal(ZoneType.Battlefield, land.Zone);
        Assert.Same(source, Assert.Single(sacrifices).SacrificedCard);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ACombinedCostNeedsAllItsManaAndLife(bool enoughMana)
    {
        using var game = WithPrintedUpkeep("Infernal Darkness");
        var you = game.Alice;
        var source = (Permanent)game.Place(you, "Infernal Darkness");
        CountersService.Add(source, CounterType.Age);
        var swamp = (Land)game.Place(you, "Swamp");
        var second = (Land)game.Place(you, enoughMana ? "Swamp" : "Plains");
        var life = you.LifeTotal;
        game.SetTurn(you);
        game.Script(you).OtherDeclarativeYesNoAnswer = _ => true;
        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Equal(enoughMana ? ZoneType.Battlefield : ZoneType.Graveyard, source.Zone);
        Assert.Equal(life - (enoughMana ? 2 : 0), you.LifeTotal);
        Assert.Equal(enoughMana, swamp.IsTapped);
        Assert.Equal(enoughMana, second.IsTapped);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task TheDiscardPriceNeedsTwoDifferentCards(int handSize)
    {
        using var game = WithPrintedUpkeep("Vexing Sphinx");
        var you = game.Alice;
        var source = (Permanent)game.Place(you, "Vexing Sphinx");
        CountersService.Add(source, CounterType.Age);
        for (var i = 0; i < handSize; ++i) game.Place(you, "Island", ZoneType.Hand);
        game.SetTurn(you);
        game.Script(you).OtherDeclarativeYesNoAnswer = _ => true;
        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Equal(handSize == 2 ? ZoneType.Battlefield : ZoneType.Graveyard, source.Zone);
        Assert.Equal(handSize == 2 ? 0 : 1, you.Zones.Hand.Count);
    }

    [Fact]
    public async Task RestrictedUpkeepManaCannotCastASpell()
    {
        using var game = Table.New();
        var you = game.Alice;
        var bear = game.Place(you, "Grizzly Bears", ZoneType.Hand);
        game.SetTurn(you);
        StartingMana.AddManaToPool(you, ManaCost.Parse("1G"), SpendRestriction.CumulativeUpkeepOnly);

        Assert.False(await game.CastAsync(you, bear));
        Assert.Equal(ZoneType.Hand, bear.Zone);
    }

    [Fact]
    public async Task DoublingTheCounterRaisesThePrice()
    {
        using var game = Table.New();
        var you = game.Alice;
        var source = (Permanent)game.Place(you, "Arctic Wolves");
        CountersService.Add(source, CounterType.Age);
        game.Place(you, "Doubling Season");
        var questions = new List<string>();
        game.Script(you).OtherDeclarativeYesNoAnswer = question => { questions.Add(question); return true; };
        game.SetTurn(you);
        game.Script(you).QueuePriorityAt(StepStateType.Upkeep, _ =>
        {
            game.AddMana(you, "6");
            return PriorityAction.Pass;
        });
        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Equal(3, source.Counters.Count(CounterType.Age));
        Assert.Equal("Arctic Wolves: pay {6} or sacrifice Arctic Wolves?", Assert.Single(questions));
        Assert.Equal(ZoneType.Battlefield, source.Zone);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheAbilityKeepsItsControllerAfterControlChanges(bool pay)
    {
        using var game = Table.New();
        var you = game.Alice;
        var opponent = game.Bob;
        var source = (Permanent)game.Place(you, "Arctic Wolves");
        var land = (Land)game.Place(you, "Forest");
        game.SetTurn(you);
        var answers = 0;
        game.Script(you).OtherDeclarativeYesNoAnswer = _ => { answers++; return pay; };
        game.Script(opponent).OtherDeclarativeYesNoAnswer = _ => throw new InvalidOperationException("Wrong payer");
        game.Script(you).QueuePriorityAt(StepStateType.Upkeep, _ =>
        {
            game.Services.Effects.Register(ControlEffects.Gain(source, opponent));
            game.AddMana(you, "1");
            return PriorityAction.Pass;
        });
        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Equal(1, answers);
        Assert.Equal(1, source.Counters.Count(CounterType.Age));
        Assert.Same(opponent, source.Controller);
        Assert.Equal(ZoneType.Battlefield, source.Zone);
        Assert.Equal(pay, land.IsTapped);
    }

    [Theory]
    [InlineData("Swords to Plowshares", ZoneType.Exile)]
    [InlineData("Ephemerate", ZoneType.Battlefield)]
    public async Task AnObjectThatLeavesDoesNotAge(string response, ZoneType zone)
    {
        using var game = Table.New();
        var you = game.Alice;
        var source = (Permanent)game.Place(you, "Arctic Wolves");
        var spell = game.Place(you, response, ZoneType.Hand);
        game.Place(you, "Forest", ZoneType.Library);
        game.SetTurn(you);
        game.Script(you).OtherDeclarativeYesNoAnswer = _ => throw new InvalidOperationException("Stale upkeep");
        game.Script(you).QueueTargets([source]);
        game.Script(you).QueuePriorityAt(StepStateType.Upkeep, _ =>
        {
            game.AddMana(you, "2W");
            return new PriorityAction.CastSpell(spell, []);
        });
        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Equal(zone, source.Zone);
        Assert.Equal(0, source.Counters.Count(CounterType.Age));
    }

    [Theory]
    [InlineData("Arctic Wolves", "3GG", "12", true)]
    [InlineData("Arctic Wolves", "3GG", "12", false)]
    [InlineData("Illusionary Forces", "3U", "UUUUUU", true)]
    [InlineData("Illusionary Forces", "3U", "UUUUUU", false)]
    public async Task BothBotsCastPayAndDeclineInFourSeatGames(string name, string castMana, string upkeepMana, bool clientBot)
    {
        const int seed = 53;
        var deck = new TestSeat(Deck: Enumerable.Repeat("Wastes", 8).ToArray());
        using var game = new TestGame(deck, deck, deck, seed, dave: deck, playersGame: true);
        var you = game.Alice;
        game.SetAgent(you, clientBot ? BotSeat.Create(you, "Midrange", seed: seed) : new HeuristicBotAgent());
        game.Place(you, "Grizzly Bears");
        game.Place(game.Bob, "Grizzly Bears");
        var source = (Permanent)game.Place(you, name, ZoneType.Hand);
        var casts = game.Record<SpellCastEvent>();
        game.SetTurn(you);
        game.AddMana(you, castMana);
        await game.ResolveAsync();

        Assert.Contains(casts, cast => ReferenceEquals(cast.Spell.Card, source));
        Assert.Equal(ZoneType.Battlefield, source.Zone);
        game.Services.EventBus.Subscribe<StepStartedEvent>(step =>
        {
            if (step.StepType == StepStateType.Upkeep) game.AddMana(you, upkeepMana);
        });
        await game.BeginStepAsync(StepStateType.Upkeep);
        Assert.Equal(1, source.Counters.Count(CounterType.Age));
        Assert.Equal(ZoneType.Battlefield, source.Zone);

        for (var i = 0; i < 4; ++i) CountersService.Add(source, CounterType.Age);
        game.SetTurn(you, turn: 2);
        await game.BeginStepAsync(StepStateType.Upkeep);
        Assert.Equal(ZoneType.Graveyard, source.Zone);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task BotsPayAnAffordableUpkeepToAvoidLethalLifeLoss(bool clientBot, bool fourSeats)
    {
        await PlayIllusionsUpkeep(clientBot, fourSeats, life: 15, lands: 6, pays: true);
        await PlayIllusionsUpkeep(clientBot, fourSeats, life: 25, lands: 6, pays: false);
        await PlayIllusionsUpkeep(clientBot, fourSeats, life: 15, lands: 5, pays: false);
    }

    private static async Task PlayIllusionsUpkeep(bool clientBot, bool fourSeats, int life, int lands, bool pays)
    {
        const int seed = 53;
        var deck = new TestSeat(Deck: Enumerable.Repeat("Wastes", 8).ToArray());
        using var game = new TestGame(deck with { Life = life }, deck, fourSeats ? deck : null, seed,
            dave: fourSeats ? deck : null, playersGame: true);
        var you = game.Alice;
        game.SetAgent(you, clientBot ? BotSeat.Create(you, "Midrange", seed) : new HeuristicBotAgent());
        var source = (Permanent)game.Place(you, "Illusions of Grandeur");
        for (var i = 0; i < 2; ++i) CountersService.Add(source, CounterType.Age);
        var sources = Enumerable.Range(0, lands).Select(_ => (Permanent)game.Place(you, "Island")).ToArray();
        Assert.All(sources, land => Assert.False(land.IsTapped));
        game.SetTurn(you, turn: 3);
        var moves = game.Record<CardMovedEvent>();
        var taps = game.Record<PermanentTappedEvent>();

        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Equal(pays, source.IsPresentOnBattlefield);
        Assert.Equal(!pays, moves.Any(move => ReferenceEquals(move.Card, source)
            && move.FromZone == ZoneType.Battlefield && move.ToZone == ZoneType.Graveyard));
        Assert.Equal(life - (pays ? 0 : 20), you.LifeTotal);
        Assert.Equal(!pays && life <= 20, you.HasLost);
        Assert.Equal(pays ? lands : 0, taps.Count(tap => sources.Contains(tap.Permanent)));
        Assert.All(sources, land => Assert.Equal(pays, land.IsTapped));
    }

    [Theory]
    [InlineData(8, true)]
    [InlineData(1, false)]
    public async Task TheBotKeepsAnOpenLethalAttackerIfTheLifePriceIsSurvivable(int life, bool pays)
    {
        using var game = new TestGame(alice: new(Life: life), bob: new(Life: 5), playersGame: true);
        var you = game.Alice;
        game.SetAgent(you, new HeuristicBotAgent());
        var source = (Permanent)game.Place(you, "Gallowbraid");
        game.SetTurn(you, turn: 2);

        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Equal(pays ? ZoneType.Battlefield : ZoneType.Graveyard, source.Zone);
        Assert.Equal(life - (pays ? 1 : 0), you.LifeTotal);
    }

    private static TestGame WithPrintedUpkeep(string name, int copies = 1) =>
        new(definitions: PrintedUpkeepDefinition(name, copies));

    private static Dictionary<string, CardDefinition> PrintedUpkeepDefinition(string name, int copies = 1)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var line = PrintedLines.Of(row).Single(line => line.Text.StartsWith("Cumulative upkeep", StringComparison.Ordinal));
        var reading = Assert.IsType<LineReading>(Family.Read(row, line));
        var ability = Assert.Single(Family.Define(reading)!.Value);
        var shell = CardDefinition.Enchantment(name, row.ManaCost ?? "{1}");
        for (var i = 0; i < copies; ++i) shell.WithAbility(ability);
        return new Dictionary<string, CardDefinition> { [name] = shell.Build() };
    }
}
