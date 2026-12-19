using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of one family's reader and writer")]
public sealed class CommanderIdentityLifeDrawWriterTests
{
    private const string Printed = "{3}, {T}, Pay life equal to the number of colors in your commanders' color identity: Draw a card.";

    [Fact]
    public void WarRoomGeneratesBothPrintedAbilities()
    {
        var card = Written(Pool("War Room"));
        card.Definition.Faces[0].Abilities.Should().HaveCount(2);
        DefinitionSource.Write(card).Should().Contain("new CostDef.LifeForCommanderIdentity()");
    }

    [Fact]
    public void OnlyTheUnconditionalPrintedLandParagraphRoundTrips()
    {
        var family = new CommanderIdentityLifeDrawFamily();
        var land = Row("Test", "Land", Printed);
        var reading = family.Read(land, Printed)!;
        family.TryRender(reading).Should().Be(Printed);
        family.Uncite(family.Cite(reading), land).Should().Be(reading);
        family.Read(Row("Test", "Artifact", Printed), Printed).Should().BeNull();
        family.Read(land, Printed.Replace("{3}", "{2}")).Should().BeNull();
        family.Read(land, Printed.Replace("Draw a card.", "Draw two cards.")).Should().BeNull();
        family.Read(land, Printed + " Activate only as a sorcery.").Should().BeNull();
        family.Read(Row("Test", "Land", "Any other paragraph."), Printed).Should().BeNull();
    }
}
