using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Abilities;

/// <summary>
/// #5662 step 2 — what is played, by whom and from which object's link: an exiled land (CR 305.2b, 305.3), a modal double-faced card,
/// a change of control, a source that has left (CR 608.2h), a source that came back as a new object (CR 400.7) and two hideaway
/// permanents (CR 607.2a). Mosswort Bridge, ten power, in real games.
/// </summary>
[Trait("NotAGuard", "Unit tests of the play-the-exiled-card effect in real games")]
public sealed class PlayExiledCardPlayTests
{
    private static async Task<(Permanent Bridge, Card Hidden, Majik.Core.Abilities.ActivatedAbility Access)> Ready(TestGame game)
    {
        var result = await PlayExiledCardTests.HiddenBy(game);
        PlayExiledCardTests.Giants(game, game.Alice, 4);
        game.AddMana(game.Alice, "G");
        return result;
    }

    // ── a land ──────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task AnExiledLandIsPlayedOnYourTurn_AndUsesTheLandPlay()
    {
        using var game = new TestGame(alice: PlayExiledCardTests.Library("Mountain"));
        var (_, land, access) = await Ready(game);
        game.Script(game.Alice).QueueYesNo(true);

        (await game.ActivateAsync(game.Alice, access)).Should().BeTrue();
        await game.ResolveAsync();

        land.Zone.Should().Be(ZoneType.Battlefield);
        land.Controller.Should().Be(game.Alice);
        game.Services.LandDrops.DropsUsedThisTurn(game.Alice).Should().Be(1, "playing a land is the turn's land play (CR 305.2)");
        game.Script(game.Alice).YesNoAsked.Should().ContainSingle().Which.Should().Contain("Mountain");
    }

    [Fact]
    public async Task AnExiledLandIsPlayedInAnyStepOfYourTurn_WithOtherThingsOnTheStack()
    {
        using var game = new TestGame(alice: PlayExiledCardTests.Library("Mountain"));
        var (_, land, access) = await Ready(game);
        game.SetTurn(game.Alice, StepStateType.Upkeep);
        game.PushSpell(game.Bob, game.Place(game.Bob, "Grizzly Bears", ZoneType.Hand));
        game.Script(game.Alice).QueueYesNo(true);

        (await game.ActivateAsync(game.Alice, access)).Should().BeTrue();
        await game.ResolveAsync();

        land.Zone.Should().Be(ZoneType.Battlefield, "only the turn and the land play limit it (CR 305.2b, 305.3), not the step or the stack");
    }

    [Fact]
    public async Task WithNoLandPlayLeftTheLandStaysExiled_AndNothingIsAsked_CR305_2b()
    {
        using var game = new TestGame(alice: PlayExiledCardTests.Library("Mountain"));
        var (bridge, land, access) = await Ready(game);
        game.Services.LandDrops.RecordLandPlayed(game.Alice);
        game.Script(game.Alice).QueueYesNo(true);

        (await game.ActivateAsync(game.Alice, access)).Should().BeTrue();
        await game.ResolveAsync();

        land.Zone.Should().Be(ZoneType.Exile);
        land.IsExiledFaceDown.Should().BeTrue();
        bridge.ExiledBy(bridge.Ref).Should().ContainSingle().Which.Should().BeSameAs(land);
        game.Script(game.Alice).YesNoAsked.Should().BeEmpty("a part of the effect that is ignored is not offered");
        game.Services.LandDrops.DropsUsedThisTurn(game.Alice).Should().Be(1);
    }

    [Fact]
    public async Task OnAnOpponentsTurnTheLandStaysExiled_CR305_3()
    {
        using var game = new TestGame(alice: PlayExiledCardTests.Library("Mountain"));
        var (_, land, access) = await Ready(game);
        game.SetTurn(game.Bob);
        game.Script(game.Alice).QueueYesNo(true);

        (await game.ActivateAsync(game.Alice, access)).Should().BeTrue();
        await game.ResolveAsync();

        land.Zone.Should().Be(ZoneType.Exile);
        game.Script(game.Alice).YesNoAsked.Should().BeEmpty();
        game.Services.LandDrops.DropsUsedThisTurn(game.Alice).Should().Be(0);
    }

