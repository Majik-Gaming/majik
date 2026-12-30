using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Players;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Tests.CardData;

/// <summary>Tasigur identity, Delve, activation cost and detached name lookup.</summary>
public class TasigurTheGoldenFangTests
{
    private readonly Player _alice = new("Alice", 20);

    // -----------------------------------------------------------------------
    // Card identity / types
    // -----------------------------------------------------------------------

    [Fact]
    public void Tasigur_IsLegendaryCreature_HumanShaman_FourFive()
    {
        var t = (Creature)NamedCardFactory.Create("Tasigur, the Golden Fang", _alice);

        t.Name.Should().Be("Tasigur, the Golden Fang");
        t.ManaCost.Should().Be("{5}{B}");
        t.HasType(CardType.Creature).Should().BeTrue();
        t.HasSupertype(CardSupertype.Legendary).Should().BeTrue();
        t.HasSubtype(CardSubtype.Human).Should().BeTrue();
        t.HasSubtype(CardSubtype.Shaman).Should().BeTrue();
        t.BasePower.Should().Be(4);
        t.BaseToughness.Should().Be(5);
        t.Owner.Should().BeSameAs(_alice);
        t.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void Tasigur_HasDelveKeywordMarker()
    {
        var t = (Creature)NamedCardFactory.Create("Tasigur, the Golden Fang", _alice);

        t.Abilities.OfType<KeywordAbility>()
            .Select(k => k.Keyword)
            .Should().Contain("Delve");
    }

    [Fact]
    public void Tasigur_HasOneActivatedAbility_With_2GUGU_ManaCost()
    {
        var t = (Creature)NamedCardFactory.Create("Tasigur, the Golden Fang", _alice);

        var activated = t.Abilities.OfType<ActivatedAbility>().ToList();
        activated.Should().HaveCount(1);

        // #3686 — the single cost is a ManaCostCost: {2}{G/U}{G/U} (CR 107.4e
        // hybrid), with no timing restriction.
        activated[0].Costs.Should().HaveCount(1);
        var mana = activated[0].Costs.OfType<ManaCostCost>().Single();
        mana.Cost.Generic.Should().Be(2);
        mana.Cost.Black.Should().Be(0);
        mana.Cost.TotalValue.Should().Be(4);
        activated[0].IsSorcerySpeed.Should().BeFalse();
    }

    // -----------------------------------------------------------------------
    // NamedCardFactory dispatch
    // -----------------------------------------------------------------------

    [Fact]
    public void NamedCardFactory_Dispatches_Tasigur()
    {
        var card = NamedCardFactory.Create("Tasigur, the Golden Fang", _alice);

        card.Should().BeOfType<Creature>();
        card.Name.Should().Be("Tasigur, the Golden Fang");
        card.HasType(CardType.Creature).Should().BeTrue();
        card.HasSupertype(CardSupertype.Legendary).Should().BeTrue();
        card.ManaCost.Should().Be("{5}{B}");
        card.Owner.Should().BeSameAs(_alice);
        card.Abilities.OfType<KeywordAbility>()
            .Select(k => k.Keyword).Should().Contain("Delve");
        card.Abilities.OfType<ActivatedAbility>().Should().HaveCount(1);
    }

    // -----------------------------------------------------------------------
    // Activated ability resolve: opponent picks → return to hand.
    // -----------------------------------------------------------------------

    [Fact]
    public void Tasigur_ActivatedAbility_NoResolver_IsNoOp()
    {
        // Single-arg dispatcher path (no all-players resolver). Even when
        // the graveyard has candidates, with no reachable opponent the
        // effect must no-op (cards stay in the graveyard).
        var (a, b, c) = SeedGraveyard3(_alice);

        var tasigur = (Creature)NamedCardFactory.Create("Tasigur, the Golden Fang", _alice);

        var activated = tasigur.Abilities.OfType<ActivatedAbility>().Single();
        foreach (var eff in activated.Effects)
            eff.Execute();

        _alice.Zones.Graveyard.GetCards().Should().Contain(new[] { a, b, c });
        _alice.Zones.Hand.GetCards().Should().BeEmpty();
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static (ICard a, ICard b, ICard c) SeedGraveyard3(Player p)
    {
        var a = new Card("Yard-A", "");
        var b = new Card("Yard-B", "");
        var c = new Card("Yard-C", "");
        foreach (var card in new[] { a, b, c })
        {
            card.SetOwner(p);
            card.SetZone(ZoneType.Graveyard);
            p.Zones.Graveyard.AddCard(card);
        }
        return (a, b, c);
    }
}
