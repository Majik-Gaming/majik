using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Game.Casting;
using Majik.Core.Game.Offering;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(OrderedPowerDrawHandCastFamily.FamilyName)]
public sealed class OrderedPowerDrawHandCastInAGameTests
{
    private const string Expertise = "Rishkar's Expertise";
    private const string Cost = "4GG";
    private const string Draw = "Draw cards equal to the greatest power among creatures you control.";
    private const string Cast = "You may cast a spell with mana value 5 or less from your hand without paying its mana cost.";

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();
    public static bool Selects(CardEntity card) => card.Name == Expertise;

    [Fact]
    public void BothOwnedParagraphsComposeInPrintedOrder()
    {
        var card = EmbeddedCardRepository.Shared.GetByName(Expertise)!;
        var family = new OrderedPowerDrawHandCastFamily();
        var paragraphs = PrintedLines.Of(card).Skip(1).Select(part =>
        {
            var reading = Assert.IsType<LineReading>(family.Read(card, part));
            family.TryRender(reading).Should().Be(part.RecordText);
            family.Uncite(family.Cite(reading), card).Should().Be(reading);
            return family.DefineSpell(reading)!;
        }).ToArray();

        var composed = DefinitionGenerator.ComposeSpellParagraphs(paragraphs[0], paragraphs[1]);
        var sequence = Assert.IsType<EffectDef.Sequence>(composed!.Effect);
        Assert.IsType<QuantityDef.InView>(Assert.IsType<EffectDef.Draw>(sequence.Steps[0]).Count);
        Assert.IsType<EffectDef.CastFromHandForFree>(sequence.Steps[1]).Maximum.Should().Be(QuantityDef.Of(5));
        DefinitionGenerator.ComposeSpellParagraphs(paragraphs[1], paragraphs[0]).Should().BeNull();
        NamedCardFactory.DefinitionOf(Expertise)!.Faces[0].Spell.Should().Be(composed);
    }

