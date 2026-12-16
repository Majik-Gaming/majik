
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of one family's writer")]
public sealed class CombatDamageByToughnessWriterTests
{
    private const string All = "Each creature";
    private const string Yours = "Each creature you control";
    private const string Rule = " assigns combat damage equal to its toughness rather than its power.";
    private static readonly CombatDamageByToughnessFamily Family = new();

    [Fact]
    public void EveryPoolOccurrenceRoundTripsWithTheCompleteFrame()
    {
        var pool = EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, int.MaxValue);
        var rows = pool.SelectMany(card => PrintedLines.Of(card).Select(line => (card, line)))
            .Where(row => row.line.RecordText is All + Rule or Yours + Rule).ToArray();
        Assert.Equal(7, rows.Length);
        Assert.Single(rows, row => row.line.RecordText == All + Rule);
        foreach (var (card, line) in rows)
        {
            var reading = Assert.IsType<LineReading>(Family.Read(card, line.RecordText));
            Assert.Equal(line.RecordText, Family.TryRender(reading));
            Assert.Equal(reading, Family.Uncite(Family.Cite(reading), card));
            var frame = Assert.Single(Family.Define(reading)!.Value);
            var source = ((IAbilitySourceWriter)Family).TryWriteAbility(frame, card.Name);
            Assert.NotNull(source);
            var filter = line.RecordText == All + Rule
                ? "ObjectFilter.Is(CardType.Creature)"
                : "(ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl)";
            Assert.Equal($"WithAbility(RuleEffects.StaticAssignsByToughness(Selector.Permanents({filter})))", source.Value.Call);
        }
    }

    [Theory]
    [InlineData("Each creature with defender" + Rule)]
    [InlineData("Each creature you don't control" + Rule)]
    [InlineData("During your turn, each creature" + Rule)]
    [InlineData("“" + All + Rule + "”")]
    [InlineData("Choose one —\n• " + All + Rule)]
    [InlineData("{2}: " + All + Rule)]
    [InlineData(All + Rule + " Draw a card.")]
    [InlineData("Each creature assigns noncombat damage equal to its toughness rather than its power.")]
    public void RefusesUnownedOrPartialWording(string text)
    {
        var card = new CardEntity { Name = "Fixture", TypeLine = "Enchantment", OracleText = text };
        Assert.Null(Family.Read(card, text));
        Assert.Null(Family.Read(card, All + Rule));
    }

    [Fact]
    public void WriterRequiresExactlyOneRuleAndOneOfThePrintedSelectors()
    {
        IAbilitySourceWriter writer = Family;
        var selector = Selector.Permanents(ObjectFilter.Is(CardType.Creature));
        Assert.Null(writer.TryWriteAbility(RuleEffects.StaticAssignsByToughness(Selector.Source), "Fixture"));
        var both = new RuleEffects.StaticCombatRule(selector,
            Seq.Of<RuleChange>(new RuleChange.AssignsByToughness(), new RuleChange.AttacksAsThoughNoDefender()));
        Assert.Null(writer.TryWriteAbility(both, "Fixture"));
        Assert.Null(writer.TryWriteAbility(RuleEffects.StaticCombatRestrictions(selector, CombatRestriction.CannotBlock), "Fixture"));
    }
}
