using System.Linq;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// Unit tests for <see cref="TezzeretsTouchFactory"/>.
///
/// Tezzeret's Touch (Aether Revolt, {1}{U}{B}) — Enchantment — Aura.
///   "Enchant artifact
///    Enchanted artifact is a creature with base power and toughness 5/5
///    in addition to its other types.
///    When enchanted artifact is put into a graveyard, return that card
///    to its owner's hand."
///
/// Covers:
/// - Card identity (Enchantment + Aura subtype, {1}{U}{B}, owner/controller).
/// - NamedCardFactory dispatch.
/// - Cast-time targeting: only artifacts on the battlefield are legal targets.
/// The 5/5 creature and the return to hand are proved in real games
/// (BuildContextCreatureAurasInAGameTests).
/// </summary>
public class TezzeretsTouchFactoryTests
{
    private readonly Player _alice = new("Alice", 20);

    [Fact]
    public void TezzeretsTouch_Identity()
    {
        var c = TezzeretsTouchFactory.Create(_alice);

        c.Name.Should().Be("Tezzeret's Touch");
        c.Should().BeOfType<Enchantment>();
        c.HasType(CardType.Enchantment).Should().BeTrue();
        c.HasSubtype(CardSubtype.Aura).Should().BeTrue();
        c.IsAura.Should().BeTrue();
        c.ManaCost.Should().Be("{1}{U}{B}");
        c.Owner.Should().BeSameAs(_alice);
        c.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void TezzeretsTouch_DispatchesViaNamedCardFactory()
    {
        var c = NamedCardFactory.Create("Tezzeret's Touch", _alice);

        c.Should().BeOfType<Enchantment>("Tezzeret's Touch is an Enchantment");
        c.Name.Should().Be("Tezzeret's Touch");
        c.ManaCost.Should().Be("{1}{U}{B}");
        c.HasSubtype(CardSubtype.Aura).Should().BeTrue();
    }

    [Fact]
    public void TezzeretsTouch_BuildSpellDefinition_ListsOnlyArtifactsAsTargets()
    {
        var alice = new Player("Alice", 20);

        var rock = new Artifact("Mind Stone", "{2}");
        rock.SetOwner(alice);
        rock.SetController(alice);

        var bear = new Creature("Grizzly Bears", "{1}{G}", 2, 2);
        bear.SetOwner(alice);
        bear.SetController(alice);

        var aura = TezzeretsTouchFactory.Create(alice);

        var def = TezzeretsTouchFactory.BuildSpellDefinition(
            aura, new Permanent[] { rock, bear });

        def.TargetRequests.Should().HaveCount(1);
        var request = def.TargetRequests[0];
        request.MinTargets.Should().Be(1);
        request.MaxTargets.Should().Be(1);
        request.LegalCandidates.Should().Contain(rock,
            "Enchant artifact — artifacts are legal targets (CR 702.5b)");
        request.LegalCandidates.Should().NotContain(bear,
            "Grizzly Bears is a creature, not an artifact");
    }
}
