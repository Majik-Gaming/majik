using Majik.Bot;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Rules;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using CastSpell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
public sealed partial class SquadPaymentInAGameTests
{
    private const string Hullbreachers = "Imperial Hullbreachers";

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(3, true)]
    public async Task SquadJoinsTheTotalWithoutKickingTheSpell(int times, bool fourSeats)
    {
        using var game = new TestGame(carol: fourSeats ? new() : null, dave: fourSeats ? new() : null);
        var printed = game.Place(game.Alice, Hullbreachers, ZoneType.Hand);
        var price = Assert.Single(printed.PrintedSquad).Price.ToBraceString();
        var card = Fixture(game, SquadFixture("Hullbreacher payment fixture", "{2}{W}", price));
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "8W");
        game.Script(game.Alice).QueueX(times);

        await Cast(game, card);
        var spell = Assert.IsType<CastSpell>(game.Services.Stack.Top);
        Assert.Equal(3 + 2 * times, spell.TotalManaSpentThisCast);
        Assert.Equal(times, spell.SquadPaid.Sum(payment => payment.Times));
        Assert.False(spell.WasKicked);
        Assert.False(card.WasOffspringPaid);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, card.Zone);
        Assert.Equal(times, card.SquadPaid.Sum(payment => payment.Times));
    }

    [Fact]
    public async Task EqualPricesAreSeparateAndColoredPipsSurviveTheReduction()
    {
        using var game = new TestGame();
        var card = Fixture(game, SquadFixture("Two squad payments", "{W}", "{2}{W}", "{2}{W}")
            .WithAbility(new PrintedOffspringDef(new CostDef.Mana("{1}"))));
        var reducer = game.Place(game.Alice, "Ornithopter");
        reducer.AddAbility(new SpellCostReductionAbility(c => c == card, (_, _) => 5, "Reduce fixture costs by {5}"));
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "1WWWW");
        game.Script(game.Alice).QueueX(1);
        game.Script(game.Alice).QueueX(2);

        await Cast(game, card);
        var spell = Assert.IsType<CastSpell>(game.Services.Stack.Top);
        Assert.Equal([1, 2], spell.SquadPaid.Select(payment => payment.Times));
        Assert.Equal([0, 1], spell.SquadPaid.Select(payment => payment.Instance.Ordinal));
        Assert.Equal(5, spell.TotalManaSpentThisCast);
        Assert.Equal(0, game.Alice.ManaPool.Total);
        Assert.False(spell.WasKicked);
        Assert.False(card.WasOffspringPaid);
    }

    [Theory]
    [InlineData(true, 3)]
    [InlineData(false, 5)]
    public async Task AResolvingOfferAddsSquadToItsFreeOrAlternativeCast(bool free, int total)
    {
        using var game = new TestGame();
        var card = Fixture(game, SquadFixture("Squad offer", "{5}{U}", "{2}"));
        game.Services.Zones.MoveCard(card, ZoneType.Hand, ZoneType.Exile);
        game.Place(game.Bob, "Trinisphere");
        game.AddMana(game.Alice, "4W");
        game.Script(game.Alice).QueueX(free ? 1 : 2);
        if (!free) game.Script(game.Alice).QueueMode(0);
        var effect = free ? EffectCast.WithoutPaying()
            : EffectCast.ForMadness(Majik.Core.ValueObjects.ManaCost.Parse("{W}"));
        Assert.True(await game.Context(game.Alice).CastWhileResolving!(game.Alice, card, effect, CancellationToken.None));
        var spell = Assert.IsType<CastSpell>(game.Services.Stack.Top);
        Assert.Equal(total, spell.TotalManaSpentThisCast);
        Assert.Equal(free ? 1 : 2, Assert.Single(spell.SquadPaid).Times);
    }

    [Theory]
    [InlineData("Convoke", "Savannah Lions")]
    [InlineData("Improvise", "Ornithopter")]
    public async Task TwoPermanentsCanPayPartOfTheSquadBill(string keyword, string helper)
    {
        using var game = new TestGame();
        var card = Fixture(game, SquadFixture("Squad with assistance", "{W}", "{2}").WithKeyword(keyword));
        var first = Assert.IsAssignableFrom<Permanent>(game.Place(game.Alice, helper));
        var second = Assert.IsAssignableFrom<Permanent>(game.Place(game.Alice, helper));
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "W");
        game.Script(game.Alice).QueueX(1);
        game.Script(game.Alice).QueueChoice(options => options);

        await Cast(game, card);
        var spell = Assert.IsType<CastSpell>(game.Services.Stack.Top);
        Assert.Equal(1, Assert.Single(spell.SquadPaid).Times);
        Assert.Equal(1, spell.TotalManaSpentThisCast);
        Assert.True(first.IsTapped);
        Assert.True(second.IsTapped);
    }

    [Fact]
    public async Task CommanderTaxAndAffinityAreAppliedToTheSquadTotal()
    {
        const string name = "Ghalta, Primal Hunger";
        var fixture = SquadFixture(name, "{W}", "{2}").WithSupertype(CardSupertype.Legendary)
            .WithAbility(CostModifierFamily.ReadSpellReduction("Affinity for artifacts")!).Build();
        using var game = new TestGame(new(Commanders: [name]), new(Commanders: ["Isamaru, Hound of Konda"]),
            format: GameFormat.Commander, definitions: new Dictionary<string, CardDefinition> { [name] = fixture });
        var card = Assert.Single(game.CommandersOf(game.Alice));
        game.Game.Commanders.NoteCastFromCommandZone(card, game.Alice);
        game.Place(game.Alice, "Ornithopter");
        game.Place(game.Alice, "Ornithopter");
        var tax = game.Place(game.Bob, "Ornithopter");
        tax.AddAbility(new SpellCostIncreaseAbility(c => c == card, (_, _) => 1, "Increase fixture costs by {1}"));
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "3W");
        game.Script(game.Alice).QueueX(1);
        await Cast(game, card);
        Assert.Equal(4, Assert.IsType<CastSpell>(game.Services.Stack.Top).TotalManaSpentThisCast);
        Assert.Equal(1, Assert.Single(card.SquadPaid).Times);
    }

    [Fact]
    public async Task ASpellCopyKeepsItsCountButABattlefieldCopyAndARecastStartFresh()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var card = Fixture(game, SquadFixture("Squad copy fixture", "{W}", "{2}"));
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "4W");
        game.Script(game.Alice).QueueX(2);
        await Cast(game, card);
        var original = Assert.IsType<CastSpell>(game.Services.Stack.Top);
        SpellCopier.PushCopyOfTopSpell(game.Services.Stack, original, game.Carol);
        var copy = Assert.IsType<CastSpell>(game.Services.Stack.Top);
        Assert.Equal(original.SquadPaid, copy.SquadPaid);
        Assert.True(copy.IsCopy);

        var counter = game.Place(game.Bob, "Counterspell", ZoneType.Hand);
        game.AddMana(game.Bob, "UU");
        Assert.True(await game.CastAsync(game.Bob, counter, original));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, card.Zone);
        Assert.Empty(card.SquadPaid);

        var entrant = Assert.IsAssignableFrom<Permanent>(Assert.Single(game.Carol.Zones.Battlefield.CardsView.OfType<Card>(), candidate => !candidate.SquadPaid.IsEmpty));
        Assert.True(entrant.IsToken);
        Assert.False(entrant.WasCast);
        Assert.Equal(2, Assert.Single(entrant.SquadPaid).Times);
        var ordinaryCopy = Assert.Single(TokenFactory.CreateCopies(entrant, game.Bob));
        Assert.Empty(ordinaryCopy.SquadPaid);
        game.Leave(entrant, ZoneType.Exile);
        Assert.Empty(entrant.SquadPaid);

        game.Services.Zones.MoveCard(card, ZoneType.Graveyard, ZoneType.Hand);
        game.AddMana(game.Alice, "W");
        await Cast(game, card);
        await game.ResolveAsync();
        Assert.Empty(card.SquadPaid);
    }

    [Theory]
    [InlineData(false, false, 3)]
    [InlineData(true, false, 3)]
    [InlineData(false, true, 1)]
    [InlineData(true, true, 1)]
    public async Task BothBotsPayWithManaLeftAfterTheirBestFollowUp(bool client, bool followUp, int expected)
    {
        using var game = new TestGame();
        var card = Fixture(game, SquadFixture("Bot squad fixture", "{W}", "{2}"));
        if (followUp)
        {
            var other = Fixture(game, CardDefinition.Creature("Follow-up creature", "{3}{R}", 3, 3));
            Assert.True(CardImplementation.IsPlayable(other, out var why), why);
        }
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "6WR");
        game.SetAgent(game.Alice, client ? new BotPlayerAgent(game.Alice, new BotConfig("Default")) : new HeuristicBotAgent());

        await Cast(game, card);
        Assert.Equal(expected, Assert.Single(Assert.IsType<CastSpell>(game.Services.Stack.Top).SquadPaid).Times);
    }

    [Fact]
    public void ThePoolHasFourteenFixedPricesAndTheNonmanaCostsNameTheMissingLine()
    {
        using var game = new TestGame(playersGame: true);
        var tally = (Mana: 0, Other: 0);
        foreach (var row in EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue).Where(row =>
            CardDataKeywords(row).Any(keyword => keyword.Name == PrintedSquadDef.NameOfKeyword)).DistinctBy(row => row.Name))
        {
            var card = game.Place(game.Alice, row.Name, ZoneType.Hand);
            foreach (var keyword in CardDataKeywords(row).Where(keyword => keyword.Name == PrintedSquadDef.NameOfKeyword))
            {
                if (PrintedSquadDef.ReadPrice(keyword.Parameter) is not { } price)
                {
                    Assert.Empty(card.PrintedSquad);
                    Assert.False(CardImplementation.IsPlayable(card, out var reason), row.Name);
                    Assert.Contains(keyword.Printed, reason);
                    tally.Other++;
                }
                else
                {
                    // Whatever type the card has: one of the pool is an enchantment.
                    Assert.Equal(price, Assert.Single(card.PrintedSquad).Price);
                    tally.Mana++;
                }
            }
        }
        Assert.Equal((14, 2), tally);
    }

    [Fact]
    public async Task EachPrintedManaPriceJoinsThatPrintsOwnManaCost()
    {
        using var game = new TestGame(carol: new(), dave: new());
        game.SetTurn(game.Alice);
        var pool = EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue);
        foreach (var row in pool.Where(row => CardDataKeywords(row).Any(keyword => keyword.Name == PrintedSquadDef.NameOfKeyword)))
        {
            foreach (var keyword in CardDataKeywords(row).Where(keyword => keyword.Name == PrintedSquadDef.NameOfKeyword))
            {
                if (PrintedSquadDef.ReadPrice(keyword.Parameter) is not { } price) continue;
                var printedMana = Assert.IsType<string>(row.ManaCost);
                var baseCost = Majik.Core.ValueObjects.ManaCost.Parse(printedMana);
                var total = baseCost.Combine(price);
                var card = Fixture(game, SquadFixture("Printed squad price fixture", printedMana, price.ToBraceString()));
                game.AddMana(game.Alice, total.ToBraceString());
                game.Script(game.Alice).QueueX(1);
                await Cast(game, card);
                Assert.Equal(total.TotalValue, Assert.IsType<CastSpell>(game.Services.Stack.Top).TotalManaSpentThisCast);
                Assert.Equal(0, game.Alice.ManaPool.Total);
                await game.ResolveAsync();
                Assert.Equal(1, Assert.Single(card.SquadPaid).Times);
            }
        }
    }

    [Fact]
    public async Task AFormerlyPaidCardThatLeavesAndReturnsIsANewObject()
    {
        using var game = new TestGame();
        var card = Fixture(game, SquadFixture("Squad blink fixture", "{W}", "{1}"));
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "1W");
        game.Script(game.Alice).QueueX(1);
        await Cast(game, card);
        await game.ResolveAsync();
        var old = card.Ref;
        Assert.Equal(1, Assert.Single(card.SquadPaid).Times);

        game.Leave(card, ZoneType.Exile);
        game.Services.Zones.MoveCard(card, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
        Assert.Equal(ZoneType.Battlefield, card.Zone);
        Assert.NotEqual(old, card.Ref);
        Assert.Empty(card.SquadPaid);
    }

    private static IReadOnlyList<Majik.Core.CardData.Parsing.PrintedKeyword> CardDataKeywords(CardEntity row) =>
        row.OracleText?.Contains(PrintedSquadDef.NameOfKeyword, StringComparison.Ordinal) == true
            ? Majik.Core.CardData.Parsing.PrintedKeywordLines.Parse(row.OracleText) : [];

    private static CardDefinitionBuilder SquadFixture(string name, string mana, params string[] prices)
    {
        var fixture = CardDefinition.Creature(name, mana, 2, 2);
        foreach (var price in prices) fixture.WithAbility(new PrintedSquadDef(new CostDef.Mana(price)));
        return fixture;
    }

    private static Permanent Fixture(TestGame game, CardDefinitionBuilder builder) =>
        game.Place(game.Alice, Assert.IsAssignableFrom<Permanent>(DefinitionBuild.Build(builder.Build(), game.Alice)), ZoneType.Hand);

    private static async Task Cast(TestGame game, ICard card) =>
        Assert.True(await game.CastAsync(game.Alice, card), string.Join(" / ", game.Script(game.Alice).ActionsReversed));
}