    [Theory]
    [InlineData(0, "Blackbloom Rogue", CardType.Creature)]
    [InlineData(1, "Blackbloom Bog", CardType.Land)]
    public async Task AModalDoubleFacedCardMayBePlayedAsItsLandOrCast(int way, string face, CardType type)
    {
        using var game = new TestGame(alice: PlayExiledCardTests.Library("Blackbloom Rogue // Blackbloom Bog"));
        var (_, _, access) = await Ready(game);
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueMode(way);

        (await game.ActivateAsync(game.Alice, access)).Should().BeTrue();
        await game.ResolveAsync();

        var played = game.Alice.Zones.Battlefield.GetCards().Should().ContainSingle(c => c.Name == face).Subject;
        CurrentTypes.HasType(played, type).Should().BeTrue();
        game.Alice.Zones.Exile.GetCards().Should().BeEmpty();
        game.Services.LandDrops.DropsUsedThisTurn(game.Alice).Should().Be(way);
        game.Script(game.Alice).YesNoAsked.Should().ContainSingle().Which.Should().Contain("Blackbloom Rogue");
    }

    [Fact]
    public async Task AModalDoubleFacedCardWithNoLandPlayLeftIsCast()
    {
        using var game = new TestGame(alice: PlayExiledCardTests.Library("Blackbloom Rogue // Blackbloom Bog"));
        var (_, card, access) = await Ready(game);
        game.Services.LandDrops.RecordLandPlayed(game.Alice);
        game.Script(game.Alice).QueueYesNo(true);

        (await game.ActivateAsync(game.Alice, access)).Should().BeTrue();
        await game.ResolveAsync();

        card.Zone.Should().Be(ZoneType.Battlefield, "the land face is refused and the front is cast");
        CurrentTypes.HasType(card, CardType.Land).Should().BeFalse();
    }

    // ── who and which ───────────────────────────────────────────────────────────────────

    [Fact]
    public async Task ANewControllerIsYou_HisCreaturesCount_AndHePlaysTheCardUnderHisControl()
    {
        using var game = new TestGame(alice: PlayExiledCardTests.Library("Grizzly Bears"));
        var (bridge, bears, access) = await PlayExiledCardTests.HiddenBy(game);
        PlayExiledCardTests.Giants(game, game.Alice, 4); // Alice's power is not Bob's
        bridge.ChangeController(game.Bob);
        game.AddMana(game.Bob, "G");
        game.Script(game.Bob).QueueYesNo(true);

        (await game.ActivateAsync(game.Bob, access)).Should().BeTrue();
        await game.ResolveAsync();
        bears.Zone.Should().Be(ZoneType.Exile, "Bob controls no creature: 'you' is the ability's controller");

        PlayExiledCardTests.Giants(game, game.Bob, 4);
        bridge.Untap();
        game.AddMana(game.Bob, "G");
        (await game.ActivateAsync(game.Bob, access)).Should().BeTrue();
        await game.ResolveAsync();

        bears.Zone.Should().Be(ZoneType.Battlefield);
        bears.Controller.Should().Be(game.Bob);
        game.Script(game.Bob).YesNoAsked.Should().ContainSingle().Which.Should().Contain("Grizzly Bears", "Bob controls the Bridge: he may look");
    }

