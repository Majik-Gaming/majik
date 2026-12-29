using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of a whole-line reader and writer")]
public sealed class ControlledSubtypePresenceReductionWriterTests
{
    private const string Lore = "This spell costs {2} less to cast if you control a Dragon.";
    private const string Epiphany = "This spell costs {1} less to cast if you control a Wizard.";
    private static readonly OwnSpellCostFamily Family = new();
    private static readonly IAbilitySourceWriter Writer = Family;

    [Theory]
    [InlineData(Lore, CardSubtype.Dragon, 2)]
    [InlineData(Epiphany, CardSubtype.Wizard, 1)]
    [InlineData("This spell costs {1} less to cast if you control an Otter.", CardSubtype.Otter, 1)]
    public void AWholeParagraphRoundTripsAndComposesWithASeparateDrawSpell(string line, CardSubtype subtype, int generic)
    {
        var card = Host($"{line}\nDraw three cards.");
        var reading = Assert.IsType<LineReading>(Family.Read(card, line));
        Assert.Equal(line, reading.Parameters);
        Assert.Equal(reading, Family.Uncite(Family.Cite(reading), card));
        Assert.Equal(line, Family.TryRender(reading));
        var frame = Assert.IsType<CostModifierDef>(Assert.Single(Family.Define(reading)!.Value));
        Assert.Equal(new CostModifierDef(ModifierLifetime.ThisSpell, AffectedCaster.Controller, CostCondition.Always,
            CostOperation.Reduce, generic) { Requirement = new ConditionDef.YouControl(ObjectFilter.Is(subtype)) }, frame);
        Assert.Null(Family.DefineSpell(reading));

        var generated = Assert.IsType<GeneratedCard>(DefinitionGenerator.Generate(card).Card);
        Assert.Equal(2, generated.Lines.Count);
        Assert.Equal(frame, Assert.Single(generated.Definition.Faces[0].Abilities));
        Assert.Equal(new EffectDef.Draw(new QuantityDef.Fixed(3)), generated.Definition.Faces[0].Spell!.Effect);
        Assert.Contains($"new ConditionDef.YouControl(ObjectFilter.Is(CardSubtype.{subtype}))", DefinitionSource.Write(generated));
        Assert.Null(Writer.TryWriteAbility(frame with { Lifetime = ModifierLifetime.Battlefield }, card.Name));
    }

    [Theory]
    [InlineData("During your turn, this spell costs {2}{U}{U} less to cast.")]
    [InlineData("This spell costs {X} less to cast, where X is your devotion to white.")]
    public void CommasInThePrintedLineSurviveARecordCitation(string line)
    {
        var card = Host(line);
        var reading = Assert.IsType<LineReading>(Family.Read(card, line));
        var citation = Family.Cite(reading);
        Assert.DoesNotContain(',', citation);
        Assert.Equal(reading, Family.Uncite(citation, card));
        Assert.Equal(line, Family.TryRender(reading));
        Assert.NotNull(Family.Define(reading));
    }

    [Theory]
    [InlineData("This spell costs {2} less to cast for each Dragon you control.")]
    [InlineData("This spell costs {X} less to cast if you control a Dragon.")]
    [InlineData("This spell costs {02} less to cast if you control a Dragon.")]
    [InlineData("This spell costs {2} less to cast if you control an Dragon.")]
    [InlineData("This spell costs {2} less to cast if you control a Dragon and it is your turn.")]
    public void NoncanonicalAndDifferentConditionsAreNotRead(string text) => Assert.Null(Family.Read(Host(text), text));

    [Theory]
    [InlineData("Draw three cards.")]
    [InlineData("Station\n8+ | " + Lore)]
    [InlineData("Choose one —\n• " + Lore + "\n• Draw three cards.")]
    [InlineData("This spell has “" + Lore + "”")]
    [InlineData("This spell has “Draw a card.\n" + Lore + "”")]
    [InlineData(Lore + "\nThis spell has “Draw a card.\n" + Lore + "”")]
    public void DetachedAndAmbiguousScopedParagraphsAreNotRead(string oracle) => Assert.Null(Family.Read(Host(oracle), Lore));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheOwnedCostParagraphReadsBesideAnIdenticalQuotedCopy(bool quotedFirst)
    {
        const string grant = "This spell has “" + Lore + "”";
        var card = Host(quotedFirst ? $"{grant}\n{Lore}\nDraw three cards." : $"{Lore}\n{grant}\nDraw three cards.");
        var printed = PrintedLines.Of(card);
        var ordinary = Assert.Single(printed, line => line.RecordText == Lore);
        var quoted = Assert.Single(printed, line => line.RecordText == grant);

        Assert.Null(Family.Read(card, Lore));
        var reading = Assert.IsType<LineReading>(Family.Read(card, ordinary));
        Assert.Equal(reading, Grammar.Engine.ReadLine<LineReading>(ordinary, card, out _));
        Assert.Null(Family.Read(card, quoted));
    }

    private static CardEntity Host(string oracle) =>
        new() { Name = "Reduction Fixture", ManaCost = "{5}{U}", Layout = "normal", TypeLine = "Instant", OracleText = oracle };
}
