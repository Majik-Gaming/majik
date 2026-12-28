using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

/// <summary>#6076 — the one writer of the keyword markers, which every marker family (combat, static, restriction,
/// changeling, prowess, exalted) shares: <c>WithKeyword("Name")</c>, once for each instance, in printed order.</summary>
[Trait("NotAGuard", "unit tests of one family's writer")]
public sealed class CombatKeywordWriterTests
{
    [Fact]
    public void AListOfKeywords_IsWrittenOneCallForEachInPrintedOrder()
    {
        var text = FileOf(Row("Zz Fixture Keywords", text: "Double strike, first strike, flying"));

        text.Should().Contain("\n        .WithKeyword(\"Double strike\")\n        .WithKeyword(\"First strike\")\n        .WithKeyword(\"Flying\");\n");
    }

    [Fact]
    public void ThorOdinson_KeepsBothProwessInstances_InOrder()
    {
        // CR 113.2c, 702.108b: each instance of prowess triggers separately.
        var text = FileOf(Pool("Thor Odinson"));

        text.Should().Contain(".WithKeyword(\"Flying\")\n        .WithKeyword(\"Vigilance\")\n        .WithKeyword(\"Prowess\")\n        .WithKeyword(\"Prowess\");\n");
    }

    [Fact]
    public void AnExaltedMarker_IsWrittenOnceForEachInstance()
    {
        // CR 702.83: each instance of exalted triggers separately.
        var text = DefinitionSource.Write(Hand(new AbilityDef.Keyword("Exalted"), new AbilityDef.Keyword("Exalted")));

        text.Should().Contain(".WithKeyword(\"Exalted\")\n        .WithKeyword(\"Exalted\");\n");
    }

    [Fact]
    public void ACompoundRestriction_KeepsBothMarkers()
    {
        var text = FileOf(Row("Zz Fixture Loner", text: "This creature can't block and can't be blocked."));

        text.Should().Contain(".WithKeyword(\"CantBlock\")\n        .WithKeyword(\"Unblockable\");\n");
    }

    [Fact]
    public void AMarkerOnAMixedLine_IsWrittenWithTheOtherMarkersOfTheCard()
    {
        var card = Written(Row("Zz Fixture Mixed", text: "Flying\nChangeling"));

        DefinitionSource.Write(card).Should().Contain(".WithKeyword(\"Flying\")\n        .WithKeyword(\"Changeling\");\n");
    }

    [Fact]
    public void AKeywordWithAValue_IsNotAMarker_AndHasNoWriter()
    {
        var card = Hand(new AbilityDef.Keyword("Ward") { Value = 2 });

        var write = () => DefinitionSource.Write(card);

        write.Should().Throw<NotSupportedException>().Which.Message.Should().Contain("ability 0").And.Contain("Ward");
    }

    [Theory]
    [InlineData("Ward {2}")]
    [InlineData("Flying, ward {2}")]
    public void WardUsesItsOwnFrameInsteadOfACombatKeywordMarker(string line)
    {
        var row = Row("Zz Fixture Warden", text: line);
        new CombatKeywordFamily().Read(row, line).Should().BeNull();
        FileOf(row).Should().Contain("new PrintedManaWardDef(new CostDef.Mana(\"{2}\"))")
            .And.NotContain(".WithKeyword(\"Ward\")");
    }

    [Fact]
    public void AKeywordNameWithAQuote_IsAnEscapedLiteral() =>
        DefinitionSource.Write(Hand(new AbilityDef.Keyword("A\"B\\C"))).Should().Contain(".WithKeyword(\"A\\\"B\\\\C\")");
}
