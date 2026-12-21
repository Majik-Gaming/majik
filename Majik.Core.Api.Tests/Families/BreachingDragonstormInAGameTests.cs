using System.Globalization;
using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.MDFCs;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed partial class BreachingDragonstormInAGameTests
{
    internal const string Breaching = "Breaching Dragonstorm";
    private const string Family = "line." + TriggeredLineFamily.FamilyName;
    internal const string Partition = EntryBoundedFreeCastPartition.Name;

    [GeneratedRegex(@"if that spell's mana value is (\d+) or less\. If you don't, put that card into your hand\.$")]
    private static partial Regex LimitWords();

    private static int Expected(LineReading reading) => ReadLimit(TriggeredLineProof.Line(reading));

    private static int ReadLimit(string line)
    {
        var words = LimitWords().Match(line);
        Assert.True(words.Success);
        return int.Parse(words.Groups[1].Value, CultureInfo.InvariantCulture);
    }

    private static async Task Baseline(TestGame game, int limit, TriggeredAbilityDef? frame)
    {
        var player = game.Alice;
        var definition = CardDefinition.Enchantment("Exile fixture", "");
        if (frame is not null) definition.WithAbility(frame);
        foreach (var cost in new[] { limit, limit + 1 })
        {
            var card = Creature(game, player, cost);
            var offers = 0;
            game.Script(player).OtherOptionalAnswer = () => { offers++; return true; };
            var source = (Permanent)DefinitionBuild.Build(definition.Build(), player);
            await game.EnterAsync(player, source);
            await game.ResolveAsync();
            var accepted = cost == limit;
            offers.Should().Be(accepted ? 1 : 0);
            card.Zone.Should().Be(accepted ? ZoneType.Battlefield : ZoneType.Hand);
        }
    }

    private static async Task PlayCard(TestGame game, Player player, string name, int maximum)
    {
        var hit = Creature(game, player, maximum);
        game.Script(player).QueueYesNo(true);
        await game.EnterAsync(player, name);
        await game.ResolveAsync();
        hit.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheDeckBuiltCardFinishesBothAbilitiesInAPlayersGame(int seats)
    {
        CardPlayability.RefusedIn([Breaching], EmbeddedCardRepository.Shared, seats).Should().BeEmpty();
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        using var game = new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null, playersGame: true);
        var player = game.Players[^1];
        game.SetTurn(player);
        var source = game.Place(player, Breaching, ZoneType.Hand);
        var dragon = PlaceOnTop(game, player, "Universal Automaton");
        var land = PlaceOnTop(game, player, "Forest");
        var casts = game.Record<SpellCastEvent>();
        game.Script(player).QueueYesNo(true);
        game.AddMana(player, "4R");

        (await game.CastAsync(player, source)).Should().BeTrue();
        await game.ResolveAsync();

        land.Zone.Should().Be(ZoneType.Exile);
        dragon.Zone.Should().Be(ZoneType.Battlefield);
        source.Zone.Should().Be(ZoneType.Hand);
        Assert.IsType<Spell>(Assert.Single(casts, cast => cast.Spell.Card == dragon).Spell).ManaSpent.Total.Should().Be(0);
    }

    [Theory]
    [InlineData(8, true, true)]
    [InlineData(8, false, false)]
    [InlineData(9, true, false)]
    public async Task TheFirstNonlandIsOfferedOnlyThroughThePrintedLimit(int cost, bool answer, bool cast)
    {
        using var game = new TestGame();
        var beyond = PlaceOnTop(game, game.Alice, "Grizzly Bears");
        var hit = Creature(game, game.Alice, cost);
        var secondLand = PlaceOnTop(game, game.Alice, "Wastes");
        var firstLand = PlaceOnTop(game, game.Alice, "Forest");
        var moves = game.Record<CardMovedEvent>();
        var reveals = game.Record<CardRevealedEvent>();
        var casts = game.Record<SpellCastEvent>();
        var offers = 0;
        game.Script(game.Alice).OtherOptionalAnswer = () => { offers++; return answer; };

        await game.EnterAsync(game.Alice, Breaching);
        await game.ResolveAsync();

        reveals.Should().BeEmpty();
        offers.Should().Be(cost <= 8 ? 1 : 0);
        moves.Where(move => move.FromZone == ZoneType.Library && move.ToZone == ZoneType.Exile)
            .Select(move => move.Card).Should().Equal(firstLand, secondLand, hit);
        firstLand.Zone.Should().Be(ZoneType.Exile);
        secondLand.Zone.Should().Be(ZoneType.Exile);
        firstLand.MayLookAtFaceDownExile(game.Bob).Should().BeTrue();
        secondLand.MayLookAtFaceDownExile(game.Bob).Should().BeTrue();
        beyond.Zone.Should().Be(ZoneType.Library);
        hit.Zone.Should().Be(cast ? ZoneType.Battlefield : ZoneType.Hand);
        if (cast)
            Assert.IsType<Spell>(Assert.Single(casts).Spell).ManaSpent.Total.Should().Be(0);
        else casts.Should().BeEmpty();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public async Task NoNonlandLeavesEveryExiledLandInExile(int count)
    {
        using var game = new TestGame();
        var lands = Enumerable.Range(0, count).Select(_ => PlaceOnTop(game, game.Alice, "Forest")).ToArray();
        var casts = game.Record<SpellCastEvent>();

        await game.EnterAsync(game.Alice, Breaching);
        await game.ResolveAsync();

        lands.Should().OnlyContain(land => land.Zone == ZoneType.Exile);
        game.Alice.Zones.Library.Count.Should().Be(0);
        game.Alice.Zones.Hand.Count.Should().Be(0);
        casts.Should().BeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FreeCastingStillRequiresTheSacrificeCost(bool canPay)
    {
        using var game = new TestGame();
        var hit = PlaceOnTop(game, game.Alice, "Fling");
        var casts = game.Record<SpellCastEvent>();
        var fodder = canPay ? game.Place(game.Alice, "Grizzly Bears") : null;
        if (fodder is not null)
        {
            game.Script(game.Alice).QueueYesNo(true);
            game.Script(game.Alice).QueueTargets([game.Bob]);
            game.Script(game.Alice).QueueFromBattlefield(fodder);
        }

        await game.EnterAsync(game.Alice, Breaching);
        await game.ResolveAsync();

        hit.Zone.Should().Be(canPay ? ZoneType.Graveyard : ZoneType.Hand);
        if (canPay)
        {
            fodder!.Zone.Should().Be(ZoneType.Graveyard);
            game.Bob.LifeTotal.Should().Be(18);
            Assert.IsType<Spell>(Assert.Single(casts).Spell).ManaSpent.Total.Should().Be(0);
        }
        else casts.Should().BeEmpty();
    }

    [Fact]
    public async Task AnOpponentsCastRestrictionStillSendsTheHitToHand()
    {
        using var game = new TestGame();
        await game.EnterAsync(game.Bob, "Drannith Magistrate");
        var hit = PlaceOnTop(game, game.Alice, "Hill Giant");
        var casts = game.Record<SpellCastEvent>();
        game.Script(game.Alice).OtherOptionalAnswer = () =>
            throw new InvalidOperationException("A spell that cannot be cast should not be offered.");

        await game.EnterAsync(game.Alice, Breaching);
        await game.ResolveAsync();

        hit.Zone.Should().Be(ZoneType.Hand);
        casts.Should().BeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFreeSpellStillPaysTheTaxWithTheChosenLand(bool canPay)
    {
        using var game = new TestGame();
        game.Place(game.Bob, "Thalia, Guardian of Thraben");
        var hit = PlaceOnTop(game, game.Alice, "Lightning Bolt");
        var land = canPay ? (Permanent)game.Place(game.Alice, "Mountain") : null;
        if (land is not null)
        {
            game.Script(game.Alice).QueueYesNo(true);
            game.Script(game.Alice).QueueTargets([game.Bob]);
            game.Script(game.Alice).QueueMana(request => request.AnswerFrom([land]));
        }

        var casts = game.Record<SpellCastEvent>();
        await game.EnterAsync(game.Alice, Breaching);
        await game.ResolveAsync();

        if (land is null)
        {
            hit.Zone.Should().Be(ZoneType.Hand);
            casts.Should().BeEmpty();
        }
        else
        {
            hit.Zone.Should().Be(ZoneType.Graveyard);
            land.IsTapped.Should().BeTrue();
            Assert.IsType<Spell>(Assert.Single(casts).Spell).ManaSpent.Total.Should().Be(1);
        }
    }

    [Fact]
    public async Task ASpellWithXInItsManaCostIsCastWithZeroX()
    {
        using var game = new TestGame();
        var hit = PlaceOnTop(game, game.Alice, "Walking Ballista");
        var casts = game.Record<SpellCastEvent>();
        game.Script(game.Alice).QueueYesNo(true);

        await game.EnterAsync(game.Alice, Breaching);
        await game.ResolveAsync();

        var spell = Assert.IsType<Spell>(Assert.Single(casts).Spell);
        (spell.ChosenX ?? 0).Should().Be(0);
        spell.ManaSpent.Total.Should().Be(0);
        hit.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData(8, 9, "Fixture Front")]
    [InlineData(9, 8, "Fixture Back")]
    public async Task TheCastUsesTheValueOfTheProposedFace(int frontCost, int backCost, string expected)
    {
        using var game = new TestGame();
        var front = CardDefinition.Creature("Fixture Front", Cost(frontCost), 2, 2).Build();
        var back = CardDefinition.Creature("Fixture Back", Cost(backCost), 3, 3).Build();
        var definition = new CardDefinition("Fixture Front // Fixture Back", Layout.ModalDfc, Seq.Of(front.Faces[0], back.Faces[0]));
        var card = (Card)DefinitionBuild.Build(definition, game.Alice);
        card.MdfcState = new MdfcState("Fixture Front", "Fixture Back",
            MdfcFace.Permanent("Fixture Back", Cost(backCost), [CardType.Creature], [], owner =>
            {
                var face = (Card)DefinitionBuild.Build(back, owner);
                face.MdfcState = new MdfcState("Fixture Front", "Fixture Back");
                face.MdfcState.TurnBackFaceUpToEnter();
                return face;
            }, static (_, _, _, _) => SpellDefinition.Of()));
        PlaceOnTop(game, game.Alice, card);
        game.Script(game.Alice).QueueYesNo(true);
        var casts = game.Record<SpellCastEvent>();
        var announcedValues = new List<int>();
        game.Services.EventBus.Subscribe<SpellCastEvent>(cast => announcedValues.Add(SpellManaValue.Of(cast.Spell)));

        await game.EnterAsync(game.Alice, Breaching);
        await game.ResolveAsync();

        casts.Should().ContainSingle();
        game.Alice.Zones.Battlefield.CardsView.Select(card => card.Name).Should().Contain(expected);
        announcedValues.Should().Equal(8);
    }

    [Fact]
    public async Task TheOfferCannotCastOrTakeANewExileIncarnation()
    {
        using var game = new TestGame();
        var hit = PlaceOnTop(game, game.Alice, "Grizzly Bears");
        var casts = game.Record<SpellCastEvent>();
        game.Script(game.Alice).OtherOptionalAnswer = () =>
        {
            var exiled = hit.Ref;
            game.Services.Zones.MoveCard(hit, ZoneType.Exile, ZoneType.Graveyard);
            game.Services.Zones.MoveCard(hit, ZoneType.Graveyard, ZoneType.Exile);
            hit.Ref.Should().NotBe(exiled);
            return true;
        };

        await game.EnterAsync(game.Alice, Breaching);
        await game.ResolveAsync();

        hit.Zone.Should().Be(ZoneType.Exile);
        casts.Should().BeEmpty();
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Partition)]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Partition)]
    public async Task TheThirdSeatFiringKeepsItsLibraryAfterTheSourceChangesControl()
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Alice, Breaching, ZoneType.Hand);
        var aliceTop = PlaceOnTop(game, game.Alice, "Grizzly Bears");
        var bobTop = PlaceOnTop(game, game.Bob, "Forest");
        var carolTop = PlaceOnTop(game, game.Carol, "Hill Giant");
        game.Script(game.Carol).QueueYesNo(false);
        await game.Services.Zones.MoveCardAsync(source, ZoneType.Hand, ZoneType.Battlefield,
            new ResolutionContext(game.Carol, null, game.Context(game.Carol), []), game.Carol);
        game.Services.Effects.Register(ControlEffects.Gain(source, game.Bob));
        await game.ResolveAsync();

        game.Carol.Zones.Hand.CardsView.Should().Contain(carolTop);
        aliceTop.Zone.Should().Be(ZoneType.Library);
        bobTop.Zone.Should().Be(ZoneType.Library);
        source.Controller.Should().BeSameAs(game.Bob);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Copy, Partition = Partition)]
    public async Task TheTokenCopysEntryUsesItsOwnControllersLibrary()
    {
        using var game = new TestGame();
        var original = (Permanent)game.Place(game.Bob, Breaching);
        var hit = PlaceOnTop(game, game.Alice, "Hill Giant");
        var other = PlaceOnTop(game, game.Bob, "Forest");
        game.Script(game.Alice).QueueYesNo(false);
        Assert.Single(TokenFactory.CreateCopies(original, game.Alice)).IsToken.Should().BeTrue();
        await game.ResolveAsync();

        game.Alice.Zones.Hand.CardsView.Should().Contain(hit);
        other.Zone.Should().Be(ZoneType.Library);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Partition)]
    public async Task TheEntryAbilityStillMovesTheFoundCardWhenTheSourceHasLeft()
    {
        using var game = new TestGame();
        var hit = PlaceOnTop(game, game.Alice, "Hill Giant");
        game.Script(game.Alice).QueueYesNo(false);
        var source = await game.EnterAsync(game.Alice, Breaching);
        game.Leave(source, ZoneType.Graveyard);
        await game.ResolveAsync();

        hit.Zone.Should().Be(ZoneType.Hand);
        source.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Partition)]
    public async Task ARedirectedNonlandDoesNotEndTheExileInstruction()
    {
        using var game = new TestGame();
        var found = PlaceOnTop(game, game.Alice, "Hill Giant");
        var redirected = PlaceOnTop(game, game.Alice, "Grizzly Bears");
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card == redirected && move.ToZone == ZoneType.Exile,
            (move, _) => move with { ToZone = ZoneType.Graveyard }, oneShot: true));
        game.Script(game.Alice).QueueYesNo(false);
        await game.EnterAsync(game.Alice, Breaching);
        await game.ResolveAsync();

        redirected.Zone.Should().Be(ZoneType.Graveyard);
        found.Zone.Should().Be(ZoneType.Hand);
    }

    private static string Cost(int number) => "{" + number.ToString(CultureInfo.InvariantCulture) + "}";

    private static Card Creature(TestGame game, Player player, int value)
    {
        var definition = CardDefinition.Creature($"Fixture value {value}", Cost(value), 4, 4).Build();
        return PlaceOnTop(game, player, (Card)DefinitionBuild.Build(definition, player));
    }

    private static Card PlaceOnTop(TestGame game, Player player, string name) =>
        PlaceOnTop(game, player, (Card)game.Game.CreateCard(player, name));

    private static Card PlaceOnTop(TestGame game, Player player, Card card)
    {
        game.Place(player, card, ZoneType.Library);
        player.Zones.Library.RemoveCard(card);
        player.Zones.Library.InsertCardAt(0, card);
        return card;
    }
}
