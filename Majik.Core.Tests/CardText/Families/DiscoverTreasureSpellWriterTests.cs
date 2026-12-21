using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Tokens;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

public sealed class DiscoverTreasureSpellWriterTests
{
    private static readonly DiscoverTreasureSpellFamily Family = new();
    private static readonly CardEntity PrintedCard = EmbeddedCardRepository.Shared.GetByName("Hit the Mother Lode")!;
    private static readonly string PrintedText = Assert.Single(PrintedLines.Of(PrintedCard), line => line.Number > 0).Text;

    [Fact]
    public void TheWholeLineRoundTripsAndWritesItsScopedTreasureCount()
    {
        var reading = Assert.IsType<LineReading>(Family.Read(PrintedCard, PrintedText));
        Assert.Equal(PrintedText, Family.TryRender(reading));
        Assert.Equal(reading, Family.Uncite(Family.Cite(reading), PrintedCard));
        var spell = Assert.IsType<SpellDef>(Family.DefineSpell(reading));
        Assert.Empty(spell.Targets);
        var discover = Assert.IsType<EffectDef.Discover>(spell.Effect);
        Assert.Equal(QuantityDef.Of(10), discover.Amount);
        var create = Assert.IsType<EffectDef.CreatePredefinedTokens>(discover.Then);
        Assert.Equal(new QuantityDef.DiscoveredManaValueShortfall(10), create.Count);
        Assert.Equal(PredefinedToken.Treasure, create.Token);
        Assert.True(create.Tapped);
        Assert.Contains("new QuantityDef.DiscoveredManaValueShortfall(10)",
            AbilitySource.WriteSpell(PrintedCard.Name, spell, AbilitySource.Writers).Call);
    }

    [Theory]
    [InlineData("Discover 10", "Discover 010")]
    [InlineData("less than 10", "less than 9")]
    [InlineData("If ", "When ")]
    [InlineData("tapped Treasure", "Treasure")]
    [InlineData("tapped Treasure", "tapped Food")]
    [InlineData("the difference.", "the difference. Draw a card.")]
    public void AChangedBoundOrFollowUpLeavesTheWholeLineUnclaimed(string from, string to)
    {
        var changed = PrintedText.Replace(from, to, StringComparison.Ordinal);
        Assert.NotEqual(PrintedText, changed);
        var card = new CardEntity { Name = "Fixture", TypeLine = "Sorcery", OracleText = changed };
        Assert.Null(Family.Read(card, changed));
    }

    [Fact]
    public void OnlyTheWholeSpellHostClaimsTheLinkedQuantity()
    {
        var creature = new CardEntity { Name = "Fixture", TypeLine = "Creature", OracleText = PrintedText };
        Assert.Null(Family.Read(creature, PrintedText));
        var split = new CardEntity { Name = "Fixture", TypeLine = "Sorcery // Instant", OracleText = PrintedText };
        Assert.Null(Family.Read(split, PrintedText));

        var wrongBound = new SpellDef(default, new EffectDef.Discover(QuantityDef.Of(10),
            new EffectDef.CreatePredefinedTokens(new QuantityDef.DiscoveredManaValueShortfall(9), PredefinedToken.Treasure, Tapped: true)));
        Assert.Null(((IAbilitySourceWriter)Family).TryWriteSpell(wrongBound, "Fixture"));
    }
}
