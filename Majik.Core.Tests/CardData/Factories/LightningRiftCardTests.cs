using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>Lightning Rift as printed; its trigger is played in Majik.Core.Api.Tests.</summary>
[Trait("Color", "R")]
public class LightningRiftCardTests
{
    private readonly Player _alice = new TestGame().Alice;

    // -----------------------------------------------------------------------
    // Identity + dispatch
    // -----------------------------------------------------------------------

    [Fact]
    public void LightningRift_Identity_EnchantmentOneRed()
    {
        var rift = (Enchantment)NamedCardFactory.Create("Lightning Rift", _alice);

        rift.Name.Should().Be("Lightning Rift");
        rift.ManaCost.ToString().Should().Be("{1}{R}");
        rift.HasType(CardType.Enchantment).Should().BeTrue();
        rift.Owner.Should().BeSameAs(_alice);
        rift.Controller.Should().BeSameAs(_alice);
    }}
