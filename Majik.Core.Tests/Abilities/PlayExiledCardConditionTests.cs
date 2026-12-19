using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Tests.Multiplayer;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Abilities;

/// <summary>
/// #5662 step 2 — each condition the hideaway lands' "play the exiled card" ability asks, at its boundary, in a real game: the
/// activation is paid, the condition is asked as the ability resolves, and the card is played (or stays) accordingly. The effect itself
/// (timing, offers, links) is in <see cref="PlayExiledCardTests"/>.
/// </summary>
[Trait("NotAGuard", "Unit tests of the conditions of the play-the-exiled-card effect in real games")]
public sealed class PlayExiledCardConditionTests
{
    private static async Task Burn(TestGame game, string spell, Player target)
    {
        var card = game.Place(game.Alice, spell, ZoneType.Hand);
        game.AddMana(game.Alice, "R");
        (await game.CastAsync(game.Alice, card, target)).Should().BeTrue();
        await game.ResolveAsync();
    }

    private static async Task<bool> Played(TestGame game, string land, string mana)
    {
        var (_, bears, access) = await PlayExiledCardTests.HiddenBy(game, land: land);
        game.AddMana(game.Alice, mana);
        game.Script(game.Alice).QueueYesNo(true);
        (await game.ActivateAsync(game.Alice, access)).Should().BeTrue();
        await game.ResolveAsync();
        if (bears.Zone == ZoneType.Exile) game.Script(game.Alice).YesNoAsked.Should().BeEmpty("a condition that fails asks nothing");
        return bears.Zone == ZoneType.Battlefield;
    }

    // ── Spinerock Knoll: an opponent was dealt 7 or more damage this turn ───────────────

    [Fact]
    [ThreeSeatProof("Spinerock Knoll", 4, OpponentWordings.AnOpponent)]
    public async Task Spinerock_SevenDamageToOneOpponentFromSeveralSources_EvenBeforeTheKnollEntered()
    {
        using var game = new TestGame(alice: PlayExiledCardTests.Library("Grizzly Bears"), carol: new());
        await Burn(game, "Lightning Bolt", game.Carol);
        await Burn(game, "Shock", game.Carol);
        await Burn(game, "Shock", game.Carol);
        game.Bob.LifeTotal.Should().Be(20);
        game.Carol.LifeTotal.Should().Be(13);

        (await Played(game, "Spinerock Knoll", "R")).Should().BeTrue();
    }

    [Fact]
    public async Task Spinerock_FiveDamageIsNotEnough()
    {
        using var game = new TestGame(alice: PlayExiledCardTests.Library("Grizzly Bears"));
        await Burn(game, "Lightning Bolt", game.Bob);
        await Burn(game, "Shock", game.Bob);

        (await Played(game, "Spinerock Knoll", "R")).Should().BeFalse();
    }

    [Fact]
    public async Task Spinerock_DamageSplitBetweenTwoOpponentsDoesNotAddUp()
    {
        using var game = new TestGame(alice: PlayExiledCardTests.Library("Grizzly Bears"), carol: new());
        await Burn(game, "Lightning Bolt", game.Bob);
        await Burn(game, "Lightning Bolt", game.Carol);
        await Burn(game, "Shock", game.Bob);
        await Burn(game, "Shock", game.Carol);

        (await Played(game, "Spinerock Knoll", "R")).Should().BeFalse("5 to each of two opponents is not 7 to one of them");
    }

