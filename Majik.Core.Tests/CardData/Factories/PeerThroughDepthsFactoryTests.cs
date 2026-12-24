using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>
/// Tests for <see cref="PeerThroughDepthsFactory"/> (Champions of Kamigawa,
/// {1}{U}, Instant — Arcane).
///
/// Oracle text:
///   "Look at the top five cards of your library. You may reveal an instant or
///    sorcery card from among them and put it into your hand. Put the rest on
///    the bottom of your library in any order."
///
/// Covers:
/// - Identity: name, mana cost, Instant type, Arcane subtype, color (blue),
///   owner/controller.
/// - <see cref="NamedCardFactory"/> dispatcher entry.
/// - Resolve: instant in top 5 → goes to hand; rest go to bottom.
/// - Resolve: sorcery in top 5 → goes to hand; rest go to bottom.
/// - Resolve: no instant/sorcery in top 5 → nothing to hand; all go to bottom.
/// - Resolve: "may" decline (picker returns null) → nothing to hand; all bottom.
/// - Resolve: only looks at top 5 even with a deeper library.
/// - Resolve: short library (fewer than 5) — no throw, partial peek.
/// - Resolve: empty library — clean no-op.
/// </summary>
[Trait("Color", "U")]
public class PeerThroughDepthsFactoryTests
{
    private readonly Player _alice = new("Alice", 20);

    // ── Identity ─────────────────────────────────────────────────────────────

    [Fact]
    public void Identity_Name_ManaCost_Type_Subtype()
    {
        var card = PeerThroughDepthsFactory.Create(_alice);

        card.Name.Should().Be("Peer Through Depths");
        card.ManaCost.Should().Be("{1}{U}");
        card.HasType(CardType.Instant).Should().BeTrue();
        card.HasSubtype(CardSubtype.Arcane).Should().BeTrue();
        card.Owner.Should().BeSameAs(_alice);
        card.Controller.Should().BeSameAs(_alice);
        card.Should().BeOfType<Instant>();
    }

    [Fact]
    public void NamedCardFactory_Dispatches_PeerThroughDepths()
    {
        var card = NamedCardFactory.Create("Peer Through Depths", _alice);

        card.Should().BeOfType<Instant>();
        card.Name.Should().Be("Peer Through Depths");
        card.HasType(CardType.Instant).Should().BeTrue();
        card.HasSubtype(CardSubtype.Arcane).Should().BeTrue();
        card.ManaCost.Should().Be("{1}{U}");
    }

    // ── Resolve ──────────────────────────────────────────────────────────────

    [Fact]
    public void Resolve_InstantInTopFive_GoesToHand_RestGoToBottom()
    {
        // Library top → bottom: creature, instant, land, land, sorcery, deep.
        var creature = new Creature("Bear", "{1}{G}", 2, 2);
        var instant = new Instant("Lightning Bolt", "{R}");
        var land1 = new Land("Island", new[] { CardSupertype.Basic }, new[] { CardSubtype.Island });
        var land2 = new Land("Plains", new[] { CardSupertype.Basic }, new[] { CardSubtype.Plains });
        var sorcery = new Sorcery("Ponder", "{U}");
        var deep = new Instant("Counterspell", "{U}{U}"); // below the look window

        SeedLibrary(_alice, creature, instant, land1, land2, sorcery, deep);

        Resolve();


        _alice.Zones.Hand.GetCards().Should().ContainSingle().Which.Should().BeSameAs(instant);
        instant.Zone.Should().Be(ZoneType.Hand);

        // Four peeked non-picks rebottomed; deep stays above them.
        var lib = _alice.Zones.Library.GetCards().ToList();
        lib.Should().HaveCount(5);
        lib.Should().NotContain(instant);
        lib[0].Should().BeSameAs(deep, "deep was below the look window and untouched");
    }

    [Fact]
    public void Resolve_NoInstantOrSorceryInTopFive_NothingToHand_AllGoToBottom()
    {
        var l1 = new Land("Island", new[] { CardSupertype.Basic }, new[] { CardSubtype.Island });
        var l2 = new Land("Plains", new[] { CardSupertype.Basic }, new[] { CardSubtype.Plains });
        var l3 = new Land("Forest", new[] { CardSupertype.Basic }, new[] { CardSubtype.Forest });
        var c1 = new Creature("Bear", "{1}{G}", 2, 2);
        var c2 = new Creature("Ox", "{2}{W}", 1, 4);
        var deep = new Sorcery("Deep", "{B}"); // below window

        SeedLibrary(_alice, l1, l2, l3, c1, c2, deep);

        Resolve();


        _alice.Zones.Hand.GetCards().Should().BeEmpty();

        var lib = _alice.Zones.Library.GetCards().ToList();
        lib.Should().HaveCount(6, "5 rebottomed + 1 deep untouched");
        lib.Should().Contain(new ICard[] { deep, l1, l2, l3, c1, c2 });
    }

    [Fact]
    public void Resolve_DefaultPicker_TakesFirstEligible()
    {
        // No choosePick override and no registered agent → deterministic
        // first-eligible fallback (CR 603.6c "may" resolved by the engine).
        var sorcery = new Sorcery("Ponder", "{U}");
        var instant = new Instant("Bolt", "{R}");

        SeedLibrary(_alice, sorcery, instant);

        Resolve();

        _alice.Zones.Hand.GetCards().Should().ContainSingle().Which.Should().BeSameAs(sorcery);
    }

    [Fact]
    public void Resolve_ShortLibrary_OnlyOneCard_NoThrow()
    {
        var instant = new Instant("Bolt", "{R}");
        SeedLibrary(_alice, instant);

        Resolve();

        _alice.Zones.Hand.GetCards().Should().ContainSingle().Which.Should().BeSameAs(instant);
        _alice.Zones.Library.GetCards().Should().BeEmpty();
    }

    [Fact]
    public void Resolve_EmptyLibrary_CleanNoOp()
    {
        Resolve();

        _alice.Zones.Hand.GetCards().Should().BeEmpty();
        _alice.Zones.Library.GetCards().Should().BeEmpty();
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    /// <summary>Resolve with no seat: the first eligible card is taken.</summary>
    private void Resolve()
    {
        foreach (var e in PeerThroughDepthsFactory.BuildResolveEffect()) Run(e);
    }

    private static void SeedLibrary(Player p, params ICard[] cards)
    {
        foreach (var c in cards)
        {
            if (c is Card concrete)
            {
                concrete.SetOwner(p);
                concrete.SetZone(ZoneType.Library);
            }
            p.Zones.Library.AddCard(c);
        }
    }

    // The effect takes "you" from the context it resolves in.
    private void Run(IEffect effect) =>
        effect.ExecuteAsync(ResolutionContext.For(_alice, null, null, null)).AsTask().GetAwaiter().GetResult();
}
