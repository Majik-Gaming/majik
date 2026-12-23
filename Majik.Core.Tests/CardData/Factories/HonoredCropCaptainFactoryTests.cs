using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Xunit;
using Majik.TestSupport;
using Majik.Core.CardData;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>
/// Tests for <see cref="HonoredCropCaptainFactory"/>.
///
/// Honored Crop-Captain — {R}{W} Creature — Human Warrior, 3/2:
///   "Whenever this creature attacks, other attacking creatures get +1/+0
///    until end of turn."
///
/// Covers:
/// - Identity: {R}{W} 3/2 red-white Human Warrior, mana value 2, dispatch.
/// - Attack trigger: on attack, each OTHER attacking creature gets +1/+0 EOT;
///   Honored Crop-Captain itself is not pumped.
/// - The card has NO "Battle cry" keyword marker (the printed text is written
///   out, not the keyword).
/// </summary>
[Trait("Color", "RW")]
public class HonoredCropCaptainFactoryTests
{
    // -----------------------------------------------------------------------
    // Identity
    // -----------------------------------------------------------------------

    [Fact]
    public void HonoredCropCaptain_IsRedWhiteHumanWarrior_3_2_ManaValue2()
    {
        var alice = new Player("Alice", 20);
        var card = (Creature)NamedCardFactory.Create("Honored Crop-Captain", alice);

        card.Should().BeOfType<Creature>();
        card.HasType(CardType.Creature).Should().BeTrue();
        card.Name.Should().Be("Honored Crop-Captain");
        card.BasePower.Should().Be(3);
        card.BaseToughness.Should().Be(2);
        card.ManaCostValue.TotalValue.Should().Be(2, "{R}{W} is mana value 2");
        card.HasSubtype(CardSubtype.Human).Should().BeTrue();
        card.HasSubtype(CardSubtype.Warrior).Should().BeTrue();
        var colors = CardColors.GetColors(card);
        colors.Should().Contain(ManaColor.Red);
        colors.Should().Contain(ManaColor.White);
        card.Owner.Should().BeSameAs(alice);
        card.Controller.Should().BeSameAs(alice);
    }

    [Fact]
    public void HonoredCropCaptain_HasNoBattleCryKeywordMarker()
    {
        var alice = new Player("Alice", 20);
        var card = (Creature)NamedCardFactory.Create("Honored Crop-Captain", alice);

        // The printed text is written out, not the "Battle cry" keyword.
        card.Abilities.OfType<KeywordAbility>()
            .Any(k => string.Equals(k.Keyword, "Battle cry", StringComparison.OrdinalIgnoreCase))
            .Should().BeFalse("Honored Crop-Captain spells the ability out — it is not the Battle cry keyword");
    }

    // -----------------------------------------------------------------------
    // Attack trigger: each OTHER attacking creature gets +1/+0 EOT.
    // -----------------------------------------------------------------------

    [Fact]
    public async Task OnAttack_PumpsEachOtherAttackingCreature_NotItself()
    {
        using var game = new TestGame();
        var captain = (Creature)game.Place(game.Alice, "Honored Crop-Captain");
        var ally = (Creature)game.Place(game.Alice, "Grizzly Bears");
        var idle = (Creature)game.Place(game.Alice, "Grizzly Bears");
        LiveAttack.Declare(game.Alice, game.Bob, captain, ally);
        game.Services.EventBus.Publish(new CreatureAttacksEvent(captain, game.Bob));
        await game.ResolveAsync();

        ally.GetPower().Should().Be(3, "other attacking creatures get +1/+0");
        ally.GetToughness().Should().Be(2);
        captain.GetPower().Should().Be(3, "the source is excluded");
        captain.GetToughness().Should().Be(2);
        idle.GetPower().Should().Be(2, "it did not attack");
    }
}
