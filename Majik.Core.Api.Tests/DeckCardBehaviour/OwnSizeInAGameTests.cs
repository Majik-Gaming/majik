using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>
/// The rules of a creature's own counted size beyond the count itself: every zone (CR 604.3, 208.2a), the layers after
/// the defining one (CR 613.4), a count that changes while the creature is in combat, a copy (CR 707.2), face down
/// (CR 708.2) and a search that asks a power in the library.
/// </summary>
[Majik.Core.Api.Tests.WholeCards.OwnCardRows("each card's size by zone, layer, combat, copy, face down and library search, which its line game does not reach")]
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed partial class OwnSizeInAGameTests
{
    public static TheoryData<int> Seats => new() { 2, 4 };

    // A library, so that a turn's draw (CR 704.5b) does not end the game.
    private static TestGame Table(int seats)
    {
        static TestSeat Seat() => new(Deck: Enumerable.Repeat("Mountain", 10).ToArray());
        return seats == 2
            ? new TestGame(Seat(), Seat(), playersGame: true)
            : new TestGame(Seat(), Seat(), carol: Seat(), dave: Seat(), playersGame: true);
    }

    private static (int, int) Size(Creature creature) => (creature.GetEffectivePower(), creature.GetEffectiveToughness());

    [Theory]
    [MemberData(nameof(Seats))]
    public void TheSizeIsDefinedInEveryZoneAndForTheOwnerThere(int seats)
    {
        using var game = Table(seats);
        game.Place(game.Alice, "Sol Ring");
        game.Place(game.Bob, "Sol Ring");
        game.Place(game.Bob, "Ornithopter");
        foreach (var zone in new[] { ZoneType.Hand, ZoneType.Library, ZoneType.Graveyard, ZoneType.Exile })
        {
            var card = (Creature)game.Place(game.Alice, "Darksteel Juggernaut", zone);
            // CR 109.5: off the battlefield "you" is the owner, whatever Bob controls.
            Assert.Equal((1, 1), card.CardPowerAndToughness());
        }
    }

    [Theory]
    [MemberData(nameof(Seats))]
    public void SettingAndAddingEffectsApplyAfterTheDefiningAbility(int seats)
    {
        using var game = Table(seats);
        game.Place(game.Alice, "Sol Ring");
        var juggernaut = (Creature)game.Place(game.Alice, "Darksteel Juggernaut");
        Assert.Equal((2, 2), Size(juggernaut));

        // CR 613.4b, 613.4c: setting the base size overrides the count, and counters add to what was set.
        game.Services.Effects.Register(new DefinedStaticEffect(
            ContinuousEffectDef.Of(Selector.Permanents(ObjectFilter.Is(CardType.Creature)),
                new LayerPart.PtSet(PtFormula.Of(1, 1))), Layer.PT_SetBase, juggernaut));
        juggernaut.Counters.Add(Majik.Core.Counters.CounterType.PlusOnePlusOne);

        Assert.Equal((2, 2), Size(juggernaut));
        game.Place(game.Alice, "Sol Ring");
        Assert.Equal((2, 2), Size(juggernaut));
    }

    [Theory]
    [MemberData(nameof(Seats))]
    public void ZeroToughnessFromTheCountDies(int seats)
    {
        using var game = Table(seats);
        var forest = game.Place(game.Alice, "Forest");
        var woods = (Creature)game.Place(game.Alice, "People of the Woods");
        Assert.Equal((1, 1), Size(woods));

        game.Leave((Permanent)forest, ZoneType.Exile);
        Assert.Equal((1, 0), Size(woods));
        game.CheckStateBasedActions();

        Assert.Equal(ZoneType.Graveyard, woods.Zone);
    }

    [Theory]
    [InlineData("Lhurgoyf", 0, 1)]
    [InlineData("Aysen Crusader", 2, 2)]
    [InlineData("An-Havva Constable", 2, 1)]
    [InlineData("Darksteel Juggernaut", 0, 0)]
    public async Task WithNoAbilityTheStarIsZeroBesideThePrintedNumber(string name, int power, int toughness)
    {
        using var game = Table(2);
        var card = (Creature)game.Place(game.Alice, name);
        game.Script(game.Bob).QueueFromPile(card);
        var copy = (Creature)await game.EnterAsync(game.Bob, "Clone");

        game.Place(game.Alice, "Dress Down");

        // CR 208.2a, 707.2: the printed values, the number beside the star among them, on the card and on a copy.
        Assert.Equal((power, toughness), Size(card));
        Assert.Equal((power, toughness), Size(copy));
    }

    [Fact]
    public void TheNextToughnessIsOneMore()
    {
        using var game = Table(2);
        game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        var goyf = (Creature)game.Place(game.Alice, "Lhurgoyf");

        Assert.Equal((1, 2), Size(goyf));
    }

    [Theory]
    [MemberData(nameof(Seats))]
    public async Task ACountedPermanentThatLeavesInCombatShrinksTheDamage(int seats)
    {
        using var game = Table(seats);
        var ring = (Permanent)game.Place(game.Alice, "Sol Ring");
        var juggernaut = (Creature)game.Place(game.Alice, "Darksteel Juggernaut");
        juggernaut.ClearSummoningSickness();
        var life = game.Bob.LifeTotal;
        game.Services.EventBus.Subscribe<BlockersDeclaredEvent>(_ => game.Leave(ring, ZoneType.Exile));
        var fought = await Families.KeywordLines.Fight(game, game.Alice, game.Bob, [juggernaut]);

        Assert.True(fought.Attacked(juggernaut), "it attacked");
        Assert.Equal((1, 1), Size(juggernaut));
        Assert.Equal(1, fought.DealtBy(juggernaut, game.Bob));

        Assert.Equal(life - 1, game.Bob.LifeTotal);
    }

    [Theory]
    [MemberData(nameof(Seats))]
    public async Task ACopyCountsForItsOwnController(int seats)
    {
        using var game = Table(seats);
        game.Place(game.Alice, "Sol Ring");
        var juggernaut = (Creature)game.Place(game.Alice, "Darksteel Juggernaut");
        game.Script(game.Bob).QueueFromPile(juggernaut);

        var copy = (Creature)await game.EnterAsync(game.Bob, "Clone");

        // CR 707.2: the copy has the ability and counts Bob's artifacts, itself among them.
        Assert.Equal((1, 1), Size(copy));
        Assert.Equal((2, 2), Size(juggernaut));
    }

    [Theory]
    [MemberData(nameof(Seats))]
    public void FaceDownItIsATwoTwoAndOnlyFaceUpItCounts(int seats)
    {
        using var game = Table(seats);
        var card = (Creature)game.Place(game.Alice, "Darksteel Juggernaut", ZoneType.Library);

        var manifested = ManifestEffect.Resolve(game.Alice, game.Services.Zones)!;

        // CR 708.2a: face down it has no ability, whatever the card counts.
        game.Place(game.Alice, "Sol Ring");
        Assert.Equal((2, 2), Size((Creature)manifested));
    }

    [Fact]
    public async Task ASearchByPowerSeesTheCountInTheLibrary()
    {
        using var game = Table(2);
        foreach (var _ in Enumerable.Range(0, 3)) game.Place(game.Alice, "Sol Ring");
        var big = game.Place(game.Alice, "Darksteel Juggernaut", ZoneType.Library);
        var small = game.Place(game.Alice, "Grizzly Bears", ZoneType.Library);
        List<ICard> offered = [];
        game.Script(game.Alice).QueueLibraryPick(found =>
        {
            offered = [.. found];
            return null;
        });
        await game.EnterAsync(game.Alice, "Imperial Recruiter");
        await game.ResolveAsync();

        // CR 604.3: three artifacts make it a 3/3 in the library, so "power 2 or less" does not find it.
        Assert.Contains(small, offered);
        Assert.DoesNotContain(big, offered);
    }
}
