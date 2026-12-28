using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>Glass Casket's built identity and a departure with no held card.</summary>
[Trait("Color", "W")]
public class GlassCasketFactoryTests : IDisposable
{
    private readonly TestGame _game = new();
    private Player _alice => _game.Alice;
    private Player _bob => _game.Bob;
    public void Dispose() => _game.Dispose();

    [Fact]
    public void GlassCasket_Identity()
    {
        var c = (Artifact)NamedCardFactory.Create("Glass Casket", _alice);

        c.Name.Should().Be("Glass Casket");
        c.ManaCost.Should().Be("{1}{W}");
        c.HasType(CardType.Artifact).Should().BeTrue();
        c.Owner.Should().BeSameAs(_alice);
        c.Controller.Should().BeSameAs(_alice);
        c.Abilities.OfType<TriggeredAbility>().Should().ContainSingle("the exile duration is created by the one entry ability");
    }
    [Fact]
    public void GlassCasket_Ltb_NoOpWhenNothingExiled()
    {
        var casket = (Artifact)NamedCardFactory.Create("Glass Casket", _alice);
        _game.MoveOntoBattlefield(_alice, casket);

        _game.Leave(casket, ZoneType.Graveyard);

        _bob.Zones.Battlefield.GetCards().Should().BeEmpty();
    }
}
