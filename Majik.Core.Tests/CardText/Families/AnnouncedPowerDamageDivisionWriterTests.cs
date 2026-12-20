using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

public sealed class AnnouncedPowerDamageDivisionWriterTests
{
    private const string Name = "Fixture Spell";
    private const string Instruction = " deals X damage divided as you choose among any number of target creatures, "
        + "where X is the greatest power among creatures you control as you cast this spell.";
    private const string Text = Name + Instruction;

    [Fact]
    public void AWholeSpellReadsAnAnnouncementAmountAndOneOptionalCreatureSlot()
    {
        var family = new AnnouncedPowerDamageDivisionFamily();
        var card = Host(Text);
        var reading = family.Read(card, Text);
        Assert.NotNull(reading);
        Assert.Equal(WholeLineFamily.OwnName + Instruction, family.TryRender(reading));
        Assert.Equal(reading, family.Uncite(family.Cite(reading), card));
        var spell = family.DefineSpell(reading)!;
        Assert.Equal(TargetSpec.CreaturePermanent with { Min = 0, Max = int.MaxValue }, Assert.Single(spell.Targets));
        var damage = Assert.IsType<EffectDef.DivideDamage>(spell.Effect);
        var amount = Assert.IsType<QuantityDef.InView>(damage.Amount);
        Assert.Equal(0, damage.TargetSlot);
        Assert.Equal(Quantity.GreatestPower(Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl)),
            amount.Expression);

        var runtime = spell.ToSpellDefinition(null, Name, "{3}{G}{G}");
        Assert.False(runtime.HasVariableX);
        Assert.Equal(amount.Expression, runtime.DamageDivision!.AnnouncementAmount);
    }

    [Theory]
    [InlineData("greatest power", "greatest toughness")]
    [InlineData("creatures you control", "creatures on the battlefield")]
    [InlineData("as you cast this spell", "as this spell resolves")]
    [InlineData("target creatures", "any target")]
    [InlineData("Fixture Spell", "Another Spell")]
    public void AnotherQuantityTimingOrRecipientIsOutsideTheFamily(string first, string second)
    {
        var text = Text.Replace(first, second, StringComparison.Ordinal);
        Assert.Null(new AnnouncedPowerDamageDivisionFamily().Read(Host(text), text));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheFamilyRequiresOneOrdinarySpellParagraph(bool quotedFirst)
    {
        var family = new AnnouncedPowerDamageDivisionFamily();
        var quoted = $"Other creatures you control have “{Text}”";
        var card = Host(quotedFirst ? $"{quoted}\n{Text}" : $"{Text}\n{quoted}");
        var lines = PrintedLines.Of(card);
        Assert.Null(family.Read(card, Text));
        Assert.Null(family.Read(card, lines[quotedFirst ? 2 : 1]));
        Assert.Null(family.Read(card, lines[quotedFirst ? 1 : 2]));
    }

    private static CardEntity Host(string text) => new()
    {
        Name = Name,
        TypeLine = "Sorcery",
        ManaCost = "{3}{G}{G}",
        OracleText = text,
    };
}
