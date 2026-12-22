using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Xunit;
using Majik.TestSupport;
using Majik.Core.Payments;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>
/// Unit tests for <see cref="BraveTheElementsFactory"/>.
///
/// Card: Brave the Elements — Instant {W} (Magic 2010 / Magic Origins).
///   Oracle text (verified against Scryfall):
///     "Choose a color. White creatures you control gain protection from the
///      chosen color until end of turn."
///
/// Covers:
///   - Identity: name, Instant type, White colour, mana value 1, owner /
///     controller wired — loaded from the embedded JSON def.
///   - NamedCardFactory dispatch returns the Instant shape.
///   - The colour chosen as the spell resolves is covered in real games (ChosenColorProtectionInAGameTests).
/// </summary>
[Trait("Color", "W")]
public class BraveTheElementsFactoryTests
{
    private readonly TestGame _game = new();
    private Player _alice => _game.Alice;
    private Player _bob => _game.Bob;

    // -----------------------------------------------------------------------
    // Identity + dispatch
    // -----------------------------------------------------------------------

    [Fact]
    public void Create_HasInstantShape_White_AtCostW()
    {
        var card = (Instant)_game.Game.CreateCard(_alice, "Brave the Elements");

        card.Name.Should().Be("Brave the Elements");
        card.ManaCost.Should().Be("{W}");
        card.HasType(CardType.Instant).Should().BeTrue();
        CardColors.GetColors(card).Should().Contain(ManaColor.White);
        card.Owner.Should().BeSameAs(_alice);
        card.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void NamedCardFactory_Dispatches_BraveTheElements()
    {
        var card = NamedCardFactory.Create("Brave the Elements", _alice);

        card.Name.Should().Be("Brave the Elements");
        card.HasType(CardType.Instant).Should().BeTrue(
            because: "the [CardName] factory dispatch returns the Instant shape, not a vanilla shell");
    }

    // -----------------------------------------------------------------------
    // SpellDefinition shape
    // -----------------------------------------------------------------------

    // -----------------------------------------------------------------------
    // Helpers
    // -----------------------------------------------------------------------

    private Creature BuildCreature(string name, string manaCost, Player owner)
    {
        var c = new Creature(name, manaCost, 2, 2) { Owner = owner, Controller = owner };
        _game.Place(owner, c);
        return c;
    }
}
