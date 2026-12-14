using FluentAssertions;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Xunit;
using Majik.TestSupport;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>
/// Identity of <see cref="BontusLastReckoningFactory"/>'s card. What the spell
/// does is proved in games (NextUntapStepOfAPlayerInAGameTests).
/// </summary>
[Trait("Color", "B")]
public class BontusLastReckoningFactoryTests
{
    private readonly TestGame _game = new();
    private Player _alice => _game.Alice;

    [Fact]
    public void BontusLastReckoning_Identity()
    {
        var card = (Sorcery)_game.Game.CreateCard(_alice, "Bontu's Last Reckoning");

        card.Name.Should().Be("Bontu's Last Reckoning");
        card.HasType(CardType.Sorcery).Should().BeTrue();
        card.ManaCost.Should().Be("{1}{B}{B}");
        CardColors.GetColors(card).Should().Contain(ManaColor.Black);
        card.Owner.Should().BeSameAs(_alice);
        card.Controller.Should().BeSameAs(_alice);
    }
}
