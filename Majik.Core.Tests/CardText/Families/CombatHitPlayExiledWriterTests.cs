using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of one family's reader and writer")]
public sealed class CombatHitPlayExiledWriterTests
{
    private const string Name = "Evercoat Ursine";
    private const string Line = "Whenever this creature deals combat damage to a player, if there are cards exiled with it, you may play one of them without paying its mana cost.";
    private static readonly CombatHitPlayExiledFamily Family = new();

    [Fact]
    public void OwnedLineRoundTripsWithOnePlayAndAnInterveningCondition()
    {
        var card = EmbeddedCardRepository.Shared.GetByName(Name)!;
        var printed = PrintedLines.Of(card).Single(line => line.RecordText == Line);
        var reading = Assert.IsType<LineReading>(Family.Read(card, printed));
        Assert.Equal(Line, Family.TryRender(reading));
        Assert.Equal(reading, Family.Uncite(Family.Cite(reading), card));
        var frame = Assert.IsType<TriggeredAbilityDef>(Assert.Single(Family.Define(reading)!.Value));
        Assert.Equal(new TriggerDef.CombatDamageSelf(TriggerPlayer.APlayer, "this creature"), frame.When);
        Assert.Equal(new ConditionDef.HasLinkedExiledCards(), frame.If);
        Assert.Equal(new EffectDef.PlayExiledCard { AtMostOne = true }, frame.Effect);
        Assert.Empty(frame.Targets);
        var writer = (IAbilitySourceWriter)Family;
        Assert.Equal(Line, writer.TryPrintAbility(frame));
        Assert.NotNull(writer.TryWriteAbility(frame, Name));
        Assert.Null(writer.TryWriteAbility(frame with { If = null }, Name));
        Assert.Null(writer.TryWriteAbility(new TriggeredAbilityDef(frame.When, new EffectDef.PlayExiledCard()) { If = frame.If }, Name));
    }

    [Theory]
    [InlineData("to a player", "to an opponent")]
    [InlineData("combat damage", "damage")]
    [InlineData("if there are cards exiled with it, ", "")]
    [InlineData("one of them", "any number of them")]
    [InlineData("one of them", "the exiled card")]
    [InlineData("without paying its mana cost", "by paying its mana cost")]
    public void AChangedConditionTriggerOrInstructionHasNoWholeLineReading(string from, string to)
    {
        var text = Line.Replace(from, to, StringComparison.Ordinal);
        Assert.Null(Family.Read(Card(text), text));
    }

    [Fact]
    public void DetachedAndGrantedLinesHaveNoWholeLineReading()
    {
        Assert.Null(Family.Read(Card("Trample"), Line));
        Assert.Null(Family.Read(Card($"Equipped creature has “{Line}”"), Line));
    }

    private static CardEntity Card(string text) => new() { Name = Name, TypeLine = "Creature — Elemental Bear", OracleText = text };
}
