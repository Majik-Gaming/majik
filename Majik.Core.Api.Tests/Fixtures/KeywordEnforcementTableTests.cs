using Majik.Core.Abilities;
using Xunit;

namespace Majik.Core.Api.Tests;

[Trait("Category", "Guard")]
public sealed class KeywordEnforcementTableTests
{
    [Theory]
    [InlineData("Flying\tcombat")]
    [InlineData("Flying\t\t70")]
    [InlineData("Flying\tfight\t70")]
    [InlineData("Flying\tcombat\t-1")]
    [InlineData("Flying\tcombat\t70\nFLYING\ttargeting\t10")]
    [InlineData("prowess\tkeyword trigger\t10")]
    public void InvalidRowsNameTheTableAndShowAnExample(string text)
    {
        using var source = new StringReader(text);
        var failure = Assert.Throws<InvalidOperationException>(() => KeywordEnforcement.ReadRows(source));
        Assert.Contains("Abilities/keyword-enforcement.tsv", failure.Message);
        Assert.Contains("Flying | combat | 70", failure.Message);
    }

    [Fact]
    public void RowOrderUsesRankThenOrdinalNameAndKeepsTheDerivedPrefix()
    {
        using var source = new StringReader("Zeta\tkeyword trigger\t20\nDelta\tkeyword trigger\t10\nAlpha\tkeyword trigger\t20");
        var rows = KeywordEnforcement.ReadRows(source);
        Assert.Equal(KeywordTriggers.Names.Order(StringComparer.Ordinal).Concat(["Delta", "Alpha", "Zeta"]),
            rows[KeywordEnforcement.BinderTrigger]);
    }
}
