using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SimpleActivationProofTests
{
    private const string GainControl = GainControlRow.Partition;

    [Fact]
    public async Task TheActivationGameDetectsGivingControlToTheOpponent()
    {
        var reading = new LineReading(SimpleActivationFamily.FamilyName, $"{GainControl};{{3}}: Gain control of target creature.");
        var printed = new SimpleActivationFamily().From(reading)!;
        var gain = Assert.IsType<EffectDef.GainControl>(printed.Effect);
        // CR 109.5: a typed mutation changes the recipient without adding unsupported wording to the reader.
        var mutant = printed with { Effect = gain with { Recipient = new Drawers.Each(DamagedPlayers.Opponents) } };

        await ProofRunner.For(Proof).Baseline(reading);
        using var scene = Proof.NewScene();
        var before = scene.Snapshot();
        await Proof.PlayActivation(reading, mutant, scene);
        Assert.True(await FamilyAudit.AssertionFails(() =>
        {
            Proof.Check(reading, scene, before, scene.Snapshot());
            return Task.CompletedTask;
        }));
    }

    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = GainControl)]
    public Task GainControlOnThePrintedCard() => Sweep(GainControl, Variant.Plain);

    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = GainControl)]
    public Task GainControlUnderAnotherController() => Sweep(GainControl, Variant.ControlChange);

    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = GainControl)]
    public Task GainControlAtThreeSeats() => Sweep(GainControl, Variant.ThreeSeats);

    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = GainControl)]
    public Task GainControlAsATokenCopy() => Sweep(GainControl, Variant.Copy);
}
