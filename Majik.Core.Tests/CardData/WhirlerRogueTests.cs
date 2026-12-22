using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

/// <summary>Whirler Rogue's printed activation and the cost it pays (CR 602.2b, 509.1b, 514.2). Its entry trigger is
/// the triggered family's (<c>SelfTriggerCreatureTokenInAGameTests</c>).</summary>
public class WhirlerRogueTests
{
    // -----------------------------------------------------------------------
    // TapTwoUntappedArtifactsCost behaviour
    // -----------------------------------------------------------------------

    [Fact]
    public void TapTwoArtifactsCost_CannotPay_WithOneArtifact()
    {
        var alice = new Player("Alice", 20);
        var artifact = MakeArtifact("Ornithopter", alice);
        alice.Zones.Battlefield.AddCard(artifact);
        artifact.SetZone(ZoneType.Battlefield);

        var cost = new TapTwoUntappedArtifactsCost(2);
        cost.CanPay(alice).Should().BeFalse(
            "only one untapped artifact — can't pay tap-two");
    }

    [Fact]
    public void TapTwoArtifactsCost_CanPay_WithTwoArtifacts_AndTapsBoth()
    {
        var alice = new Player("Alice", 20);
        var a1 = MakeArtifact("Ornithopter", alice);
        var a2 = MakeArtifact("Memnite", alice);
        foreach (var a in new[] { a1, a2 })
        {
            alice.Zones.Battlefield.AddCard(a);
            a.SetZone(ZoneType.Battlefield);
        }

        var cost = new TapTwoUntappedArtifactsCost(2);
        cost.CanPay(alice).Should().BeTrue();

        cost.Pay(alice);

        a1.IsTapped.Should().BeTrue("paying the cost taps the chosen artifacts");
        a2.IsTapped.Should().BeTrue();
    }

    [Fact]
    public void TapTwoArtifactsCost_TappedArtifactsAreNotEligible()
    {
        var alice = new Player("Alice", 20);
        var a1 = MakeArtifact("Ornithopter", alice);
        var a2 = MakeArtifact("Memnite", alice);
        foreach (var a in new[] { a1, a2 })
        {
            alice.Zones.Battlefield.AddCard(a);
            a.SetZone(ZoneType.Battlefield);
        }
        a2.Tap(); // only one untapped left

        var cost = new TapTwoUntappedArtifactsCost(2);
        cost.CanPay(alice).Should().BeFalse(
            "a tapped artifact is not an eligible untapped artifact");
    }

    // -----------------------------------------------------------------------
    // Unblockable grant on resolution
    // -----------------------------------------------------------------------

    [Fact]
    public async Task WhirlerRogue_Activate_TapsTwoArtifactsAndTheTargetCantBeBlockedThisTurn()
    {
        using var game = new TestGame();
        var card = (Permanent)game.Place(game.Alice, "Whirler Rogue");
        var first = (Permanent)game.Place(game.Alice, "Ornithopter");
        var second = (Permanent)game.Place(game.Alice, "Memnite");
        var bear = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var ability = card.Abilities.OfType<ActivatedAbility>().Single();

        (await game.ActivateAsync(game.Alice, ability, bear)).Should().BeTrue();
        first.IsTapped.Should().BeTrue();
        second.IsTapped.Should().BeTrue();
        await game.ResolveAsync();

        game.Services.Effects.HasRestriction(bear, CombatRestriction.CannotBeBlocked)
            .Should().BeTrue("the ability grants the bear unblockable this turn");
        game.Services.Effects.ExpireEndOfTurn();
        game.Services.Effects.HasRestriction(bear, CombatRestriction.CannotBeBlocked)
            .Should().BeFalse("the grant is only \"this turn\" (CR 514.2)");
    }

    [Fact]
    public async Task WhirlerRogue_Activate_APlayerIsNoTarget()
    {
        using var game = new TestGame();
        var card = (Permanent)game.Place(game.Alice, "Whirler Rogue");
        var first = (Permanent)game.Place(game.Alice, "Ornithopter");
        game.Place(game.Alice, "Memnite");
        var ability = card.Abilities.OfType<ActivatedAbility>().Single();

        (await game.ActivateAsync(game.Alice, ability, game.Bob)).Should().BeFalse("the line targets a creature (CR 115.1)");
        first.IsTapped.Should().BeFalse();
    }

    // -----------------------------------------------------------------------
    // Helpers
    // -----------------------------------------------------------------------

    private static Artifact MakeArtifact(string name, Player owner)
    {
        var a = new Artifact(name, "{0}");
        a.SetOwner(owner);
        a.SetController(owner);
        return a;
    }
}
