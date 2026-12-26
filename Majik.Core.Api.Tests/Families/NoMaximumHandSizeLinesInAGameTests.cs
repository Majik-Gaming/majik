using FluentAssertions;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// #6521 — "You have no maximum hand size." (CR 402.2). Every card the family claims is played through two or three
/// whole turns, each seat holding nine cards at its cleanup step (CR 514.1): the controller keeps all nine, whoever owns
/// the card, and every other seat discards two. The same games run with the card taken from its owner (CR 108.3, 109.5),
/// at three seats (CR 102.3) and as a token copy (CR 707.2).
/// </summary>
[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
[CatalogOwner(typeof(NoMaximumHandSizeFamily))]
[PlaysFamily(NoMaximumHandSizeFamily.FamilyName)]
public sealed class NoMaximumHandSizeLinesInAGameTests(ITestOutputHelper output)
{
    private const string FamilyId = "line." + NoMaximumHandSizeFamily.FamilyName;
    private const string You = NoMaximumHandSizeFamily.You;

    public static IPlaysLine LineGame => CardLineGame.OfCard(name => PlayCard(name, Variant.Plain));

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal);

    private static NoMaximumHandSizeFamily Family => FamilyRegistry.Reader<NoMaximumHandSizeFamily>();

    public static TheoryData<string> Cards() => Family.Cards();

    public static TheoryData<LineReading> Readings()
    {
        var readings = new TheoryData<LineReading>();
        foreach (var reading in new NoMaximumHandSizeProof().PoolReadings) readings.Add(reading);
        return readings;
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task EveryClaimPlaysItsPrintedLine(string name) => PlayCard(name, Variant.Plain);

    [Fact]
    public void TheFamilyClaimsItsCardsAndTheirCitationsRoundTrip()
    {
        Family.PlayedCards().Should().Contain(["Reliquary Tower", "Thought Vessel", "Decanter of Endless Water"]);
        foreach (var line in Family.All())
        {
            var card = EmbeddedCardRepository.Shared.GetByName(line.Card)!;
            Family.TryRender(line.Reading).Should().Be(line.Text, line.Card);
            Family.Uncite(Family.Cite(line.Reading), card).Should().Be(line.Reading, line.Card);
        }
    }

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = You)]
    public Task Baseline_TheControllerKeepsItsHand_AndTheOtherSeatDoesNot(LineReading reading) =>
        ProofRunner.For(new NoMaximumHandSizeProof()).Baseline(reading);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = You)]
    public Task ControlChange_TheControllerAndNotTheOwnerHasNoMaximum() =>
        new NoMaximumHandSizeProof().Sweep(You, Variant.ControlChange, PlayCard, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = You)]
    public Task ThreeSeats_OnlyTheControllerHasNoMaximum() =>
        new NoMaximumHandSizeProof().Sweep(You, Variant.ThreeSeats, PlayCard, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = You)]
    public Task Copy_TheTokensControllerHasNoMaximum() =>
        new NoMaximumHandSizeProof().Sweep(You, Variant.Copy, PlayCard, output);

    private static async Task PlayCard(string name, Variant variant)
    {
        using var game = Table.New(variant, ScenarioKit.Library);
        var table = Table.Of(game);
        // A creature as large as the hand (CR 208.2a) stays on the battlefield only while its controller holds a card
        // (CR 704.5f): the controller holds one from the start, and keeps it with the nine.
        game.Place(table.You, "Plains", Zones.ZoneType.Hand);
        var source = table.Put(name);

        var turn = 2;
        foreach (var seat in game.Players)
        {
            var result = await NoMaximumHandSizeGames.CleanupOf(game, seat, turn++);
            result.Should().Be(ReferenceEquals(seat, table.You) ? new Cleanup(0, 10) : new Cleanup(2, 7),
                $"{name} at {seat.Name}'s cleanup step ({variant})");
        }

        source.Controller.Should().BeSameAs(table.You);
    }
}
