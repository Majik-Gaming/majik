using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>Seal Away's build contracts.</summary>
[Trait("Color", "W")]
public class SealAwayFactoryTests : IDisposable
{
    private readonly TestGame _game = new();
    private Player _alice => _game.Alice;
    public void Dispose() => _game.Dispose();

    [Fact]
    public void SealAway_Identity_WithFlash()
    {
        var c = (Enchantment)NamedCardFactory.Create("Seal Away", _alice);

        c.Name.Should().Be("Seal Away");
        c.ManaCost.Should().Be("{1}{W}");
        c.HasType(CardType.Enchantment).Should().BeTrue();
        c.Owner.Should().BeSameAs(_alice);
        c.Controller.Should().BeSameAs(_alice);
        c.Abilities.OfType<KeywordAbility>()
            .Should().Contain(k => k.Keyword == "Flash", "Seal Away has Flash (CR 702.8)");
        c.Abilities.OfType<TriggeredAbility>().Should().ContainSingle("the exile duration is created by the one entry ability");
    }
}
