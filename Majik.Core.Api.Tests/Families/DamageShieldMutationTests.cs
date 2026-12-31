using Majik.Core.CardText;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
public sealed class DamageShieldMutationTests
{
    [Fact]
    [ExpectsRefusedAnswer(typeof(Majik.Core.Decisions.ChooseTargets))]
    public async Task TheActivationGamesCatchChangesToThePrintedShields()
    {
        var family = FamilyRegistry.Audited.Single(item => item.Id == "line.simple-activation");
        var readings = family.Proof!.Cases.OfType<LineReading>().Where(line =>
            line.Parameters.StartsWith(DamageShieldWords.Row + ";", StringComparison.Ordinal)).ToArray();
        Assert.NotEmpty(readings);
        Assert.Empty(await FamilyAudit.Survivors(family, readings));
    }
}
