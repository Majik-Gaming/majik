using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.ValueObjects;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of one family's writer")]
public sealed class FixedCreatureTokenSpellWriterTests
{
    private static readonly FixedCreatureTokenSpellFamily Family = new();

    [Theory]
    [InlineData("Create three 1/1 black Bat creature tokens with flying.", 3, CardSubtype.Bat, ManaColor.Black, true)]
    [InlineData("Create four 1/1 red Goblin creature tokens.", 4, CardSubtype.Goblin, ManaColor.Red, false)]
    public void AStandaloneSpellRoundTripsItsExactCountAndCharacteristics(string text, int count, CardSubtype subtype,
        ManaColor color, bool flying)
    {
        var card = Row(text);
        var reading = Assert.IsType<LineReading>(Family.Read(card, text));
        Assert.Equal(text, Family.TryRender(reading));
        Assert.Equal(reading, Family.Uncite(Family.Cite(reading), card));
        var spell = Assert.IsType<SpellDef>(Family.DefineSpell(reading));
        Assert.Empty(spell.Targets);
        Assert.Equal(new EffectDef.CreateCreatureTokens(QuantityDef.Of(count), 1, 1, color, Seq.Of(subtype),
            flying ? Seq.Of("Flying") : default), spell.Effect);
    }

    [Theory]
    [InlineData("Create three 1/1 red Goblin creature token.")]
    [InlineData("Create a 1/1 red Goblin creature tokens.")]
    [InlineData("Create 4 1/1 red Goblin creature tokens.")]
    [InlineData("Create five 1/1 red Goblin creature tokens.")]
    [InlineData("Create four 1/1 red Goblin creature tokens with haste.")]
    [InlineData("Create four tapped 1/1 red Goblin creature tokens.")]
    [InlineData("Create four 2147483648/1 red Goblin creature tokens.")]
    [InlineData("Create four 1/1 red Goblin creature tokens. Draw a card.")]
    public void UnsupportedCountsAndRidersHaveNoWholeSpellReading(string text) =>
        Assert.Null(Family.Read(Row(text), text));

    [Theory]
    [InlineData("three")]
    [InlineData("four")]
    public void ASpellCountAddsNoEntryOrDeathTriggerClaim(string count)
    {
        var text = $"When this creature enters, create {count} 1/1 red Goblin creature tokens.";
        var row = new CardEntity { Name = "Fixture", TypeLine = "Creature — Goblin", OracleText = text };
        Assert.Null(Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(text, row, out _));
        Assert.Null(new TriggeredLineFamily().Read(row, text));

        var death = text.Replace(" enters", " dies", StringComparison.Ordinal);
        row.OracleText = death;
        Assert.Null(Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(death, row, out _));
        Assert.Null(new TriggeredLineFamily().Read(row, death));
    }

    private const string SpiderText = "Create a 1/2 green Spider creature token with reach.";

    [Theory]
    [InlineData("Instant")]
    [InlineData("Sorcery")]
    public void AFixedReachSpiderIsNotAStandaloneSpell(string type)
    {
        var card = new CardEntity { Name = "Fixture", TypeLine = type, OracleText = SpiderText };
        Assert.Null(Family.Read(card, SpiderText));
        Assert.Null(Family.DefineSpell(new LineReading(FixedCreatureTokenSpellFamily.FamilyName, SpiderText)));
        Assert.Null(((IAbilitySourceWriter)Family).TryWriteSpell(new SpellDef(default, FixedReachSpider()), card.Name));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AFixedReachSpiderIsNotASelfEntryOrDeathTrigger(bool enters)
    {
        var word = enters ? "enters" : "dies";
        var text = $"When this creature {word}, create a 1/2 green Spider creature token with reach.";
        var row = new CardEntity { Name = "Fixture", TypeLine = "Creature — Spider", OracleText = text };
        var family = new TriggeredLineFamily();
        Assert.Null(family.Read(row, text));
        var when = enters ? (TriggerDef)new TriggerDef.EntersSelf("this creature") : new TriggerDef.DiesSelf("this creature");
        var frame = new TriggeredAbilityDef(when, FixedReachSpider(), default);
        Assert.Null(((IAbilitySourceWriter)family).TryWriteAbility(frame, row.Name));
    }

    private static EffectDef.CreateCreatureTokens FixedReachSpider() =>
        new(QuantityDef.Of(1), 1, 2, ManaColor.Green, Seq.Of(CardSubtype.Spider), Seq.Of("Reach"));

    private static CardEntity Row(string oracle) => new() { Name = "Fixture", TypeLine = "Sorcery", OracleText = oracle };
}
