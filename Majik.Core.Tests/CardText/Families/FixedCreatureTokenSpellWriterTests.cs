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
    [InlineData("Create eleven 1/1 red Goblin creature tokens.", 11, CardSubtype.Goblin, ManaColor.Red, false)]
    [InlineData("Create twelve 1/1 red Goblin creature tokens.", 12, CardSubtype.Goblin, ManaColor.Red, false)]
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
    [InlineData("Create thirteen 1/1 red Goblin creature tokens.")]
    [InlineData("Create four 1/1 red Goblin creature tokens with toxic 1.")]
    [InlineData("Create four tapped 1/1 red Goblin creature tokens.")]
    [InlineData("Create four 2147483648/1 red Goblin creature tokens.")]
    [InlineData("Create four 1/1 red Goblin creature tokens. Draw a card.")]
    public void UnsupportedCountsAndRidersHaveNoWholeSpellReading(string text) =>
        Assert.Null(Family.Read(Row(text), text));

    [Theory]
    [InlineData("three")]
    [InlineData("four")]
    public void ASpellCountAddsNoEntryTriggerClaim(string count)
    {
        var text = $"Whenever another creature you control enters, create {count} 1/1 red Goblin creature tokens.";
        var row = new CardEntity { Name = "Fixture", TypeLine = "Creature — Goblin", OracleText = text };
        Assert.Null(Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(text, row, out _));
        Assert.Null(new TriggeredLineFamily().Read(row, text));

        // A death is no event the tokens make, so that line is the trigger product's (CR 104.4b).
        var death = text.Replace("you control enters", "you control dies", StringComparison.Ordinal);
        row.OracleText = death;
        Assert.NotNull(new TriggeredLineFamily().Read(row, death));
    }

    private const string SpiderText = "Create a 1/2 green Spider creature token with reach.";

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

    [Fact]
    public void AColorlessOrMulticoloredTokenIsWrittenAsItsOwnSource()
    {
        var writer = (IAbilitySourceWriter)Family;
        var colorless = new EffectDef.CreateCreatureTokens(QuantityDef.Of(2), 1, 1, Seq<ManaColor>.Empty,
            Seq.Of(CardSubtype.Servo), default) { ExtraTypes = Seq.Of(CardType.Artifact) };
        var gold = new EffectDef.CreateCreatureTokens(QuantityDef.Of(1), 3, 2, Seq.Of(ManaColor.Red, ManaColor.White),
            Seq.Of(CardSubtype.Spirit), Seq.Of("Flying", "Vigilance"));

        var first = Assert.IsType<AbilitySourceCall>(writer.TryWriteSpell(new SpellDef(default, colorless), "Fixture")).Call;
        var second = Assert.IsType<AbilitySourceCall>(writer.TryWriteSpell(new SpellDef(default, gold), "Fixture")).Call;

        Assert.Contains("Seq<ManaColor>.Empty, Seq.Of(CardSubtype.Servo), default)", first, StringComparison.Ordinal);
        Assert.Contains("{ ExtraTypes = Seq.Of(CardType.Artifact) }", first, StringComparison.Ordinal);
        Assert.Contains("Seq.Of(ManaColor.Red, ManaColor.White), Seq.Of(CardSubtype.Spirit), Seq.Of(\"Flying\", \"Vigilance\"))",
            second, StringComparison.Ordinal);
    }

    private static EffectDef.CreateCreatureTokens FixedReachSpider() =>
        new(QuantityDef.Of(1), 1, 2, ManaColor.Green, Seq.Of(CardSubtype.Spider), Seq.Of("Reach"));

    private static CardEntity Row(string oracle) => new() { Name = "Fixture", TypeLine = "Sorcery", OracleText = oracle };
}
