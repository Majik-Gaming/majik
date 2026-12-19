using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Abilities;

/// <summary>
/// CR 608.2g, 608.2c, 305.2b, 305.3, 607.2a, 702.75a, #5662 step 2 — "{cost}, {T}: You may play the exiled card without paying its mana
/// cost if &lt;condition&gt;", played on Mosswort Bridge (total power 10), the hideaway land the other conditions are tested through in
/// <c>PlayExiledCardConditionTests</c>: the cost is paid whether or not the condition holds, the condition is asked as the ability
/// resolves, the card is the one this very object exiled, a spell is cast for free through the game's cast path, and a land is played only
/// on its controller's own turn with a land play left.
/// </summary>
[Trait("NotAGuard", "Unit tests of the play-the-exiled-card effect in real games")]
public sealed class PlayExiledCardTests
{
    private const string Bridge = "Mosswort Bridge";

    /// <summary>A library whose top card is <paramref name="hidden"/>, then lands.</summary>
    internal static TestSeat Library(string hidden) => new(Deck: [hidden, "Forest", "Forest", "Forest", "Forest", "Forest", "Forest"]);

    internal static ActivatedAbility Access(Permanent land) =>
        land.Abilities.OfType<ActivatedAbility>().Where(a => a is not IManaAbility).Should().ContainSingle().Subject;

    /// <summary>The top card of <paramref name="player"/>'s library is hidden by a new <paramref name="land"/> of theirs, which is then
    /// untapped, with {G} in their pool.</summary>
    internal static async Task<(Permanent Land, Card Hidden, ActivatedAbility Access)> HiddenBy(
        TestGame game, Player? player = null, string land = Bridge)
    {
        player ??= game.Alice;
        var top = (Card)player.Zones.Library.GetCards().First();
        game.Script(player).QueueFromRevealed(top);
        var permanent = (Permanent)game.Enter(player, land);
        await game.ResolveAsync();
        permanent.Untap();
        return (permanent, top, Access(permanent));
    }

    internal static void Giants(TestGame game, Player player, int count)
    {
        for (var i = 0; i < count; i++) game.Place(player, "Hill Giant");
    }

    private static int PowerOf(Player player) =>
        player.Zones.Battlefield.GetCards().OfType<Permanent>().Where(p => p.IsEffectivelyCreature()).Sum(p => p.GetEffectivePower());

    [Fact]
    public async Task WithTenPowerTheExiledCreatureIsCastForFree()
    {
        using var game = new TestGame(alice: Library("Grizzly Bears"));
        var (bridge, bears, access) = await HiddenBy(game);
        Giants(game, game.Alice, 4);
        game.AddMana(game.Alice, "G");
        game.Script(game.Alice).QueueYesNo(true);

        (await game.ActivateAsync(game.Alice, access)).Should().BeTrue();
        bridge.IsTapped.Should().BeTrue("the {T} is paid as it is activated (CR 602.2b)");
        game.Alice.ManaPool.Counts.Total.Should().Be(0, "the {G} of the ability is its cost");
        await game.ResolveAsync();

        bears.Zone.Should().Be(ZoneType.Battlefield, "cast without paying {1}{G}: nothing was left to pay it with (CR 118.9)");
        bears.IsExiledFaceDown.Should().BeFalse();
        bears.Controller.Should().Be(game.Alice);
        game.Script(game.Alice).YesNoAsked.Should().ContainSingle().Which.Should().Contain("Grizzly Bears");
        bridge.ExiledBy(bridge.Ref).Should().BeEmpty("it is no longer exiled");
    }

    [Fact]
    public async Task WithNinePowerNothingHappens_TheCostIsPaid_TheCardStaysHiddenAndLinkedAndNothingIsAsked()
    {
        using var game = new TestGame(alice: Library("Grizzly Bears"));
        var (bridge, bears, access) = await HiddenBy(game);
        Giants(game, game.Alice, 3);
        game.AddMana(game.Alice, "G");
        PowerOf(game.Alice).Should().Be(9);

        (await game.ActivateAsync(game.Alice, access)).Should().BeTrue("the condition is not asked while it is activated (CR 602.2)");
        bridge.IsTapped.Should().BeTrue();
        game.Alice.ManaPool.Counts.Total.Should().Be(0);
        await game.ResolveAsync();

        bears.Zone.Should().Be(ZoneType.Exile);
        bears.IsExiledFaceDown.Should().BeTrue();
        bridge.ExiledBy(bridge.Ref).Should().ContainSingle().Which.Should().BeSameAs(bears);
        game.Script(game.Alice).YesNoAsked.Should().BeEmpty();
    }

    [Fact]
    public async Task TheConditionIsAskedAsTheAbilityResolves_CR608_2c()
    {
        // True when it is activated, false as it resolves: nothing.
        using (var game = new TestGame(alice: Library("Grizzly Bears")))
        {
            var (_, bears, access) = await HiddenBy(game);
            Giants(game, game.Alice, 4);
            game.AddMana(game.Alice, "G");
            (await game.ActivateAsync(game.Alice, access)).Should().BeTrue();
            game.Services.Zones.MoveCard(game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().First(p => p.Name == "Hill Giant"), ZoneType.Battlefield, ZoneType.Graveyard);
            await game.ResolveAsync();
            bears.Zone.Should().Be(ZoneType.Exile);
            game.Script(game.Alice).YesNoAsked.Should().BeEmpty();
        }

        // False when it is activated, true as it resolves: the card is played.
        using (var game = new TestGame(alice: Library("Grizzly Bears")))
        {
            var (_, bears, access) = await HiddenBy(game);
            Giants(game, game.Alice, 3);
            game.AddMana(game.Alice, "G");
            (await game.ActivateAsync(game.Alice, access)).Should().BeTrue();
            Giants(game, game.Alice, 1);
            game.Script(game.Alice).QueueYesNo(true);
            await game.ResolveAsync();
            bears.Zone.Should().Be(ZoneType.Battlefield);
        }
    }

