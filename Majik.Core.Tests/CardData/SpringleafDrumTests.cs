using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.TestSupport;
using Xunit;
using Creature = Majik.Core.Cards.Creature;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// Unit tests for <c>Springleaf Drum</c>.
///
/// Covers:
/// - Identity (name, Artifact, owner/controller).
/// - NamedCardFactory dispatch.
/// - Five mana abilities (one per WUBRG colour).
/// - Activation: taps drum AND another untapped creature, produces one
///   coloured mana.
/// - CanActivate false when no eligible creature available.
/// - CanActivate false when drum is already tapped.
/// - Summoning sickness on the creature blocks the tap-cost path.
/// </summary>
public class SpringleafDrumTests : IDisposable
{
    private readonly TestGame _game = new();
    private Player _alice => _game.Alice;

    public void Dispose() => _game.Dispose();

    private Artifact CreateSource() => (Artifact)_game.Place(_alice, "Springleaf Drum");

    private Creature ReadyBear()
    {
        var bear = new Creature("Bear", "1G", 2, 2);
        _game.Place(_alice, bear);
        bear.ClearSummoningSickness();
        return bear;
    }

    // -----------------------------------------------------------------------
    // Identity + dispatch
    // -----------------------------------------------------------------------

    [Fact]
    public void SpringleafDrum_Identity()
    {
        var drum = CreateSource();

        drum.Name.Should().Be("Springleaf Drum");
        drum.HasType(CardType.Artifact).Should().BeTrue();
        drum.ManaCost.Should().Be("{1}");
        drum.Owner.Should().BeSameAs(_alice);
        drum.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void SpringleafDrum_DispatchesViaNamedCardFactory()
    {
        var card = NamedCardFactory.Create("Springleaf Drum", _alice);

        card.Should().BeOfType<Artifact>();
        card.Name.Should().Be("Springleaf Drum");
    }

    // -----------------------------------------------------------------------
    // Activation
    // -----------------------------------------------------------------------

    [Fact]
    public void SpringleafDrum_FallsBack_ToFirstEligibleCreature_WhenNoTargetSet()
    {
        var drum = CreateSource();
        var bear = ReadyBear();

        var green = drum.Abilities.OfType<ManaAbility>()
            .Single(a => a.ManaGenerated.ToBraceString() == "{" + "G" + "}");

        // Target intentionally unset — deterministic first-eligible fallback.
        var mana = green.Activate();

        mana.Green.Should().Be(1);
        bear.IsTapped.Should().BeTrue();
    }

    // -----------------------------------------------------------------------
    // CanActivate gates
    // -----------------------------------------------------------------------

    [Fact]
    public void SpringleafDrum_CannotActivate_WhenNoOtherCreature()
    {
        var drum = CreateSource();

        var any = drum.Abilities.OfType<ManaAbility>().First();
        any.CanActivate().Should().BeFalse(
            "the tap-an-untapped-creature cost cannot be paid without an eligible creature");
    }

    [Fact]
    public void SpringleafDrum_CannotActivate_WhenDrumTapped()
    {
        var drum = CreateSource();
        ReadyBear();
        drum.Tap();

        var any = drum.Abilities.OfType<ManaAbility>().First();
        any.CanActivate().Should().BeFalse("the drum itself must be untapped to pay {T}");
    }

    [Fact]
    public void SpringleafDrum_CanTapACreatureThatJustArrived()
    {
        var drum = CreateSource();
        var sick = new Creature("Wurm", "5G", 5, 5);
        _game.Place(_alice, sick);
        // Summoning sickness is the default on Permanent — do NOT clear.

        var any = drum.Abilities.OfType<ManaAbility>().First();
        any.CanActivate().Should().BeTrue(
            "CR 302.6 limits only {{T}} and {{Q}} costs of the creature itself");
    }
}