    [Fact]
    public async Task Spinerock_DamageToACreatureIsNoOpponentsDamage()
    {
        using var game = new TestGame(alice: PlayExiledCardTests.Library("Grizzly Bears"));
        var giant = (Permanent)game.Place(game.Bob, "Hill Giant");
        var bolt = game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand);
        game.AddMana(game.Alice, "R");
        (await game.CastAsync(game.Alice, bolt, giant)).Should().BeTrue();
        await game.ResolveAsync();
        var bolt2 = game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand);
        game.AddMana(game.Alice, "R");
        (await game.CastAsync(game.Alice, bolt2, game.Alice)).Should().BeTrue();
        await game.ResolveAsync();
        var bolt3 = game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand);
        game.AddMana(game.Alice, "R");
        (await game.CastAsync(game.Alice, bolt3, game.Alice)).Should().BeTrue();
        await game.ResolveAsync();

        (await Played(game, "Spinerock Knoll", "R")).Should().BeFalse("damage to a creature and to yourself is no opponent's");
    }

    // ── Howltooth Hollow: each player has no cards in hand ──────────────────────────────

    [Fact]
    [ThreeSeatProof("Howltooth Hollow", 4, OpponentWordings.EachPlayer)]
    public async Task Howltooth_TheThirdSeatMustAlsoHaveAnEmptyHand()
    {
        using var game = new TestGame(alice: PlayExiledCardTests.Library("Grizzly Bears"), carol: new());
        var (land, bears, access) = await PlayExiledCardTests.HiddenBy(game, land: "Howltooth Hollow");
        var forest = game.Place(game.Carol, "Forest", ZoneType.Hand);
        game.AddMana(game.Alice, "B");
        (await game.ActivateAsync(game.Alice, access)).Should().BeTrue();
        await game.ResolveAsync();
        bears.Zone.Should().Be(ZoneType.Exile);
        game.Script(game.Alice).YesNoAsked.Should().BeEmpty();

        game.Services.Zones.MoveCard(forest, ZoneType.Hand, ZoneType.Graveyard);
        land.Untap();
        game.AddMana(game.Alice, "B");
        game.Script(game.Alice).QueueYesNo(true);
        (await game.ActivateAsync(game.Alice, access)).Should().BeTrue();
        await game.ResolveAsync();
        bears.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Howltooth_OneCardInAnyHandIsEnough(bool inYourOwnHand)
    {
        using var game = new TestGame(alice: PlayExiledCardTests.Library("Grizzly Bears"), carol: new());
        game.Place(inYourOwnHand ? game.Alice : game.Carol, "Forest", ZoneType.Hand);
        (await Played(game, "Howltooth Hollow", "B")).Should().BeFalse();
    }

    // ── Shelldock Isle: a library has twenty or fewer cards in it ───────────────────────

    private static string[] Cards(int count) => Enumerable.Repeat("Forest", count).ToArray();

    [Theory]
    [InlineData(25, 20, true, "an opponent's library has 20")]
    [InlineData(25, 21, false, "no library has 20 or fewer")]
    [InlineData(20, 21, true, "your own library has 20 once the card is hidden... not counting it")]
    public async Task Shelldock_AnyLibraryOfTwentyOrFewer(int aliceDeck, int bobDeck, bool played, string why)
    {
        using var game = new TestGame(
            alice: new(Deck: ["Grizzly Bears", .. Cards(aliceDeck)]), bob: new(Deck: Cards(bobDeck)));
        (await Played(game, "Shelldock Isle", "U")).Should().Be(played, why);
    }

    // ── Windbrisk Heights: you attacked with three or more creatures this turn ─────────

    private static Permanent[] Giants(TestGame game, int count) =>
        Enumerable.Range(0, count).Select(_ => (Permanent)game.Place(game.Alice, "Hill Giant")).ToArray();

    [Fact]
    public async Task Windbrisk_ThreeCreaturesDeclaredAsAttackers()
    {
        using var game = new TestGame(alice: PlayExiledCardTests.Library("Grizzly Bears"));
        var giants = Giants(game, 3);
        LiveAttack.Announce(LiveAttack.Declare(game.Alice, game.Bob, giants));
        LiveAttack.End(game.Alice);

        (await Played(game, "Windbrisk Heights", "W")).Should().BeTrue("the condition looks back over the whole turn");
    }

    [Fact]
    public async Task Windbrisk_TwoCreaturesAreNotThree_AndTheOtherPlayersAttackDoesNotCount()
    {
        using var game = new TestGame(alice: PlayExiledCardTests.Library("Grizzly Bears"));
        var giants = Giants(game, 2);
        LiveAttack.Announce(LiveAttack.Declare(game.Alice, game.Bob, giants));
        LiveAttack.End(game.Alice);
        var bobs = Enumerable.Range(0, 3).Select(_ => (Permanent)game.Place(game.Bob, "Hill Giant")).ToArray();
        LiveAttack.Announce(LiveAttack.Declare(game.Bob, game.Alice, bobs));
        LiveAttack.End(game.Alice);

        (await Played(game, "Windbrisk Heights", "W")).Should().BeFalse();
    }

    [Fact]
    public async Task Windbrisk_ACreatureDeclaredInTwoCombatsCountsOnce()
    {
        using var game = new TestGame(alice: PlayExiledCardTests.Library("Grizzly Bears"));
        var giants = Giants(game, 3);
        LiveAttack.Announce(LiveAttack.Declare(game.Alice, game.Bob, giants[0], giants[1]));
        LiveAttack.End(game.Alice);
        LiveAttack.Announce(LiveAttack.Declare(game.Alice, game.Bob, giants[0], giants[1]));
        LiveAttack.End(game.Alice);

        (await Played(game, "Windbrisk Heights", "W")).Should().BeFalse("two different creatures attacked twice");
    }

    [Fact]
    public async Task Windbrisk_CreaturesFromTwoCombatsAddUp()
    {
        using var game = new TestGame(alice: PlayExiledCardTests.Library("Grizzly Bears"));
        var giants = Giants(game, 3);
        LiveAttack.Announce(LiveAttack.Declare(game.Alice, game.Bob, giants[0], giants[1]));
        LiveAttack.End(game.Alice);
        LiveAttack.Announce(LiveAttack.Declare(game.Alice, game.Bob, giants[1], giants[2]));
        LiveAttack.End(game.Alice);

        (await Played(game, "Windbrisk Heights", "W")).Should().BeTrue("three different creatures were declared across the turn");
    }
}