    [Theory]
    [InlineData(Draw)]
    [InlineData(Cast)]
    [InlineData(Cast + "\n" + Draw)]
    [InlineData(Draw + " " + Cast)]
    [InlineData(Draw + "\n" + Cast + "\nDraw a card.")]
    [InlineData("Choose one —\n• " + Draw + "\n• " + Cast)]
    [InlineData("Target creature gains “" + Draw + "\n" + Cast + "”")]
    public void TheFamilyRequiresBothIndependentParagraphsInOrder(string oracle)
    {
        var card = new CardEntity { Name = "Zz Expertise", TypeLine = "Sorcery", OracleText = oracle };
        var family = new OrderedPowerDrawHandCastFamily();
        PrintedLines.Of(card).Should().OnlyContain(line => family.Read(card, line) == null);
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task DrawsCurrentGreatestPowerBeforeOfferingTheNewHand(int seats, bool cast)
    {
        CardPlayability.RefusedIn([Expertise], EmbeddedCardRepository.Shared, seats).Should().BeEmpty();
        var table = new TestSeat(Deck: ["Spined Wurm", "Forest", "Forest", "Forest", "Forest", "Forest"],
            Commanders: ["Ghalta, Primal Hunger"]);
        var extra = seats == 4 ? table : null;
        using var game = new TestGame(table, table, extra, dave: extra, format: GameFormat.Commander, playersGame: true);
        var you = game.Players[^1];
        game.SetTurn(you);
        var strongest = (Permanent)game.Place(you, "Grizzly Bears");
        game.Place(you, "Centaur Courser");
        game.Place(game.Alice, "Spined Wurm");
        var expensive = game.Place(you, "Colossal Dreadmaw", ZoneType.Hand);
        var alreadyHeld = game.Place(you, "Llanowar Elves", ZoneType.Hand);
        var deck = you.Zones.Library.GetCards();
        var five = deck.Single(card => card.Name == "Spined Wurm");
        you.Zones.Library.RemoveCard(five);
        ((Zone)you.Zones.Library).InsertCardAt(0, five);

        var spell = await ScenarioKit.Cast(game, you, Expertise, Cost);
        CountersService.Add(strongest, CounterType.PlusOnePlusOne, 2);
        var draws = game.Record<CardDrawnEvent>();
        var casts = game.Record<SpellCastEvent>();
        var asked = false;
        game.Script(you).QueueFromHand(candidates =>
        {
            asked = true;
            draws.Should().HaveCount(4);
            draws.Should().OnlyContain(draw => draw.Player == you);
            candidates.Should().BeEquivalentTo(new[] { five, alreadyHeld });
            candidates.Should().NotContain(expensive);
            return cast ? five : null;
        });

        await game.ResolveAsync();

        asked.Should().BeTrue();
        spell.Zone.Should().Be(ZoneType.Graveyard);
        casts.Select(castEvent => castEvent.Spell.Card).Should().Equal(cast ? [five] : Array.Empty<ICard>());
        five.Zone.Should().Be(cast ? ZoneType.Battlefield : ZoneType.Hand);
        expensive.Zone.Should().Be(ZoneType.Hand);
    }

    [Fact]
    public async Task AnEmptyBattlefieldStillOffersAnExistingCardAndSetsXToZero()
    {
        using var game = new TestGame();
        var card = game.Place(game.Alice, "Walking Ballista", ZoneType.Hand);
        await ScenarioKit.Cast(game, game.Alice, Expertise, Cost);
        var casts = game.Record<SpellCastEvent>();
        var draws = game.Record<CardDrawnEvent>();
        game.Script(game.Alice).QueueFromHand(card);

        await game.ResolveAsync();

        draws.Should().BeEmpty();
        var paid = Assert.Single(casts).Spell;
        paid.Card.Should().BeSameAs(card);
        paid.ChosenX.Should().Be(0);
    }

    [Fact]
    public async Task BothHalvesCanBeCastFromHandWithFuse()
    {
        using var game = new TestGame();
        var card = game.Place(game.Alice, "Wear // Tear", ZoneType.Hand);
        var artifact = game.Place(game.Bob, "Mind Stone");
        var enchantment = game.Place(game.Bob, "Glorious Anthem");
        await ScenarioKit.Cast(game, game.Alice, Expertise, Cost);
        var casts = game.Record<SpellCastEvent>();
        game.Script(game.Alice).QueueFromHand(candidates =>
        {
            candidates.Should().Contain(card);
            var ways = ResolvingCasts.Ways(card, game.Alice, EffectCast.WithoutPaying(6),
                game.Context(), game.Services.Effects, out _);
            var fuse = Assert.Single(ways, way => way.Kind == CastOptions.FuseKind);
            var belowThree = ResolvingCasts.Ways(card, game.Alice, EffectCast.WithoutPaying(3),
                game.Context(), game.Services.Effects, out _);
            belowThree.Should().HaveCount(2).And.NotContain(way => way.Kind == CastOptions.FuseKind);
            game.Script(game.Alice).QueueMode(ways.ToList().IndexOf(fuse));
            return card;
        });
        game.Script(game.Alice).QueueModes([.. SplitCardCast.FusedModeChoice]);
        game.Script(game.Alice).QueueTargets([artifact]);
        game.Script(game.Alice).QueueTargets([enchantment]);

        await game.ResolveAsync();

        game.Script(game.Alice).ActionsReversed.Should().BeEmpty();
        Assert.Single(casts).Spell.Card.Should().BeSameAs(card);
        artifact.Zone.Should().Be(ZoneType.Graveyard);
        enchantment.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFreeHandCastStillRequiresItsTax(bool canPay)
    {
        using var game = new TestGame();
        var shock = game.Place(game.Alice, "Shock", ZoneType.Hand);
        await ScenarioKit.Cast(game, game.Alice, Expertise, Cost);
        game.Place(game.Bob, "Thalia, Guardian of Thraben");
        var land = canPay ? (Permanent)game.Place(game.Alice, "Forest") : null;
        var asked = false;
        game.Script(game.Alice).QueueFromHand(candidates =>
        {
            asked = true;
            candidates.Should().ContainSingle().Which.Should().BeSameAs(shock);
            return shock;
        });
        game.Script(game.Alice).QueueTargets([game.Bob]);

        await game.ResolveAsync();

        asked.Should().Be(canPay);
        game.Script(game.Alice).ActionsReversed.Should().BeEmpty();
        shock.Zone.Should().Be(canPay ? ZoneType.Graveyard : ZoneType.Hand);
        game.Bob.LifeTotal.Should().Be(canPay ? 18 : 20);
        if (land is not null) land.IsTapped.Should().BeTrue();
    }

    [Fact]
    public async Task ASpellThatCostsTooMuchOrCannotBePaidNeverPromptsForAHandCard()
    {
        using var game = new TestGame();
        var expensive = game.Place(game.Alice, "Colossal Dreadmaw", ZoneType.Hand);
        var sacrifice = game.Place(game.Alice, "Village Rites", ZoneType.Hand);
        await ScenarioKit.Cast(game, game.Alice, Expertise, Cost);
        game.Script(game.Alice).QueueFromHand(_ => throw new InvalidOperationException("No cast should be offered."));

        await game.ResolveAsync();

        expensive.Zone.Should().Be(ZoneType.Hand);
        sacrifice.Zone.Should().Be(ZoneType.Hand);
    }
}
