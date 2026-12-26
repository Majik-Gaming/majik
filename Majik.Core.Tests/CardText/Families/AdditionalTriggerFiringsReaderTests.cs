using Majik.Core.CardText;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "reader and writer for the additional trigger rule")]
public sealed class AdditionalTriggerFiringsReaderTests
{
    [Fact]
    public void BothOfVeyransLinesAreGenerated()
    {
        var card = Pool("Veyran, Voice of Duality");
        var generated = Written(card);
        Assert.Equal(2, generated.Definition.Faces.Single().Abilities.Count);
        Assert.Contains("WithAbility(RuleEffects.StaticCastOrCopyTriggerCount(", DefinitionSource.Write(generated));
    }
}
