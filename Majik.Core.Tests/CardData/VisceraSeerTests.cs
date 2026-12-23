using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// Unit tests for the generated <see cref="Majik.Core.CardData.Defined.Generated.VisceraSeer"/>.
///
/// Covers:
/// - Card identity (Creature — Vampire Wizard 1/1, mana cost {B}).
/// - Single activated ability with a sacrifice cost.
/// - Activation sacrifices a creature, the Seer itself allowed, and scries.
/// </summary>
public class VisceraSeerTests
{
    private readonly Player _alice = new("Alice", 20);

    [Fact]
    public void VisceraSeer_IsVampireWizardCreature()
    {
        var seer = (Creature)NamedCardFactory.Create("Viscera Seer", _alice);
        seer.HasType(CardType.Creature).Should().BeTrue();
        seer.HasSubtype(CardSubtype.Vampire).Should().BeTrue();
        seer.HasSubtype(CardSubtype.Wizard).Should().BeTrue();
    }

    [Fact]
    public void VisceraSeer_NameAndCostAndPT()
    {
        var seer = (Creature)NamedCardFactory.Create("Viscera Seer", _alice);
        seer.Name.Should().Be("Viscera Seer");
        seer.ManaCost.ToString().Should().Contain("B");
        seer.Power.Should().Be(1);
        seer.Toughness.Should().Be(1);
    }

    [Fact]
    public void VisceraSeer_OwnerAndControllerAreSet()
    {
        var seer = (Creature)NamedCardFactory.Create("Viscera Seer", _alice);
        seer.Owner.Should().BeSameAs(_alice);
        seer.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void VisceraSeer_HasExactlyOneActivatedAbility()
    {
        var seer = (Creature)NamedCardFactory.Create("Viscera Seer", _alice);
        seer.Abilities.OfType<ActivatedAbility>().Should().HaveCount(1);
    }

    [Fact]
    public void VisceraSeer_Ability_HasSacrificeAnotherCreatureCost()
    {
        var seer = (Creature)NamedCardFactory.Create("Viscera Seer", _alice);
        var ability = seer.Abilities.OfType<ActivatedAbility>().Single();
        ability.Costs.OfType<SacrificeFilteredCost>().Should().HaveCount(1);
    }

    [Fact]
    public async Task Activation_SacrificesTheSeerItself_AndStillScries()
    {
        using var game = new TestGame();
        var seer = (Creature)game.Place(game.Alice, "Viscera Seer");
        game.Place(game.Alice, "Plains", ZoneType.Library);
        game.Place(game.Alice, "Island", ZoneType.Library);
        var library = game.Alice.Zones.Library;
        var before = library.GetCards().ToArray();
        game.Script(game.Alice).QueueChoice(_ => [seer]);
        game.Script(game.Alice).QueueScryDecision(new([before[0]], []));

        (await game.ActivateAsync(game.Alice, seer.Abilities.OfType<ActivatedAbility>().Single()))
            .Should().BeTrue("'Sacrifice a creature' includes the Seer itself (#4066)");
        seer.Zone.Should().Be(ZoneType.Graveyard);
        await game.ResolveAsync();

        library.GetCards().Should().Equal(before[1], before[0]);
    }

    [Fact]
    public async Task Activation_SacrificesTheChosenCreature()
    {
        using var game = new TestGame();
        var seer = (Creature)game.Place(game.Alice, "Viscera Seer");
        var fodder = (Creature)game.Place(game.Alice, "Grizzly Bears");
        game.Place(game.Alice, "Plains", ZoneType.Library);
        game.Script(game.Alice).QueueChoice(_ => [fodder]);

        (await game.ActivateAsync(game.Alice, seer.Abilities.OfType<ActivatedAbility>().Single())).Should().BeTrue();
        await game.ResolveAsync();

        fodder.Zone.Should().Be(ZoneType.Graveyard);
        seer.Zone.Should().Be(ZoneType.Battlefield);
    }
}
