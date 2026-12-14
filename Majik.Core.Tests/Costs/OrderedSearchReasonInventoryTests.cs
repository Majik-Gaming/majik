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

    /// <summary>Why an ability is tracked (<see cref="ManaPaymentState.ReasonFor"/>).</summary>
    private static readonly IReadOnlyDictionary<OrderedReason, Row> Abilities = new Dictionary<OrderedReason, Row>
    {
        [OrderedReason.PaidLife] = Bounded(nameof(ManaPaymentResourceSearchTests.TwoLifeSourcesAmongTwelveLands_WithOneLife_AreRefusedWithinTheBound)),
        [OrderedReason.DamageToYou] = Bounded(nameof(ManaPaymentResourceSearchTests.BothTalismans_PayTheTwoColouredPips_AmongTwelveLands)),
        [OrderedReason.PaidEnergy] = Bounded(nameof(ManaPaymentResourceSearchTests.TwoEnergySources_WithOneEnergy_AreRefusedWithinTheBound)),
        [OrderedReason.ManaPrice] = Slow(BOARD_MANAPRICE),
        [OrderedReason.CostComponent] = Slow(BOARD_COMPONENT),
        [OrderedReason.Counter] = Slow(BOARD_COUNTER),
        [OrderedReason.SacrificeOrDiscard] = Slow(BOARD_SACRIFICE),
        [OrderedReason.Opaque] = Slow(BOARD_OPAQUE),
        [OrderedReason.Repeatable] = Slow(BOARD_REPEATABLE),
        [OrderedReason.ReadsPaymentState] = Slow(BOARD_READS),
    };

    /// <summary>The reasons that are about the board or the payment, not one
    /// ability: a filter's mana price (not tracked, but the ordered search
    /// pays it), a source used twice, a tap choice or an object cost of the
    /// spell, and variable output, which also skips the quick upper bound.</summary>
    private static readonly IReadOnlyDictionary<string, Row> Board = new Dictionary<string, Row>(StringComparer.Ordinal)
    {
        ["filter"] = Slow("Dimir Signet + 12 Taiga, {12}{U}{B} (unpayable): 53,248 states"),
        ["repeated source"] = Slow(BOARD_REPEATED),
        ["tap choices of the spell"] = Slow(BOARD_TAPS),
        ["object costs of the spell"] = Slow(BOARD_OBJECTS),
        ["variable output"] = Slow(BOARD_VARIABLE),
    };

    [Fact]
    public void EveryReason_IsBoundedByATest_OrOpenWithASlowBoard()
    {
        Abilities.Keys.Should().BeEquivalentTo(Enum.GetValues<OrderedReason>().Except([OrderedReason.None]));
        var tests = typeof(ManaPaymentResourceSearchTests).GetMethods(BindingFlags.Public | BindingFlags.Instance)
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
