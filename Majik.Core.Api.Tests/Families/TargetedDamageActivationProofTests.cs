using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The games of <see cref="TargetedDamageActivationFamily"/>: every reading on a fixture permanent, and each
/// claimed card as printed at two and four seats, under a changed controller and as a token copy.</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(TargetedDamageActivationFamily.FamilyName)]
public sealed class TargetedDamageActivationProofTests(ITestOutputHelper output)
{
    private const string F = "line." + TargetedDamageActivationFamily.FamilyName;
    private const string Any = TargetedDamageActivationFamily.AnyTargetPartition;
    private const string Permanents = TargetedDamageActivationFamily.PermanentPartition;
    private const string Players = TargetedDamageActivationFamily.PlayerPartition;

    private static TargetedDamageActivationProof Proof() => new();

    /// <summary>Cards every line of which a family reads, with a line that has no definition form yet: they stay refused.</summary>
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Fallen Ferromancer"] = "#353010135 (Project item): infect has no definition form.",
        ["Vithian Stinger"] = "#353010135 (Project item): unearth has no definition form.",
    };

    public static readonly WholeLineFamily Family = FamilyRegistry.LineFamily(TargetedDamageActivationFamily.FamilyName);

    public static IPlaysLine LineGame =>
        CardLineGame.OfCard(name => TargetedDamageActivationGame.Plays(name, Variant.Plain));

    public static TheoryData<string> Cards() => Family.Cards();

    // A card with a factory is this family's only where its definition holds the frame the line reads as; the others keep
    // the proofs of their own ability.
    public static bool Plays(CardEntity card, PrintedLine line) =>
        !EmbeddedCardRepository.HasFactory(card.Name)
        || FamilyRegistry.Reader<TargetedDamageActivationFamily>().Read(card, line) is { } reading
            && NamedCardFactory.DeclaredDefinitionOf(card.Name) is { } definition
            && definition.Faces[0].Abilities.Contains(FamilyRegistry.Reader<TargetedDamageActivationFamily>().From(reading)!);

    public static TheoryData<string> Readings()
    {
        var data = new TheoryData<string>();
        foreach (var reading in Proof().PoolReadings) data.Add(reading.Parameters);
        return data;
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task EveryCard_AtTwoSeats(string name) => TargetedDamageActivationGame.Plays(name, Variant.Plain);

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task EveryCard_AtFourSeats(string name)
    {
        using var seats = Table.SeatAtLeast(4);
        await TargetedDamageActivationGame.AtAPermanent(name, Variant.Plain);
    }

    /// <summary>The cards of the family the kit plays whole: <see cref="WholeCardInAGame"/> does at two seats.</summary>
    public static TheoryData<string> WholeCardNames() =>
        [.. WholeCards.WholeCards.Cards.Where(card => Family.LinesOf(card).Any())];

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(WholeCardNames))]
    [ExpectsContainedFault]
    public Task EveryPrintedLineOfACardDoesWhatItSaysAtFourSeats(string name) => WholeCards.WholeCards.PlayAtFourSeats(name);

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(F, Scenario.Baseline, Partition = Any)]
    [ProvesFamily(F, Scenario.Baseline, Partition = Permanents)]
    [ProvesFamily(F, Scenario.Baseline, Partition = Players)]
    public Task Baseline_EveryReadingPaysAndDealsWhatItsWordsName(string parameters) => ProofRunner.For(Proof())
        .Baseline(Proof().PoolReadings.Single(r => r.Parameters == parameters));

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(Any)]
    [InlineData(Permanents)]
    [InlineData(Players)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = Any)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = Permanents)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = Players)]
    public Task ControlChange_EveryCard(string partition) =>
        Proof().Sweep(partition, Variant.ControlChange, TargetedDamageActivationGame.Plays, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(Any)]
    [InlineData(Permanents)]
    [InlineData(Players)]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = Any)]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = Permanents)]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = Players)]
    public Task ThreeSeats_EveryCard(string partition) =>
        Proof().Sweep(partition, Variant.ThreeSeats, TargetedDamageActivationGame.Plays, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(Any)]
    [InlineData(Permanents)]
    [InlineData(Players)]
    [ProvesFamily(F, Scenario.Copy, Partition = Any)]
    [ProvesFamily(F, Scenario.Copy, Partition = Permanents)]
    [ProvesFamily(F, Scenario.Copy, Partition = Players)]
    public Task Copy_EveryCard(string partition) =>
        Proof().Sweep(partition, Variant.Copy, TargetedDamageActivationGame.Plays, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(Any)]
    [InlineData(Permanents)]
    [InlineData(Players)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = Any)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = Permanents)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = Players)]
    public Task LastKnownInformation_EveryCard_TargetBlinkedAndSourceGone(string partition) =>
        Proof().Sweep(partition, Variant.Plain, TargetedDamageActivationGame.LastKnown, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(Any)]
    [InlineData(Permanents)]
    [InlineData(Players)]
    [ProvesFamily(F, Scenario.Replacement, Partition = Any)]
    [ProvesFamily(F, Scenario.Replacement, Partition = Permanents)]
    [ProvesFamily(F, Scenario.Replacement, Partition = Players)]
    public Task Replacement_EveryCard_WithDamageDoubled(string partition) =>
        Proof().Sweep(partition, Variant.Plain, TargetedDamageActivationGame.Replaced, output);
}
