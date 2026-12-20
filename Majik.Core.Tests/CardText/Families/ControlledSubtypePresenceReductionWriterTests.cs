using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of a whole-line reader and writer")]
public sealed class ControlledSubtypePresenceReductionWriterTests
{
    private const string Lore = "This spell costs {2} less to cast if you control a Dragon.";
    private const string Epiphany = "This spell costs {1} less to cast if you control a Wizard.";
    private static readonly ControlledSubtypePresenceReductionFamily Family = new();
    private static readonly IAbilitySourceWriter Writer = Family;

    [Theory]
    [InlineData(Lore, "2;Dragon", CardSubtype.Dragon, 2)]
    [InlineData(Epiphany, "1;Wizard", CardSubtype.Wizard, 1)]
    [InlineData("This spell costs {1} less to cast if you control an Otter.", "1;Otter", CardSubtype.Otter, 1)]
    public void AWholeParagraphRoundTripsAndComposesWithASeparateDrawSpell(string line, string parameters, CardSubtype subtype, int generic)
    {
        var card = Host($"{line}\nDraw three cards.");
        var reading = Assert.IsType<LineReading>(Family.Read(card, line));
        Assert.Equal(parameters, reading.Parameters);
        Assert.Equal(reading, Family.Uncite(Family.Cite(reading), card));
        Assert.Equal(line, Family.TryRender(reading));
        var frame = Assert.IsType<CostModifierDef>(Assert.Single(Family.Define(reading)!.Value));
        Assert.Equal(new CostModifierDef(ModifierLifetime.ThisSpell, AffectedCaster.Controller, CostCondition.Always,
            CostOperation.Reduce, generic, Amount: new CostZoneAmount(CostZoneScope.Own, CostZoneMeasure.Count,
                new CostSpellFilter.Subtype(subtype), AtLeast: 1)), frame);
        Assert.Equal(line, Writer.TryPrintAbility(frame));
        Assert.Null(Family.DefineSpell(reading));

        var generated = Assert.IsType<GeneratedCard>(DefinitionGenerator.Generate(card).Card);
        Assert.Equal(2, generated.Lines.Count);
        Assert.Equal(frame, Assert.Single(generated.Definition.Faces[0].Abilities));
        Assert.Equal(new EffectDef.Draw(new QuantityDef.Fixed(3)), generated.Definition.Faces[0].Spell!.Effect);
        Assert.Contains($"new CostSpellFilter.Subtype(CardSubtype.{subtype}), AtLeast: 1", DefinitionSource.Write(generated));

        var amount = Assert.IsType<CostZoneAmount>(frame.Amount);
        Assert.Null(Writer.TryWriteAbility(frame with { Amount = amount with { AtLeast = null } }, card.Name));
        Assert.Null(Writer.TryWriteAbility(frame with { Amount = amount with { Scope = CostZoneScope.All } }, card.Name));
        Assert.Null(Writer.TryWriteAbility(frame with { Amount = amount with { Zone = ZoneType.Graveyard } }, card.Name));
        Assert.Null(Writer.TryWriteAbility(frame with { Pips = new CostPips(Blue: 1) }, card.Name));
    }

    [Theory]
    [InlineData("This spell costs {2} less to cast for each Dragon you control.")]
    [InlineData("This spell costs {X} less to cast if you control a Dragon.")]
    [InlineData("This spell costs {02} less to cast if you control a Dragon.")]
    [InlineData("This spell costs {2} less to cast if you control an Dragon.")]
    [InlineData("This spell costs {2} less to cast if you control a Dragon or a Wizard.")]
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
