using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

/// <summary>"Assaultron Invader" is an alternate name of Walking Ballista (CR 201.6): building it by either name
/// builds that card, as a deck that lists it already does.</summary>
public class AssaultronInvaderTests
{
    [Fact]
    public void AnAlternateName_BuildsTheCardItNames()
    {
        using var game = new TestGame();

        var card = NamedCardFactory.Create("Assaultron Invader", game.Alice);

        card.Should().BeOfType<Creature>();
        card.Name.Should().Be("Walking Ballista", "the alternate name has no effect on the game (CR 201.6)");
        card.ManaCost.Should().Be("{X}{X}");
        card.Owner.Should().BeSameAs(game.Alice);
        card.Abilities.OfType<ActivatedAbility>().Should().HaveCount(2);
    }
}
