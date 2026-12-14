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
    private const string Open = "Majik-Gaming/majik#5808";

    private sealed record Row(string? BoundedBy = null, string? Item = null, string? SlowBoard = null);

    private static Row Bounded(string test) => new(BoundedBy: test);

    private static Row Slow(string board) => new(Item: Open, SlowBoard: board);

    // Each slow board is the named sources with 8 Taiga, and the states the
    // ordered search visits for one question (measured for #5798).
    private const string FilterBoard = "Dimir Signet, {8}{U}{B}, unpayable: 2,304 states";

    /// <summary>Why an ability is tracked (<see cref="ManaPaymentState.ReasonFor"/>).</summary>
    private static readonly IReadOnlyDictionary<OrderedReason, Row> Abilities = new Dictionary<OrderedReason, Row>
    {
        [OrderedReason.PaidLife] = Bounded(nameof(ManaPaymentResourceSearchTests.TwoLifeSourcesAmongTwelveLands_WithOneLife_AreRefusedWithinTheBound)),
        [OrderedReason.DamageToYou] = Bounded(nameof(ManaPaymentResourceSearchTests.BothTalismans_PayTheTwoColouredPips_AmongTwelveLands)),
        [OrderedReason.PaidEnergy] = Bounded(nameof(ManaPaymentResourceSearchTests.TwoEnergySources_WithOneEnergy_AreRefusedWithinTheBound)),
        // A mana price with life, energy or a counter beside it: no card
        // measured builds one. It is paid like a filter's mana price.
        [OrderedReason.ManaPrice] = Slow(FilterBoard),
        [OrderedReason.CostComponent] = Slow("2 Springleaf Drum + 1 creature, {8}{U}{U}, unpayable: 11,976 states"),
        [OrderedReason.Counter] = Slow("2 Gemstone Mine, {8}{U}{U}, payable: 25,264 states"),
        [OrderedReason.SacrificeOrDiscard] = Slow("2 Phyrexian Tower + 1 creature, named, {8}{B}{B}{B}{B}, unpayable: 8,960 states"),
        [OrderedReason.Opaque] = Slow("2 Arena of Glory, {10}{R}, unpayable: 18,176 states"),
        [OrderedReason.Repeatable] = Slow("Heritage Druid + 2 Elvish Mystic, {8}{U}{U}, unpayable: 6,300 states"),
        [OrderedReason.ReadsPaymentState] = Slow("Reflecting Pool + Mana Confluence, {8}{U}{U}, payable: 25,328 states"),
    };

    /// <summary>The reasons that are about the board or the payment, not one
    /// ability: a filter's mana price (not tracked, but the ordered search
    /// pays it), a source used twice, a tap choice or an object cost of the
    /// spell, and variable output, which also skips the quick upper bound.</summary>
    private static readonly IReadOnlyDictionary<string, Row> Board = new Dictionary<string, Row>(StringComparer.Ordinal)
    {
        ["filter"] = Slow(FilterBoard),
        ["repeated source"] = Slow("Phyrexian Altar named twice + 2 creatures, {8}{U}{U}, payable: 25,583 states"),
        ["tap choices of the spell"] = Slow("2 Mana Confluence + 1 creature, 1 life, a spell that taps a creature, {8}{U}{U}: 19,884 states"),
        ["object costs of the spell"] = Slow("2 Mana Confluence + Lotus Petal + 1 creature, named, a spell that sacrifices a creature, {9}{U}{U}: 87,519 states"),
        ["variable output"] = Slow("Cabal Coffers + Swamp + Mana Confluence, {8}{U}{U}, unpayable: 30,986 states"),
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
