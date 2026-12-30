using System.Linq;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Xunit;
using Majik.TestSupport;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>
/// Tests for Aurelia, the Warleader.
///
/// Aurelia, the Warleader — {2}{R}{R}{W}{W} Legendary Creature — Angel 3/4:
///   "Flying, vigilance, haste
///    Whenever Aurelia attacks for the first time each turn, untap all
///    creatures you control. After this phase, there is an additional combat
///    phase."
///
/// Covers the stats and keywords; the attack trigger is played in
/// <c>DrawCycleAttackCardsInAGameTests</c>.
/// </summary>
[Trait("Color", "M")]
public class AureliaTheWarleaderCardTests
{
    private readonly TestGame _game = new();
    private Player _alice => _game.Alice;

    [Fact]
    public void Aurelia_Identity_IsRedWhiteLegendaryAngel_3_4_WithKeywords()
    {
        var card = (Creature)_game.Game.CreateCard(_alice, "Aurelia, the Warleader");

        card.Should().BeOfType<Creature>();
        card.Name.Should().Be("Aurelia, the Warleader");
        card.HasType(CardType.Creature).Should().BeTrue();
        card.HasSupertype(CardSupertype.Legendary).Should().BeTrue();
        card.HasSubtype(CardSubtype.Angel).Should().BeTrue();
        card.BasePower.Should().Be(3);
        card.BaseToughness.Should().Be(4);
        card.ManaCostValue.TotalValue.Should().Be(6, "{2}{R}{R}{W}{W} is mana value 6");

        var colors = CardColors.GetColors(card);
        colors.Should().Contain(ManaColor.Red);
        colors.Should().Contain(ManaColor.White);

        // Flying, vigilance, haste keyword markers (CR 702.9 / 702.21 / 702.10).
        var keywords = card.Abilities.OfType<KeywordAbility>()
            .Select(k => k.Keyword).ToList();
        keywords.Should().Contain("Flying");
        keywords.Should().Contain("Vigilance");
        keywords.Should().Contain("Haste");
    }
}
