using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Xunit;
using Creature = Majik.Core.Cards.Creature;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>
/// Unit tests for <see cref="GravecrawlerFactory"/> (Dark Ascension, {B}).
///
/// Creature — Zombie 2/1. Oracle text:
///   "Gravecrawler can't block.
///    You may cast Gravecrawler from your graveyard as long as you control
///    a Zombie."
///
/// Covers:
///   - Identity (Zombie 2/1 at {B}).
///   - <see cref="NamedCardFactory"/> dispatch.
///
/// Deferred: the "may cast from graveyard with a Zombie-in-play predicate"
/// clause is not exercised — the primitive doesn't exist yet (see
/// <see cref="GravecrawlerFactory"/> Deferred section).
/// </summary>
[Trait("Color", "B")]
public class GravecrawlerFactoryTests
{
    private readonly Player _alice = new("Alice", 20);

    [Fact]
    public void Gravecrawler_Identity()
    {
        var c = GravecrawlerFactory.Create(_alice);

        c.Name.Should().Be("Gravecrawler");
        c.ManaCost.Should().Be("{B}");
        c.HasType(CardType.Creature).Should().BeTrue();
        c.HasSubtype(CardSubtype.Zombie).Should().BeTrue();
        c.BasePower.Should().Be(2);
        c.BaseToughness.Should().Be(1);
        c.Owner.Should().BeSameAs(_alice);
        c.Controller.Should().BeSameAs(_alice);
    }
}
