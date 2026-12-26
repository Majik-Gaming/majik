using Majik.TestSupport;
using FluentAssertions;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The family of the printed line that is wholly "Partner" (CR 702.124a, 702.124h). Partner is read from the card's text
/// by the deck check, so every claimed card is one of two commanders in real games: see <see cref="PartnerGame"/>.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily("partner")]
public sealed class PartnerLinesInAGameTests(ITestOutputHelper output)
{
    public static IPlaysLine LineGame => CardLineGame.OfCard(name => PartnerGame.Plays(name, Variant.Plain));

    private const string FamilyId = "line.partner";

    /// <summary>Cards whose line does not hold yet in these games.</summary>
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal);

    public static readonly WholeLineFamily Family = FamilyRegistry.LineFamily("partner");

    public static TheoryData<string> Cards() => Family.Cards();

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task EveryPartnerLine_LetsItsCardBeOneOfTwoCommanders(string name) => PartnerGame.Plays(name, Variant.Plain);

    [Fact]
    [ProvesFamily(FamilyId, Scenario.Baseline)]
    public async Task BaselineAndMutations_ExerciseEveryPrintedReading()
    {
        var proof = ProofRunner.For(new PartnerProof());
        proof.PoolReadings.Should().ContainSingle();
        foreach (var reading in proof.PoolReadings)
        {
            await proof.Baseline(reading);
            (await proof.KillsLineRemoval(reading)).Should().BeTrue("a card without the line cannot be a second commander");
            var mutants = proof.Mutations(reading);
            foreach (var mutant in mutants)
                (await proof.Kills(reading, mutant)).Should().BeTrue($"{mutant} changes the reading");
            output.WriteLine($"Baseline: {mutants.Count} reading mutants and the omitted line killed");
        }
    }

    [Trait("ReleaseCohortFiltered", "check")]
    // CR 109.5, 903.3 — another player controls a commander: it is still its owner's, and its damage still counts.
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ControlChange)]
    public Task ControlChange_EveryClaimedCard() => Sweep(Variant.ControlChange);

    [Trait("ReleaseCohortFiltered", "check")]
    // CR 707.2, 903.3 — a token copy of a commander is not a commander.
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy)]
    public Task Copy_EveryClaimedCard() => Sweep(Variant.Copy);

    [Trait("ReleaseCohortFiltered", "check")]
    // CR 101.4, 102.3 — the pair is the third seat's.
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats)]
    public Task ThreeSeats_EveryClaimedCard() => Sweep(Variant.ThreeSeats);

    private Task Sweep(Variant variant) =>
        new PartnerProof().Sweep("", variant, (card, cell) => PartnerGame.Plays(card, cell), output,
            (card, cell) => PartnerGame.Plays(card, cell, omitLine: true));

    // The cards this family's definition unlocked: every printed line proved, playable at two and four seats.
    [Theory]
    [InlineData("Rograkh, Son of Rohgahh")]
    [InlineData("Bruse Tarl, Boorish Herder")]
    public void ADefinitionBuiltCard_IsPlayable_AtTwoAndFourSeats(string name)
    {
        CardImplementation.IsPlayable(name, out var reason).Should().BeTrue(reason);
        CardRecords.All[name].Lines.Should().OnlyContain(line => line.IsProved);
        foreach (var seats in new[] { 2, 4 })
            CardPlayability.RefusedIn([name], EmbeddedCardRepository.Shared, seats).Should().BeEmpty($"{name} at {seats} seats");
    }
}
