using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "reader and writer of printed Offspring")]
public sealed class PrintedOffspringReaderTests
{
    [Fact]
    public void UnmodifiedBanditGeneratesAndWritesItsOffspringLine()
    {
        var row = EmbeddedCardRepository.Shared.GetByName("Prosperous Bandit")!;
        var result = DefinitionGenerator.Generate(row);
        Assert.True(result.Card is not null, string.Join("; ", result.Refusals));
        Assert.Contains("new PrintedOffspringDef(new CostDef.Mana(\"{1}\"))", DefinitionSource.Write(result.Card!));
    }

    [Fact]
    public void AllPrintedPricesRoundTripThroughTheSameFrame()
    {
        var family = new PrintedOffspringFamily();
        var rows = EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue);
        var occurrences = rows.SelectMany(row => PrintedLines.Of(row)
            .Where(line => line.RecordText.StartsWith("Offspring ", StringComparison.Ordinal))
            .Select(line => (row, line))).ToArray();
        Assert.Equal(20, occurrences.Length);
        var prices = new HashSet<string>();
        foreach (var (row, line) in occurrences)
        {
            var reading = Assert.IsType<LineReading>(family.Read(row, line));
            prices.Add(reading.Parameters);
            Assert.Equal(line.RecordText, family.TryRender(reading));
            Assert.Equal(reading, family.Uncite(family.Cite(reading), row, line));
            var frame = Assert.IsType<PrintedOffspringDef>(Assert.Single(family.Define(reading)!.Value));
            Assert.Equal(new CostDef.Mana(reading.Parameters), frame.Price);
            Assert.Equal(line.RecordText, ((IAbilitySourceWriter)family).TryPrintAbility(frame));
        }
        Assert.Equal(9, prices.Count);
    }

    [Theory]
    [InlineData("Offspring")]
    [InlineData("Offspring {X}")]
    [InlineData("Offspring {1}{1}")]
    [InlineData("Offspring {01}")]
    [InlineData("Offspring {999999999999}")]
    [InlineData("Offspring {1}, first strike")]
    [InlineData("Offspring {1} if you control a Rabbit")]
    [InlineData("Offspring {1}\nOffspring {2}")]
    [InlineData("Offspring {1}\nFlying, offspring {2}")]
    [InlineData("LEVEL 1-2\nOffspring {1}")]
    [InlineData("Other creatures you control have “\nOffspring {1}\nFlying.”")]
    public void RefusesUnownedOrUnsupportedPrices(string text)
    {
        var row = new CardEntity { Name = "Test Creature", TypeLine = "Creature", OracleText = text };
        var family = new PrintedOffspringFamily();
        Assert.All(PrintedLines.Of(row), line => Assert.Null(family.Read(row, line)));
    }
}