    [Fact]
    public async Task ADeclinedOfferLeavesTheCardExiledAndLinked_AndALaterActivationMayPlayIt()
    {
        using var game = new TestGame(alice: Library("Grizzly Bears"));
        var (bridge, bears, access) = await HiddenBy(game);
        Giants(game, game.Alice, 4);
        game.AddMana(game.Alice, "G");
        game.Script(game.Alice).QueueYesNo(false);
        (await game.ActivateAsync(game.Alice, access)).Should().BeTrue();
        await game.ResolveAsync();

        bears.Zone.Should().Be(ZoneType.Exile);
        bears.IsExiledFaceDown.Should().BeTrue("declining shows nothing to anyone");
        bridge.ExiledBy(bridge.Ref).Should().ContainSingle().Which.Should().BeSameAs(bears);

        bridge.Untap();
        game.AddMana(game.Alice, "G");
        game.Script(game.Alice).QueueYesNo(true);
        (await game.ActivateAsync(game.Alice, access)).Should().BeTrue();
        await game.ResolveAsync();
        bears.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    public async Task AnInstantIsCastForFreeWithItsTargetAndAnOpponentsTurnDoesNotMatter_CR608_2g()
    {
        using var game = new TestGame(alice: Library("Giant Growth"));
        var (_, growth, access) = await HiddenBy(game);
        var giants = Enumerable.Range(0, 4).Select(_ => (Permanent)game.Place(game.Alice, "Hill Giant")).ToList();
        game.AddMana(game.Alice, "G");
        game.SetTurn(game.Bob);
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueTargets([giants[0]]);

        (await game.ActivateAsync(game.Alice, access)).Should().BeTrue();
        await game.ResolveAsync();

        growth.Zone.Should().Be(ZoneType.Graveyard, "it was cast and resolved");
        giants.Select(g => g.GetEffectivePower()).Should().Contain(6, "+3/+3 went to one of them");
    }

    [Fact]
    public async Task ASorceryIsCastOnAnOpponentsTurnToo_ItsTimingDoesNotApply()
    {
        using var game = new TestGame(alice: Library("Divination"));
        var (_, divination, access) = await HiddenBy(game);
        Giants(game, game.Alice, 4);
        game.AddMana(game.Alice, "G");
        game.SetTurn(game.Bob);
        game.Script(game.Alice).QueueYesNo(true);
        var handBefore = game.Alice.Zones.Hand.Count;

        (await game.ActivateAsync(game.Alice, access)).Should().BeTrue();
        await game.ResolveAsync();

        divination.Zone.Should().Be(ZoneType.Graveyard);
        game.Alice.Zones.Hand.Count.Should().Be(handBefore + 2, "it drew two cards");
    }

    [Fact]
    public async Task ASpellWithNoLegalTargetIsNotOfferedAndStaysExiled()
    {
        using var game = new TestGame(alice: Library("Condemn"));
        var (bridge, condemn, access) = await HiddenBy(game);
        Giants(game, game.Alice, 4);
        game.AddMana(game.Alice, "G");
        // Condemn needs an attacking creature; none is attacking, so the dry run finds no way to cast it.
        (await game.ActivateAsync(game.Alice, access)).Should().BeTrue();
        await game.ResolveAsync();

        condemn.Zone.Should().Be(ZoneType.Exile);
        bridge.ExiledBy(bridge.Ref).Should().ContainSingle();
        game.Script(game.Alice).YesNoAsked.Should().BeEmpty();
    }

    [Fact]
    public async Task AnAuraIsCastForFreeWithItsChosenTarget()
    {
        using var game = new TestGame(alice: Library("Rancor"));
        var (_, aura, access) = await HiddenBy(game);
        Giants(game, game.Alice, 4);
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.AddMana(game.Alice, "G");
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueTargets([target]);

        (await game.ActivateAsync(game.Alice, access)).Should().BeTrue();
        await game.ResolveAsync();

        aura.Zone.Should().Be(ZoneType.Battlefield);
        target.GetEffectivePower().Should().Be(4);
    }

    [Fact]
    public async Task AnXSpellCastForFreeHasZeroX()
    {
        using var game = new TestGame(alice: Library("Walking Ballista"));
        var (_, ballista, access) = await HiddenBy(game);
        Giants(game, game.Alice, 4);
        game.AddMana(game.Alice, "{G}{6}");
        game.Script(game.Alice).QueueYesNo(true);

        (await game.ActivateAsync(game.Alice, access)).Should().BeTrue();
        await game.ResolveAsync();

        ballista.Zone.Should().Be(ZoneType.Graveyard, "it enters as a 0/0 (CR 107.3b, 704.5f)");
        game.Alice.ManaPool.Counts.Total.Should().Be(6);
    }

    [Fact]
    public async Task AFreeCastStillPaysItsMandatoryAdditionalCost()
    {
        using var game = new TestGame(alice: Library("Village Rites"));
        var (_, rites, access) = await HiddenBy(game);
        Giants(game, game.Alice, 4);
        game.AddMana(game.Alice, "G");
        game.Script(game.Alice).QueueYesNo(true);

        (await game.ActivateAsync(game.Alice, access)).Should().BeTrue();
        await game.ResolveAsync();

        rites.Zone.Should().Be(ZoneType.Graveyard);
        game.Alice.Zones.Graveyard.GetCards().Should().ContainSingle(c => c.Name == "Hill Giant");
        game.Alice.Zones.Hand.Count.Should().Be(2);
    }
}
