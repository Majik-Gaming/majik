using Majik.TestSupport;
using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The games of <see cref="TargetedRemovalActivationFamily"/>: every reading on a fixture permanent, and each
/// claimed card as printed at two, three and four seats, under a changed controller and as a token copy.</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(TargetedRemovalActivationFamily.FamilyName)]
public sealed class TargetedRemovalActivationProofTests(ITestOutputHelper output)
{
    private const string F = "line." + TargetedRemovalActivationFamily.FamilyName;
    private const string Destroys = TargetedRemovalActivationFamily.Destroys;
    private const string Exiles = TargetedRemovalActivationFamily.Exiles;

    private static TargetedRemovalActivationProof Proof() => new();

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal);

    public static readonly WholeLineFamily Family = FamilyRegistry.LineFamily(TargetedRemovalActivationFamily.FamilyName);

    public static IPlaysLine LineGame =>
        CardLineGame.OfCard(name => TargetedRemovalActivationGame.Plays(name, Variant.ThreeSeats));

    public static TheoryData<string> Cards() => Family.Cards();

    // A card with a factory is this family's only where its definition holds the frame the line reads as; the others keep
    // the proofs of their own ability.
    public static bool Plays(CardEntity card, PrintedLine line) =>
        !EmbeddedCardRepository.HasFactory(card.Name)
        || FamilyRegistry.Reader<TargetedRemovalActivationFamily>().Read(card, line) is { } reading
            && NamedCardFactory.DeclaredDefinitionOf(card.Name) is { } definition
            && definition.Faces[0].Abilities.Contains(FamilyRegistry.Reader<TargetedRemovalActivationFamily>().From(reading)!);

    public static TheoryData<string> Readings()
    {
        var data = new TheoryData<string>();
        foreach (var reading in Proof().PoolReadings) data.Add(reading.Parameters);
        return data;
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task EveryCard_AtTwoSeats(string name) => TargetedRemovalActivationGame.Plays(name, Variant.Plain);

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task EveryCard_AtFourSeats(string name)
    {
        using var seats = Table.SeatAtLeast(4);
        await TargetedRemovalActivationGame.Plays(name, Variant.Plain);
    }

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(F, Scenario.Baseline, Partition = Destroys)]
    [ProvesFamily(F, Scenario.Baseline, Partition = Exiles)]
    public Task Baseline_EveryReadingPaysAndRemovesWhatItsWordsName(string parameters) => ProofRunner.For(Proof())
        .Baseline(Proof().PoolReadings.Single(r => r.Parameters == parameters));

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(Destroys)]
    [InlineData(Exiles)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = Destroys)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = Exiles)]
    public Task ControlChange_EveryCard(string partition) =>
        Proof().Sweep(partition, Variant.ControlChange, TargetedRemovalActivationGame.Plays, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(Destroys)]
    [InlineData(Exiles)]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = Destroys)]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = Exiles)]
    public Task ThreeSeats_EveryCard(string partition) =>
        Proof().Sweep(partition, Variant.ThreeSeats, TargetedRemovalActivationGame.Plays, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(Destroys)]
    [InlineData(Exiles)]
    [ProvesFamily(F, Scenario.Copy, Partition = Destroys)]
    [ProvesFamily(F, Scenario.Copy, Partition = Exiles)]
    public Task Copy_EveryCard(string partition) =>
        Proof().Sweep(partition, Variant.Copy, TargetedRemovalActivationGame.Plays, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(Destroys)]
    [InlineData(Exiles)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = Destroys)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = Exiles)]
    public Task LastKnownInformation_EveryCard_TargetBlinkedAndSourceGone(string partition) =>
        Proof().Sweep(partition, Variant.Plain, TargetedRemovalActivationGame.LastKnown, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(Destroys)]
    [InlineData(Exiles)]
    [ProvesFamily(F, Scenario.Replacement, Partition = Destroys)]
    [ProvesFamily(F, Scenario.Replacement, Partition = Exiles)]
    public Task Replacement_EveryCard_WithTheGraveyardReplaced(string partition) =>
        Proof().Sweep(partition, Variant.Plain, TargetedRemovalActivationGame.Replaced, output);
}
