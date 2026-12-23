using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Game.Offering;
using Majik.Core.Layers;
using Majik.Core.Payments;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>
/// The counts that the objects of one layer generation share (CR 613.4): one for each count and "you", never an old
/// one, and the same number as each object would count for itself.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class SharedCountsInAGameTests
{
    [Theory]
    [InlineData("Keldon Warlord")]   // yours, itself among them
    [InlineData("Mogg Squad")]       // every other: a different set for each, one number less itself
    [InlineData("Pestilence Rats")]
    [InlineData("Drove of Elves")]
    [InlineData("Kavu Scout")]
    [InlineData("Dread Slag")]
    [InlineData("Terravore")]
    public void TenThatCountTheSameCountOnce(string name)
    {
        using var game = Board();
        var ten = Enumerable.Range(0, 10).Select(_ => (Creature)game.Place(game.Alice, name)).ToArray();
        var effects = game.Services.Effects;
        effects.BumpGeneration();
        var before = effects.SharedCountsTaken;

        var sizes = ten.Select(Size).Distinct().ToArray();

        Assert.Single(sizes);
        Assert.Equal(1, effects.SharedCountsTaken - before);
    }

    [Fact]
    public void EachPlayerAndEachCountHasItsOwnNumber()
    {
        using var game = Board();
        var mine = (Creature)game.Place(game.Alice, "Keldon Warlord");
        var theirs = (Creature)game.Place(game.Bob, "Keldon Warlord");
        var others = (Creature)game.Place(game.Alice, "Pestilence Rats");
        var lone = (Creature)game.Place(game.Bob, "Pestilence Rats");
        var squad = (Creature)game.Place(game.Bob, "Mogg Squad");

        // Alice: Grizzly Bears, Llanowar Elves, Warlord, Rats. Bob: Typhoid Rats, Warlord, Rats, Squad.
        Assert.Equal((4, 4), Size(mine));
        Assert.Equal((4, 4), Size(theirs));
        Assert.Equal((2, 3), Size(others));
        Assert.Equal((2, 3), Size(lone));
        Assert.Equal((-4, -4), Size(squad));
    }

    [Fact]
    public void ASharedCountIsNeverOlderThanTheBoard()
    {
        using var game = Board();
        var first = (Creature)game.Place(game.Alice, "Keldon Warlord");
        var second = (Creature)game.Place(game.Alice, "Keldon Warlord");
        var elves = (Creature)game.Place(game.Alice, "Drove of Elves");
        Expect(5, 3);

        var bears = game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Single(c => c.Name == "Grizzly Bears");
        var forest = game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().First(c => c.Name == "Forest");
        // Entered, left (CR 603.6a, 603.6c).
        var added = (Creature)game.Place(game.Alice, "Llanowar Elves", ZoneType.Hand);
        Expect(5, 3);
        game.MoveOntoBattlefield(game.Alice, added);
        Expect(6, 4);
        game.Leave(added, ZoneType.Graveyard);
        Expect(5, 3);
        // A type, a subtype, a color, a controller (CR 613.1b, 613.1d, 613.1e).
        game.Services.Effects.Register(TypeEffects.AddType(forest, CardType.Creature));
        Expect(6, 3);
        game.Services.Effects.Register(TypeEffects.AddSubtype(bears, CardSubtype.Wall));
        Expect(5, 3);
        game.Services.Effects.Register(ColorEffects.BecomesColors(bears, [ManaColor.Blue]));
        Expect(5, 2);
        game.Services.Effects.Register(ControlEffects.Gain(elves, game.Bob));
        Expect(4, 1);

        void Expect(int warlords, int green)
        {
            Assert.Equal((warlords, warlords), Size(first));
            Assert.Equal(Size(first), Size(second));
            Assert.Equal((green, green), Size(elves));
        }
    }

    [Fact]
    public void AnAbilityThatIsLostCountsNothing()
    {
        using var game = Board();
        var warlord = (Creature)game.Place(game.Alice, "Keldon Warlord");
        var rats = (Creature)game.Place(game.Alice, "Pestilence Rats");
        var scout = (Creature)game.Place(game.Alice, "Kavu Scout");
        Assert.Equal((5, 5), Size(warlord));
        Assert.Equal((1, 3), Size(rats));
        Assert.Equal((2, 2), Size(scout));

        foreach (var creature in new[] { warlord, rats, scout }) game.Services.Effects.Register(AbilityEffects.LoseAll(creature));

        // CR 208.2a, 613.1f: with no ability to define it, a star is zero.
        Assert.Equal((0, 0), Size(warlord));
        Assert.Equal((0, 3), Size(rats));
        Assert.Equal((0, 2), Size(scout));
    }

    [Fact]
    public void ABonusFollowsALandWhoseTypeChanges()
    {
        using var game = Board();
        var scout = (Creature)game.Place(game.Alice, "Kavu Scout");
        var giant = (Creature)game.Place(game.Alice, "Wayfaring Giant");
        Assert.Equal((2, 2), Size(scout));
        Assert.Equal((3, 5), Size(giant));

        var swamp = game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Single(c => c.Name == "Swamp");
        // CR 305.7: the Swamp is a Forest instead.
        game.Services.Effects.Register(TypeEffects.SetLandTypes(swamp, Selector.Source, [CardSubtype.Forest]));

        Assert.Equal((1, 2), Size(scout));
        Assert.Equal((2, 4), Size(giant));
    }

    [Fact]
    public async Task ACopyOfACountedBonusCountsForItsOwnController()
    {
        using var game = Board();
        var scout = (Creature)game.Place(game.Alice, "Wayfaring Giant");
        game.Script(game.Bob).QueueFromPile(scout);
        var copy = (Creature)await game.EnterAsync(game.Bob, "Clone");

        // CR 707.2: Bob controls one Island.
        Assert.Equal((2, 4), Size(copy));
        Assert.Equal((3, 5), Size(scout));
    }

    [Theory]
    [InlineData("Knight of the Reliquary", "Forest", ZoneType.Graveyard, false, 3, 3)]
    [InlineData("Outcaster Greenblade", "Desert", ZoneType.Battlefield, false, 2, 3)]
    [InlineData("Kor Spiritdancer", "Pacifism", ZoneType.Battlefield, true, 2, 4)]
    public void ACardWithItsOwnFactoryHasItsBonusOnce(string name, string counted, ZoneType zone, bool attached, int power, int toughness)
    {
        using var game = new TestGame();
        var card = (Creature)game.Place(game.Alice, name, ZoneType.Hand);
        game.MoveOntoBattlefield(game.Alice, card);
        var added = game.Place(game.Alice, counted, zone);
        if (attached) ((Permanent)added).AttachTo(card);

        Assert.Equal((power, toughness), Size(card));
    }

    [Theory]
    [InlineData(4, "{2}{G}{G}")] // three others in hand: power 3
    [InlineData(5, "{G}{G}")]
    public void ASpellBeingCastIsNoCardInHand(int inHand, string price)
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Goreclaw, Terror of Qal Sisma");
        var yeti = (Creature)game.Place(game.Alice, "Sylvan Yeti", ZoneType.Hand);
        for (var i = 1; i < inHand; i++) game.Place(game.Alice, "Forest", ZoneType.Hand);
        game.SetTurn(game.Alice);
        Assert.Equal((inHand, 4), yeti.CardPowerAndToughness());

        // CR 601.2a, 601.2f: the card is on the stack when its price is worked out, though a preview finds it in the hand.
        Assert.Equal(inHand - 1, yeti.PowerAsSpell(game.Alice));
        Assert.Equal(price, CastOptions.Candidates(game.Alice, game.Context(game.Alice))
            .Single(option => ReferenceEquals(option.Card, yeti)).ManaCost.ToBraceString());
    }

    [Theory]
    [InlineData("Snow Villiers", true)]
    [InlineData("Pestilence Rats", false)] // no Rat departs
    [InlineData("Kavu Scout", false)]
    [InlineData("Uril, the Miststalker", false)]
    [InlineData("Sylvan Yeti", true)] // what a payment does to a hand is not worked out, so it counts as a change
    public void APaymentKnowsWhatChangesACountedSize(string name, bool changesWithTheBears)
    {
        using var game = Board();
        var card = (Creature)game.Place(game.Alice, name, ZoneType.Hand);
        game.MoveOntoBattlefield(game.Alice, card);
        var bears = game.Alice.Zones.Battlefield.CardsView.Single(c => c.Name == "Grizzly Bears");
        const PaymentReadInputs tapping = PaymentReadInputs.Tapped | PaymentReadInputs.UnspentMana;
        const CharacteristicSet size = PaymentCharacteristicStability.PowerAndToughness;

        Assert.True(PaymentCharacteristicStability.IsFixed(game.Alice, size, tapping));
        Assert.Equal(!changesWithTheBears, PaymentCharacteristicStability.IsFixed(game.Alice, size, tapping,
            departures: new HashSet<ICard> { bears }));
    }

    private static TestGame Board()
    {
        var game = new TestGame();
        foreach (var name in new[] { "Forest", "Swamp", "Grizzly Bears", "Llanowar Elves" }) game.Place(game.Alice, name);
        foreach (var name in new[] { "Island", "Typhoid Rats" }) game.Place(game.Bob, name);
        game.Place(game.Alice, "Forest", ZoneType.Hand);
        game.Place(game.Bob, "Forest", ZoneType.Graveyard);
        return game;
    }

    private static (int Power, int Toughness) Size(Creature creature) =>
        (creature.GetEffectivePower(), creature.GetEffectiveToughness());
}
