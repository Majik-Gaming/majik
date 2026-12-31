using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SimpleActivationProofTests
{
    [Theory]
    [InlineData("{U}")]
    [InlineData("{2}{U}")]
    [InlineData("{T}")]
    [InlineData("{1}, Tap an untapped creature you control")]
    public async Task AttachedHostUntapProofRejectsExile(string cost)
    {
        var runner = ProofRunner.For(Proof);
        var reading = new LineReading(SimpleActivationFamily.FamilyName,
            $"{UntapHostRow.Partition};{cost}: Untap enchanted creature.");
        var exile = reading with { Parameters = $"{ExileHostRow.Partition};{cost}: Exile enchanted creature." };
        await runner.Baseline(reading);
        Assert.Contains(exile, runner.Mutations(reading));
        Assert.True(await runner.Kills(reading, exile));
    }

    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = TapHostRow.Partition)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = UntapHostRow.Partition)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = ExileHostRow.Partition)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = ReturnHostRow.Partition)]
    public Task AttachedHostUnderAnotherController() => SweepHosts(Variant.ControlChange);

    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = TapHostRow.Partition)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = UntapHostRow.Partition)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = ExileHostRow.Partition)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = ReturnHostRow.Partition)]
    public Task AttachedHostAtThreeSeats() => SweepHosts(Variant.ThreeSeats);

    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = TapHostRow.Partition)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = UntapHostRow.Partition)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = ExileHostRow.Partition)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = ReturnHostRow.Partition)]
    public Task AttachedHostAsATokenCopy() => SweepHosts(Variant.Copy);

    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = TapHostRow.Partition)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = UntapHostRow.Partition)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = ExileHostRow.Partition)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = ReturnHostRow.Partition)]
    public async Task AttachedHostAfterItsSourceLeaves()
    {
        foreach (var partition in AttachedHostPartitions)
            await Proof.Sweep(partition, Variant.Plain, (name, _) => Changed(name, "leave"), output);
    }

    private static readonly string[] AttachedHostPartitions =
        [TapHostRow.Partition, UntapHostRow.Partition, ExileHostRow.Partition, ReturnHostRow.Partition];

    private async Task SweepHosts(Variant variant)
    {
        foreach (var partition in AttachedHostPartitions) await Sweep(partition, variant);
    }
}