    [Fact]
    public async Task ASourceThatHasLeftBeforeTheAbilityResolvesStillPlaysItsCard_CR608_2h()
    {
        using var game = new TestGame(alice: PlayExiledCardTests.Library("Grizzly Bears"));
        var (bridge, bears, access) = await Ready(game);
        game.Script(game.Alice).QueueYesNo(true);
        (await game.ActivateAsync(game.Alice, access)).Should().BeTrue();

        game.Services.Zones.MoveCard(bridge, ZoneType.Battlefield, ZoneType.Graveyard);
        await game.ResolveAsync();

        bears.Zone.Should().Be(ZoneType.Battlefield, "the ability uses the last known information of its source and the link it had");
    }

    [Fact]
    public async Task ABridgeThatCameBackIsANewObject_ItPlaysTheCardItHidAfterwardsAndNeverTheOldOne_CR400_7()
    {
        using var game = new TestGame(alice: PlayExiledCardTests.Library("Grizzly Bears"));
        var (bridge, bears, _) = await PlayExiledCardTests.HiddenBy(game);
        var second = (Card)game.Alice.Zones.Library.GetCards().First();
        game.Script(game.Alice).QueueFromRevealed((revealed, _) => revealed[0]);
        game.Services.Zones.MoveCard(bridge, ZoneType.Battlefield, ZoneType.Exile);
        game.Services.Zones.MoveCard(bridge, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
        await game.ResolveAsync();
        bridge.Untap();
        PlayExiledCardTests.Giants(game, game.Alice, 4);
        game.AddMana(game.Alice, "G");
        game.Script(game.Alice).QueueYesNo(true);

        (await game.ActivateAsync(game.Alice, bridge.Abilities.OfType<Majik.Core.Abilities.ActivatedAbility>()
            .Single(a => a is not Majik.Core.Abilities.IManaAbility))).Should().BeTrue();
        await game.ResolveAsync();

        second.Zone.Should().Be(ZoneType.Battlefield, "the card this object hid");
        bears.Zone.Should().Be(ZoneType.Exile, "the old object's card is not this one's");
        bears.IsExiledFaceDown.Should().BeTrue();
    }

    [Fact]
    public async Task EachOfTwoBridgesPlaysOnlyItsOwnCard()
    {
        using var game = new TestGame(alice: PlayExiledCardTests.Library("Grizzly Bears"));
        var (_, bears, firstAccess) = await PlayExiledCardTests.HiddenBy(game);
        var (_, otherCard, _) = await PlayExiledCardTests.HiddenBy(game);
        PlayExiledCardTests.Giants(game, game.Alice, 4);
        game.AddMana(game.Alice, "G");
        game.Script(game.Alice).QueueYesNo(true);

        (await game.ActivateAsync(game.Alice, firstAccess)).Should().BeTrue();
        await game.ResolveAsync();

        bears.Zone.Should().Be(ZoneType.Battlefield);
        otherCard.Zone.Should().Be(ZoneType.Exile, "it is the other Bridge's card");
        otherCard.IsExiledFaceDown.Should().BeTrue();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OneBridgeWithTwoLinkedCardsOffersEach_CR607_3(bool playFirst)
    {
        using var game = new TestGame(alice: PlayExiledCardTests.Library("Grizzly Bears"));
        var (bridge, bears, access) = await Ready(game);
        var second = game.Place(game.Alice, "Runeclaw Bear", ZoneType.Library);
        // Arrange the second link that a copied Hideaway trigger would leave.
        game.Services.Zones.ExileFaceDown(second, ZoneType.Library, [game.Alice]);
        bridge.RecordExiledBy(bridge.Ref, second, looksFollowControl: true);
        game.Script(game.Alice).QueueYesNo(playFirst);
        game.Script(game.Alice).QueueYesNo(true);

        (await game.ActivateAsync(game.Alice, access)).Should().BeTrue();
        await game.ResolveAsync();

        bears.Zone.Should().Be(playFirst ? ZoneType.Battlefield : ZoneType.Exile);
        second.Zone.Should().Be(ZoneType.Battlefield);
        game.Script(game.Alice).YesNoAsked.Should().HaveCount(2);
    }
}
