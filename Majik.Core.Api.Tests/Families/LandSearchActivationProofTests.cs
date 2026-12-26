using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// #6431 — each claimed card of <see cref="LandSearchActivationFamily"/> played under its controller, a player who does
/// not own it, the third of three seats, as a token copy, after its source has left, and with a replacement effect on
/// what its cost moves (CR 109.5, 113.7a, 602.2b, 614, 701.23, 707.2). Only cards with a written definition are claimed:
/// the construction check compares their typed activation.
/// </summary>
[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
[PlaysFamily(LandSearchActivationFamily.FamilyName)]
public sealed class LandSearchActivationProofTests(ITestOutputHelper output)
{
    public static IPlaysLine LineGame => CardLineGame.OfCard(name => PlayCard(name, Variant.Plain));

    private const string FamilyId = "line." + LandSearchActivationFamily.FamilyName;
    private const string Battlefield = LandSearchActivationFamily.Battlefield;
    private const string Tapped = LandSearchActivationFamily.Tapped;
    private const string Hand = LandSearchActivationFamily.Hand;
    private const string Untap = LandSearchActivationFamily.Untap;

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal);

    private static readonly Lazy<IReadOnlySet<string>> WithDefinitions = new(() => typeof(Majik.Core.Definitions.CardDefinition)
        .Assembly.GetTypes().Select(DefinitionGenerator.CardOfGenerated).OfType<string>().ToHashSet(StringComparer.Ordinal));

    public static bool Selects(CardEntity card) => WithDefinitions.Value.Contains(card.Name);

    private static LandSearchActivationFamily Family => FamilyRegistry.Reader<LandSearchActivationFamily>();

    public static TheoryData<string> Cards() => Family.Cards();

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task EveryClaimPlaysItsPrintedActivation(string name) => PlayCard(name, Variant.Plain);

    public static TheoryData<LineReading> Readings()
    {
        var readings = new TheoryData<LineReading>();
        foreach (var reading in new LandSearchActivationProof().PoolReadings) readings.Add(reading);
        return readings;
    }

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = Battlefield)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = Tapped)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = Hand)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = Untap)]
    public Task Baseline_EveryReadingPaysThenSearches(LineReading reading) =>
        ProofRunner.For(new LandSearchActivationProof()).Baseline(reading);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(Battlefield)]
    [InlineData(Tapped)]
    [InlineData(Hand)]
    [InlineData(Untap)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = Battlefield)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = Tapped)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = Hand)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = Untap)]
    public Task ControlChange_TheControllerSearchesTheirOwnLibrary(string partition) => Sweep(partition, Variant.ControlChange);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(Battlefield)]
    [InlineData(Tapped)]
    [InlineData(Hand)]
    [InlineData(Untap)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = Battlefield)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = Tapped)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = Hand)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = Untap)]
    public Task ThreeSeats_OnlyTheThirdSeatSearches(string partition) => Sweep(partition, Variant.ThreeSeats);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(Battlefield)]
    [InlineData(Tapped)]
    [InlineData(Hand)]
    [InlineData(Untap)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = Battlefield)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = Tapped)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = Hand)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = Untap)]
    public Task Copy_ATokenCopySearchesForItsController(string partition) => Sweep(partition, Variant.Copy);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(Battlefield)]
    [InlineData(Tapped)]
    [InlineData(Hand)]
    [InlineData(Untap)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = Battlefield)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = Tapped)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = Hand)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = Untap)]
    public Task LastKnownInformation_TheSearchResolvesAfterTheSourceLeaves(string partition) =>
        new LandSearchActivationProof().Sweep(partition, Variant.ControlChange,
            (name, variant) => PlayCard(name, variant, leave: true), output);

    [Trait("ReleaseCohortFiltered", "check")]
    // CR 614 — Rest in Peace exiles what the cost would put into a graveyard; the cost is paid all the same.
    [Theory]
    [InlineData(Battlefield)]
    [InlineData(Tapped)]
    [InlineData(Hand)]
    [InlineData(Untap)]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = Battlefield)]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = Tapped)]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = Hand)]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = Untap)]
    public Task Replacement_AReplacedCostIsStillPaid(string partition) =>
        new LandSearchActivationProof().Sweep(partition, Variant.Plain,
            (name, variant) => PlayCard(name, variant, replacement: ScenarioKit.GraveyardReplacement), output);

    // CR 614.1c — Containment Priest exiles the found nontoken creature instead; CR 701.24a: one shuffle all the same.
    // CR 614.17 — Grafdigger's Cage: a creature card cannot enter from a library, so it stays there.
    [Theory]
    [InlineData("Containment Priest", ZoneType.Exile)]
    [InlineData("Grafdigger's Cage", ZoneType.Library)]
    public async Task AFoundLandThatDoesNotEnter_StillShufflesOnce(string replacement, ZoneType ends)
    {
        using var game = new TestGame(new TestSeat(Deck: ["Dryad Arbor"]), new TestSeat(Deck: ["Forest"]));
        await ScenarioKit.PutReplacement(game, game.Bob, replacement);
        var valley = (Permanent)game.Place(game.Alice, "Mountain Valley");
        var arbor = game.Alice.Zones.Library.GetCards().Single();
        var shuffled = game.Record<LibraryShuffledEvent>();
        game.Script(game.Alice).QueueLibraryPick(offered => offered.Single());

        (await game.ActivateAsync(game.Alice, LandSearchActivationProof.Search(valley))).Should().BeTrue();
        await game.ResolveAsync();

        arbor.Zone.Should().Be(ends);
        game.Alice.Zones.Battlefield.GetCards().Should().BeEmpty();
        shuffled.Should().ContainSingle();
    }

    private Task Sweep(string partition, Variant variant) =>
        new LandSearchActivationProof().Sweep(partition, variant, (name, cell) => PlayCard(name, cell), output);

    private static async Task PlayCard(string name, Variant variant, bool leave = false, string? replacement = null)
    {
        var printed = Family.LinesOf(name).Should().ContainSingle().Which;
        using var game = Table.New(variant, ScenarioKit.Library);
        var table = Table.Of(game);
        if (replacement is not null) await ScenarioKit.PutReplacement(game, table.Foe, replacement);
        await LandSearchActivationProof.Play(game, table.You, () => table.Put(name), printed.Reading, printed.Text, leave);
    }
}
