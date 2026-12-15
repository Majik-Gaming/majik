using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

/// <summary>#6076 — the writer of "Equip {cost}" (CR 702.6): the cost, as a literal.</summary>
[Trait("NotAGuard", "unit tests of one family's writer")]
public sealed class EquipWriterTests
{
    [Theory]
    [InlineData("{1}")]
    [InlineData("{2}{W}")]
    [InlineData("{R/G}")]
    public void TheCost_IsWrittenAsPrinted_AndNeedsNoNamespaceBeyondTheEnvelope(string cost)
    {
        var row = Row("Zz Fixture Blade", "Artifact — Equipment", $"Equip {cost}", cost: "{1}", power: null, toughness: null);

        var text = FileOf(row);

        text.Should().Contain($".WithAbility(new EquipDef(\"{cost}\"));\n").And.NotContain("Layers").And.NotContain("Targeting");
    }

    [Fact]
    public void AnEquipCostWithAQuote_IsAnEscapedLiteral() =>
        DefinitionSource.Write(Hand(new EquipDef("{\"}"))).Should().Contain(".WithAbility(new EquipDef(\"{\\\"}\"))");

    [Fact]
    public void AnEquipBonusAndItsCost_AreWrittenInPrintedOrder()
    {
        var row = Row("Zz Fixture Staff", "Artifact — Equipment", "Equipped creature gets +1/+1.\nEquip {2}", cost: "{1}", power: null, toughness: null);

        FileOf(row).Should().Contain("PtFormula.Of(1, 1)))))\n        .WithAbility(new EquipDef(\"{2}\"));\n");
    }
}
