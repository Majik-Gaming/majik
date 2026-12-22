using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The cells of <see cref="StaticGrantFamily"/>: the baseline plays every reading the pool prints and a fixture with a change
/// and a keyword; <c>ControlChange</c>, <c>ThreeSeats</c> and <c>Copy</c> are sweeps of the per-card games
/// (<see cref="StaticGrantLinesInAGameTests"/>); <c>LastKnownInformation</c> is a granted "dies" trigger that looks back
/// (CR 603.10a). The replacement scenario is excluded by the family (CR 614.1).
/// </summary>
[Trait("Category", "Guard")]
public sealed class StaticGrantProofTests(ITestOutputHelper output)
{
    private const string F = "line." + StaticGrantFamily.FamilyName;
    private const string Group = StaticGrantFamily.GroupTrigger;

    private static StaticGrantProof Proof() => new();

    [Fact]
    [ProvesFamily(F, Scenario.Baseline, Partition = Group)]
    public async Task Baseline_EveryReadingGivesItsGroupTheTrigger()
    {
        var runner = ProofRunner.For(Proof());
        foreach (var reading in runner.Cases.Cast<LineReading>()) await runner.Baseline(reading);
    }

    [Fact]
    [ProvesFamily(F, Scenario.ControlChange, Partition = Group)]
    public Task ControlChange_EveryCard() =>
        Proof().Sweep(Group, Variant.ControlChange, StaticGrantLinesInAGameTests.Play, output);

    [Fact]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = Group)]
    public Task ThreeSeats_EveryCard() =>
        Proof().Sweep(Group, Variant.ThreeSeats, StaticGrantLinesInAGameTests.Play, output);

    [Fact]
    [ProvesFamily(F, Scenario.Copy, Partition = Group)]
    public Task Copy_EveryCard() =>
        Proof().Sweep(Group, Variant.Copy, StaticGrantLinesInAGameTests.Play, output);

    [Fact]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = Group)]
    public Task ADepartingPermanentKeepsItsGrantedTrigger() =>
        new GroupGrantedTriggerInAGameTests().AGrantedDiesTriggerLooksBack("both", 1);
}
