using System.Reflection;
using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Payments;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Costs;

/// <summary>
/// #5798 — every reason a source sends a mana payment to the ordered search,
/// each either bounded (by the test it names) or open on an item with a board
/// that is still slow. A new <see cref="OrderedReason"/> fails here until it
/// has a row.
/// </summary>
[Trait("Category", "Guard")]
public sealed class OrderedSearchReasonInventoryTests
{
    private const string Open = "Majik-Gaming/majik#5923";

    private sealed record Row(string? BoundedBy = null, string? Item = null, string? SlowBoard = null);

    private static Row Bounded(string test) => new(BoundedBy: test);

    private static Row Slow(string board) => new(Item: Open, SlowBoard: board);

    /// <summary>Why an ability is tracked (<see cref="ManaPaymentState.ReasonFor"/>).
    /// Each bounding test of #5808 puts the reason's source beside twelve plain
    /// lands, which the search decides once (CR 601.2g).</summary>
    private static readonly IReadOnlyDictionary<OrderedReason, Row> Abilities = new Dictionary<OrderedReason, Row>
    {
        [OrderedReason.PaidLife] = Bounded(nameof(ManaPaymentResourceSearchTests.TwoLifeSourcesAmongTwelveLands_WithOneLife_AreRefusedWithinTheBound)),
        [OrderedReason.DamageToYou] = Bounded(nameof(ManaPaymentResourceSearchTests.BothTalismans_PayTheTwoColouredPips_AmongTwelveLands)),
        [OrderedReason.PaidEnergy] = Bounded(nameof(ManaPaymentResourceSearchTests.TwoEnergySources_WithOneEnergy_AreRefusedWithinTheBound)),
        // A mana price with life, energy or a counter beside it: no card
        // measured builds one. It is paid like a filter's mana price.
        [OrderedReason.ManaPrice] = Bounded(nameof(ManaPaymentPlainPhaseTests.ASignetAndTwelveLands_AreAnsweredWithinTheBound)),
        [OrderedReason.CostComponent] = Bounded(nameof(ManaPaymentPlainPhaseTests.ADrumCostsACreature_BesideTwelveLands)),
        [OrderedReason.Counter] = Bounded(nameof(ManaPaymentPlainPhaseTests.GemstoneMinesCounters_BesideTwelveLands)),
        [OrderedReason.SacrificeOrDiscard] = Bounded(nameof(ManaPaymentPlainPhaseTests.PhyrexianTowersSacrifice_BesideTwelveLands)),
        [OrderedReason.Opaque] = Bounded(nameof(ManaPaymentPlainPhaseTests.SimianSpiritGuidesOpaqueCost_BesideTwelveLands)),
        [OrderedReason.Repeatable] = Bounded(nameof(ManaPaymentPlainPhaseTests.HeritageDruidAndElves_BesideTwelveLands)),
        [OrderedReason.ReadsPaymentState] = Bounded(nameof(ManaPaymentPlainPhaseTests.ReflectingPool_BesideAConfluenceAndTwelveLands)),
    };

    /// <summary>The reasons that are about the board or the payment, not one
    /// ability: a filter's mana price (not tracked, but the ordered search
    /// pays it), a source used twice, a tap choice or an object cost of the
    /// spell, and variable output, which also skips the quick upper bound. Order-free sources
    /// (life, damage or energy only) are decided with the plain ones (#5862),
    /// beside an opaque read or a life payment nothing comes before too
    /// (#5903). Where a life payment has a mana price, damage sources stay in
    /// the search (#5923).</summary>
    private static readonly IReadOnlyDictionary<string, Row> Board = new Dictionary<string, Row>(StringComparer.Ordinal)
    {
        ["filter"] = Bounded(nameof(ManaPaymentPlainPhaseTests.ASignetAndTwelveLands_AreAnsweredWithinTheBound)),
        ["repeated source"] = Bounded(nameof(ManaPaymentPlainPhaseTests.PhyrexianAltarNamedTwice_BesideTwelveLands)),
        ["tap choices of the spell"] = Bounded(nameof(ManaPaymentPlainPhaseTests.ASpellsTapChoice_BesideTwelveLands)),
        ["object costs of the spell"] = Bounded(nameof(ManaPaymentPlainPhaseTests.ASpellsSacrifice_BesideTwelveLands)),
        ["variable output"] = Bounded(nameof(ManaPaymentPlainPhaseTests.CabalCoffers_BesideAConfluenceAndTwelveLands)),
        ["order-free sources beside an ordered source"] =
            Bounded(nameof(ManaPaymentOrderFreePhaseTests.ASignetBesidePainlandsAndConfluences_IsAnsweredWithinTheBound)),
        ["order-free sources beside an opaque read"] =
            Bounded(nameof(ManaPaymentBoundedSearchTests.ReflectingPoolBesidePainlands_IsAnsweredWithinTheBound)),
        ["damage sources beside a life-paying ordered source at low life"] =
            Bounded(nameof(ManaPaymentBoundedSearchTests.SpireOfIndustryBesidePainlands_AtLowLife_IsAnsweredWithinTheBound)),
        ["a repeatable life payment (Channel)"] =
            Bounded(nameof(ManaPaymentBoundedSearchTests.ChannelBesidePainlands_RefusesAnUnpayableCostWithinTheBound)),
        ["damage sources beside a life payment with a mana price, at low life"] =
            Slow("3 life, Dimir Signet + a {1}, {T}, pay 1 life source + 6 painlands + Mana Confluence, {8}{U}{B}: 51,041 states, 4.7 GB"),
    };

    [Fact]
    public void EveryReason_IsBoundedByATest_OrOpenWithASlowBoard()
    {
        Abilities.Keys.Should().BeEquivalentTo(Enum.GetValues<OrderedReason>().Except([OrderedReason.None]));
        // A bounding test may live in any test class (#5808 adds its own).
        var tests = typeof(OrderedSearchReasonInventoryTests).Assembly.GetTypes()
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            .Where(m => m.IsDefined(typeof(FactAttribute), inherit: true))
            .Select(m => m.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var (reason, row) in Abilities.Select(p => (p.Key.ToString(), p.Value)).Concat(Board.Select(p => (p.Key, p.Value))))
        {
            if (row.BoundedBy is { } test) tests.Should().Contain(test, "the row for {0} names the test that bounds it", reason);
            else (row.Item, row.SlowBoard).Should().NotBe((null, null), "the row for {0} is open with a slow board", reason);
        }
    }

    [Theory]
    [InlineData("Mana Confluence", nameof(OrderedReason.PaidLife), true)]
    [InlineData("Shivan Reef", nameof(OrderedReason.DamageToYou), true)]
    [InlineData("Aether Hub", nameof(OrderedReason.PaidEnergy), true)]
    [InlineData("Springleaf Drum", nameof(OrderedReason.CostComponent), false)]
    [InlineData("Gemstone Mine", nameof(OrderedReason.Counter), false)]
    public void APrintedManaCost_HasItsReason_AndOnlyLifeDamageAndEnergyAreOrderFree(string name, string reason, bool orderFree)
    {
        using var game = new TestGame();
        var card = (Permanent)game.Place(game.Alice, name);

        var ability = Payment.AbilitiesOf(card, game.Services.Effects).First(ManaPaymentState.NeedsTracking);

        ManaPaymentState.ReasonFor(ability).ToString().Should().Be(reason);
        ManaPaymentState.IsOrderFree(ability).Should().Be(orderFree);
    }
}
