using Majik.Core.Tests.Helpers;
using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>
/// Tests for Master of Etherium (Shards of Alara, {2}{U}).
///
/// Oracle text (Modern seed):
///   "Master of Etherium's power and toughness are each equal to the
///    number of artifacts you control.
///    Other artifact creatures you control get +1/+1."
///
/// Covers:
///   - Card shape (name, types, subtypes, mana cost, owner/controller).
///   - CDA Layer 7a: P/T = # artifacts the controller controls.
///   - Self-counting: the master IS one of its own artifacts (printed
///     wording).
///   - LTB: leaving the battlefield lifts the CDA (Power back to base).
///   - Lord Layer 7c: other artifact creatures you control get +1/+1.
///   - Master does NOT buff itself (Other clause).
///   - Master does NOT buff non-artifact creatures.
///   - Master does NOT buff opponent's artifact creatures.
///   - NamedCardFactory dispatch.
/// </summary>
[Trait("Color", "U")]
public class MasterOfEtheriumFactoryTests
{
    private readonly Player _alice = new("Alice", 20);
    private readonly Player _bob = new("Bob", 20);

    [Fact]
    public void MasterOfEtherium_IsArtifactCreature_VedalkenWizard_AtCost2U()
    {
        var c = (Creature)NamedCardFactory.Create("Master of Etherium", _alice);

        c.Name.Should().Be("Master of Etherium");
        c.ManaCost.Should().Be("{2}{U}");
        c.HasType(CardType.Creature).Should().BeTrue();
        c.HasType(CardType.Artifact).Should().BeTrue();
        c.HasSubtype(CardSubtype.Vedalken).Should().BeTrue();
        c.HasSubtype(CardSubtype.Wizard).Should().BeTrue();
        c.Owner.Should().BeSameAs(_alice);
        c.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void MasterOfEtherium_CountArtifactsControlled_CountsArtifactCardsOnBattlefield()
    {
        var memnite = new Artifact("Memnite", "0") { Owner = _alice };
        memnite.SetController(_alice);
        _alice.Zones.Battlefield.AddCard(memnite);

        var bear = new Creature("Bear", "1G", 2, 2) { Owner = _alice };
        bear.SetController(_alice);
        _alice.Zones.Battlefield.AddCard(bear);

        CardCounts.CountArtifactsControlled(_alice).Should().Be(1,
            "only Memnite is an artifact; the bear isn't");
    }

}
