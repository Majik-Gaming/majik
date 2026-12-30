using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Xunit;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// End-to-end tests for Leyline of the Guildpact — Enchantment
/// {G/W}{G/U}{B/G}{R/G}. Three clauses (CR 103.6a opening-hand action,
/// CR 305.7 / 613.1d "lands are every basic land type", CR 105.2c / 613.1e
/// "each nonland permanent you control is all colors").
/// </summary>
public class LeylineOfTheGuildpactTests
{
    private readonly Player _alice = new("Alice", 20);

    // ---- Shape / identity ----

    [Fact]
    public void Leyline_IsEnchantment_WithFiveColorHybridCost()
    {
        var leyline = NamedCardFactory.Create("Leyline of the Guildpact", _alice);

        leyline.Name.Should().Be("Leyline of the Guildpact");
        leyline.HasType(CardType.Enchantment).Should().BeTrue();
        leyline.ManaCost.Should().Be("{G/W}{G/U}{B/G}{R/G}");

        // CR 202.2 — hybrid pips contribute both colours → all five.
        CardColors.GetColors(leyline).Should().BeEquivalentTo(new[]
        {
            ManaColor.White, ManaColor.Blue, ManaColor.Black,
            ManaColor.Red, ManaColor.Green,
        });
    }

    [Fact]
    public void NamedCardFactory_Dispatches_Leyline()
    {
        var leyline = NamedCardFactory.Create("Leyline of the Guildpact", _alice);

        leyline.Should().BeOfType<Enchantment>();
        leyline.Name.Should().Be("Leyline of the Guildpact");
    }

    // ---- Clause (a): opening-hand action ----

    [Fact]
    public void Leyline_CarriesOpeningHandLeylineAction() =>
        NamedCardFactory.Create("Leyline of the Guildpact", _alice).Abilities.OfType<Majik.Core.Abilities.OpeningHandAbility>()
            .Should().ContainSingle().Which.Action.Effect.Should().BeNull("it may begin the game on the battlefield (CR 103.6a)");

    // ---- Clause (b): lands are every basic land type ----

    // ---- Clause (c): nonland permanents you control are all colors ----

}
