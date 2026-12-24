using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.ValueObjects;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of one family's writer")]
public sealed class SelfTokenActionsWriterTests
{
    private const string Entry = "When this Vehicle enters, create two 2/2 green Cat creature tokens.";
    private const string Attack = "Whenever this Vehicle attacks, create a token that's a copy of target token you control.";
    private static readonly SelfTokenActionsFamily Family = new();
    private static readonly IAbilitySourceWriter Writer = Family;

    [Fact]
    public void ThePrintedCardKeepsItsCrewAndTwoIndependentlyOwnedTypedFrames()
    {
        const string name = "Esika's Chariot";
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        var read = Assert.IsType<GeneratedCard>(DefinitionGenerator.Generate(card).Card);
        Assert.Equal(new[] { SelfTokenActionsFamily.FamilyName, SelfTokenActionsFamily.FamilyName, "crew" },
            read.Lines.Select(line => line.Reading.Family));
        for (var i = 0; i < 2; i++)
        {
            var line = read.Lines[i];
            var printed = PrintedLines.Of(card).Single(printed => printed.Number == line.Line).RecordText;
            Assert.Equal(printed, Family.TryRender(line.Reading));
            Assert.Equal(line.Reading, Family.Uncite(line.Citation, card));
            Assert.Null(new TriggeredLineFamily().Read(card, printed));
            Assert.NotNull(Writer.TryWriteAbility(Assert.Single(line.Abilities), name));
            Assert.Null(((IAbilitySourceWriter)new TriggeredLineFamily()).TryWriteAbility(Assert.Single(line.Abilities), name));
        }

        var entry = Assert.IsType<TriggeredAbilityDef>(Assert.Single(read.Lines[0].Abilities));
        Assert.IsType<TriggerDef.EntersSelf>(entry.When);
        Assert.Empty(entry.Targets);
        Assert.Equal(new EffectDef.CreateCreatureTokens(QuantityDef.Of(2), 2, 2, ManaColor.Green, Seq.Of(CardSubtype.Cat), default),
            entry.Effect);
        var attack = Assert.IsType<TriggeredAbilityDef>(Assert.Single(read.Lines[1].Abilities));
        Assert.IsType<TriggerDef.AttacksSelf>(attack.When);
        Assert.Equal(new EffectDef.CreateTokenCopies(new CopiedObject.Target(0), new QuantityDef.Fixed(1)), attack.Effect);
        Assert.Equal("target token you control", Assert.Single(attack.Targets).Description);
    }

    [Theory]
    [InlineData(Entry)]
    [InlineData(Attack)]
    public void ASourceReferenceCanUseItsVehicleSubtype(string text)
    {
        var card = Vehicle(text);
        var reading = Assert.IsType<LineReading>(Family.Read(card, text));
        Assert.Equal(text, Family.TryRender(reading));
        Assert.Equal(reading, Family.Uncite(Family.Cite(reading), card));
    }

    [Theory]
    [InlineData("When this Vehicle enters, create a 2/2 green Cat creature tokens.")]
    [InlineData("When this Vehicle enters, create two 2/2 green Cat creature token.")]
    [InlineData("When this Vehicle enters, create a 2/2 green Cat creature token.")]
    [InlineData("When this Vehicle enters, create three 2/2 green Cat creature tokens.")]
    [InlineData("When this Vehicle enters, create two 1/1 white Mouse creature tokens.")]
    [InlineData("When this Vehicle enters, create two 2/2 green Wolf creature tokens.")]
    [InlineData("When another artifact enters, create two 2/2 green Cat creature tokens.")]
    [InlineData("Whenever this Vehicle attacks, you may create a token that's a copy of target token you control.")]
    [InlineData("Whenever this Vehicle attacks, create a token that's a copy of target creature token you control.")]
    [InlineData("Whenever this Vehicle attacks, create a token that's a copy of target token an opponent controls.")]
    [InlineData("Whenever this Vehicle attacks, create a tapped token that's a copy of target token you control.")]
    [InlineData("Whenever this Vehicle attacks, create a token that's a copy of target token you control. It gains haste.")]
    public void AdjacentWordingDoesNotClaimEitherLine(string text) => Assert.Null(Family.Read(Vehicle(text), text));

    [Theory]
    [InlineData("Station\n4+ | ", Entry)]
    [InlineData("Choose one —\n• ", Attack)]
    [InlineData("This Vehicle has \"\n", Attack)]
    public void AScopedParagraphCannotSupplyAnOrdinaryAbility(string prefix, string text) =>
        Assert.Null(Family.Read(Vehicle(prefix + text), text));

    private static CardEntity Vehicle(string oracle) => new() { Name = "Fixture", TypeLine = "Artifact — Vehicle", OracleText = oracle };
}
