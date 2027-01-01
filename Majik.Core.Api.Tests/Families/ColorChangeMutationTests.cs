using Majik.Core.CardText;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
public sealed class ColorChangeMutationTests
{
    [Fact]
    [ExpectsRefusedAnswer(typeof(Majik.Core.Decisions.ChooseTargets))]
    public async Task TheActivationGamesCatchChangesToThePrintedColorEffects()
    {
        var family = FamilyRegistry.Audited.Single(item => item.Id == "line.simple-activation");
        var readings = family.Proof!.Cases.OfType<LineReading>().Where(line =>
            line.Parameters.StartsWith("change-colors;", StringComparison.Ordinal)).ToArray();
        Assert.NotEmpty(readings);
        var baseline = await FamilyAudit.RegisteredReadings(family.Id, readings.ToHashSet<object>());
        Assert.True(baseline.Count == 0, string.Join(Environment.NewLine, baseline));
        var survivors = await FamilyAudit.Survivors(family, readings);
        Assert.True(survivors.Count == 0, string.Join(Environment.NewLine, survivors));
    }
}
