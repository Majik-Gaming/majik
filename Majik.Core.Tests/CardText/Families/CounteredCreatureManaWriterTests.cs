using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of one family's reader and writer")]
public sealed class CounteredCreatureManaWriterTests
{
    private const string Name = "Rishkar, Peema Renegade";
    private const string Grant = "Each creature you control with a counter on it has \"{T}: Add {G}.\"";

    [Fact]
    public void TheGeneratedDefinitionGrantsAFixedTapAbilityToAllControlledCreaturesWithCounters()
    {
        var source = DefinitionSource.Write(Written(Pool(Name)));
        source.Should().Contain("new StaticTapManaGrant(")
            .And.Contain("ObjectFilter.Is(CardType.Creature)")
            .And.Contain("ObjectFilter.YouControl")
            .And.Contain("ObjectFilter.HasCounters()")
            .And.Contain("new TapManaDef(Seq.Of(\"{G}\"))");
    }

    [Theory]
    [InlineData("with a counter", "with a +1/+1 counter")]
    [InlineData("you control", "your opponents control")]
    [InlineData("{T}: Add {G}", "{1}, {T}: Add {G}")]
    [InlineData("{T}: Add {G}", "{T}: Add {G}{G}")]
    [InlineData("{T}: Add {G}", "{T}: Add {S}")]
    [InlineData("{T}: Add {G}", "{T}: Add one mana of any color")]
    public void TheReaderDoesNotClaimSimilarGrants(string current, string changed)
    {
        var line = Grant.Replace(current, changed, StringComparison.Ordinal);
        new CounteredCreatureManaFamily().Read(Row(Name, text: line), line).Should().BeNull();
    }

    [Theory]
    [InlineData("Station\n3+ | Flying\n{0}")]
    [InlineData("Choose one —\n• {0}")]
    [InlineData("Create a token with \"\n{0}\n\"")]
    public void TheReaderDoesNotTakeAConditionalOrQuotedOccurrence(string oracle)
    {
        var row = Row(Name, text: string.Format(oracle, Grant));
        new CounteredCreatureManaFamily().Read(row, Grant).Should().BeNull();
    }
}
