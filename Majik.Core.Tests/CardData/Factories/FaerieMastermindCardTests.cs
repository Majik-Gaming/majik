using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>Faerie Mastermind as printed; its lines are played in Majik.Core.Api.Tests.</summary>
public class FaerieMastermindCardTests
{
    private readonly Player _alice = new TestGame().Alice;

    [Fact]
    public void Identity_FaerieRogue_2_1_AtCost1U()
    {
        var fm = (Creature)NamedCardFactory.Create("Faerie Mastermind", _alice);

        fm.Name.Should().Be("Faerie Mastermind");
        fm.ManaCost.Should().Be("{1}{U}");
        fm.HasType(CardType.Creature).Should().BeTrue();
        fm.HasSubtype(CardSubtype.Faerie).Should().BeTrue();
        fm.HasSubtype(CardSubtype.Rogue).Should().BeTrue();
        fm.BasePower.Should().Be(2);
        fm.BaseToughness.Should().Be(1);
        fm.Owner.Should().BeSameAs(_alice);
        fm.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void NamedCardFactory_DispatchesShape()
    {
        var card = NamedCardFactory.Create("Faerie Mastermind", _alice);

        card.Should().BeOfType<Creature>();
        card.Name.Should().Be("Faerie Mastermind");
        card.HasSubtype(CardSubtype.Faerie).Should().BeTrue();
        card.HasSubtype(CardSubtype.Rogue).Should().BeTrue();
    }

    [Fact]
    public void HasFlash_Flying_OneTrigger_OneActivatedAbility()
    {
        var fm = (Creature)NamedCardFactory.Create("Faerie Mastermind", _alice);

        CombatAbilities.HasFlying(fm).Should().BeTrue();
        TimingRules.CanCastAtInstantSpeed(fm).Should().BeTrue();
        fm.Abilities.OfType<TriggeredAbility>().Should().HaveCount(1);

        var activated = fm.Abilities.OfType<ActivatedAbility>().ToList();
        activated.Should().HaveCount(1);
        var manaCost = activated[0].Costs.OfType<ManaCostCost>().Should().ContainSingle()
            .Which.Cost;
        manaCost.Generic.Should().Be(3);
        manaCost.Blue.Should().Be(1);
    }
}
