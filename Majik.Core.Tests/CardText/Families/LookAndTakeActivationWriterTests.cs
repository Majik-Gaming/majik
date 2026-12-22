using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Cards.Types;
using FluentAssertions;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of one family's reader and writer")]
public sealed class LookAndTakeActivationWriterTests
{
    private const string Line = "{5}{G}, {T}: Look at the top four cards of your library. You may reveal a creature card "
        + "from among them and put it into your hand. Put the rest on the bottom of your library in a random order.";

    private static readonly LookAndTakeActivationFamily Family = new();

    [Theory]
    [InlineData("Orb of Dragonkind")]
    [InlineData("Brightwood Tracker")]
    public void APrintedLineIsReadAndRenderedBack(string name)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        var line = PrintedLines.Of(card).Last().Text;

        var reading = Family.Read(card, line);

        Assert.NotNull(reading);
        Assert.Equal(line, Family.TryRender(reading!));
    }

    [Theory]
    [InlineData("{5}{G}, {T}", "{X}, {T}")]
    [InlineData("{5}{G}, {T}", "{5}{G}, {T}, Pay 1 life")]
    [InlineData("a creature card", "a creature card with mana value 3 or less")]
    [InlineData("a creature card", "a legendary creature card")]
    [InlineData("a creature card", "a noncreature, nonland card")]
    [InlineData("a creature card", "an creature card")]
    [InlineData("in a random order", "in any order")]
    [InlineData("top four cards", "top X cards")]
    [InlineData("You may reveal", "Reveal")]
    public void AnotherWordingIsNotRead(string part, string other)
    {
        var card = EmbeddedCardRepository.Shared.GetByName("Brightwood Tracker")!;
        var changed = new CardEntity { Name = card.Name, TypeLine = card.TypeLine, OracleText = Line.Replace(part, other) };

        Assert.Null(Family.Read(changed, changed.OracleText!));
    }

    [Fact]
    public void TheWriterWritesTheFrame_AndTheFileHoldsNoRulesText()
    {
        var card = Written(Row("Zz Fixture Tracker", "Creature — Elf", Line, cost: "{3}{G}", power: "2", toughness: "4"));

        DefinitionSource.Write(card).Should()
            .Contain("new EffectDef.LookAndTakeToHand(4, new CostSpellFilter.Type(CardType.Creature))")
            .And.Contain("new CostDef.Mana(\"{5}{G}\"), new CostDef.TapSelf()")
            .And.NotContain("Look at the top");
    }

    [Fact]
    public void AnotherFrame_HasNoWriter()
    {
        var card = EmbeddedCardRepository.Shared.GetByName("Brightwood Tracker")!;
        var frame = Assert.IsType<ActivatedAbilityDef>(Assert.Single(Family.Define(Family.Read(card, card.OracleText!)!)!.Value));
        var writer = (IAbilitySourceWriter)Family;

        writer.TryWriteAbility(frame, card.Name).Should().NotBeNull();
        writer.TryWriteAbility(new ActivatedAbilityDef(frame.Costs, frame.Targets, frame.Effect, TimingDef.Sorcery), card.Name)
            .Should().BeNull();
        writer.TryWriteAbility(new ActivatedAbilityDef(frame.Costs, frame.Targets,
            new EffectDef.LookAndTakeToHand(11, new CostSpellFilter.Type(CardType.Creature)), frame.Timing), card.Name)
            .Should().BeNull();
    }
}
