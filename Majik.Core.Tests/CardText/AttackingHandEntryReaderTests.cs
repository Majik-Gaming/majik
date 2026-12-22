using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Xunit;

namespace Majik.Core.Tests.CardText;

public sealed class AttackingHandEntryReaderTests
{
    private const string Minion = "Pack tactics — Whenever this creature attacks, if you attacked with creatures with total power "
        + "6 or greater this combat, you may put a Dragon creature card from your hand onto the battlefield tapped and attacking.";
    private const string Captain =
        "Whenever this creature attacks, you may put a Soldier creature card from your hand onto the battlefield tapped and attacking.";

    [Theory]
    [InlineData(Minion, CardSubtype.Dragon, 6)]
    [InlineData(Captain, CardSubtype.Soldier, null)]
    public void ThePrintedLineReadsRendersWritesAndInstalls(string line, CardSubtype subtype, int? power)
    {
        var row = Row(line);
        var family = new TriggeredLineFamily();
        var reading = Assert.IsType<LineReading>(family.Read(row, line));
        Assert.Equal(line, family.TryRender(reading));

        var frame = Assert.IsType<TriggeredAbilityDef>(Assert.Single(family.Define(reading)!.Value));
        var put = Assert.IsType<EffectDef.MayPutFromHand>(frame.Effect);
        Assert.True(put.EntersTappedAndAttacking);
        Assert.Equal(CostSpellFilter.CreatureOfSubtype(subtype), put.What);
        Assert.Equal(power, (frame.If as ConditionDef.AttackedWithTotalPower)?.Minimum);
        var source = TriggeredLineFamily.SourceOf(frame, new DefinitionSourceWriter("Fixture Kobold"));
        Assert.Contains("{ EntersTappedAndAttacking = true }", source);
        Assert.True(OracleTriggeredAbilityBinder.InstallsFrame(row, line));
    }

    [Theory]
    [InlineData("Pack tactics — ", "")]
    [InlineData("Pack tactics — ", "Battalion — ")]
    [InlineData("if you attacked with creatures with total power 6 or greater this combat, ", "")]
    [InlineData("this combat", "this turn")]
    [InlineData("or greater", "or less")]
    [InlineData("you may put", "put")]
    [InlineData("Dragon creature card", "Dragon card")]
    [InlineData("Dragon creature card", "creature card")]
    [InlineData("a Dragon", "an Dragon")]
    [InlineData("tapped and attacking", "attacking")]
    [InlineData("tapped and attacking", "tapped")]
    [InlineData("tapped and attacking", "tapped and attacking that opponent")]
    [InlineData("your hand", "your graveyard")]
    [InlineData("attacks", "blocks")]
    [InlineData("onto the battlefield tapped and attacking", "onto the battlefield tapped and attacking. Return it to your hand at end of combat")]
    public void UnsupportedVariantsStayUnread(string words, string replacement)
    {
        var line = Minion.Replace(words, replacement, StringComparison.Ordinal);
        Assert.NotEqual(Minion, line);
        Assert.Null(new TriggeredLineFamily().Read(Row(line), line));
        Assert.False(OracleTriggeredAbilityBinder.InstallsFrame(Row(line), line));
    }

    // The other pack tactics effects have no proof: the condition alone claims none of them.
    [Theory]
    [InlineData("draw a card")]
    [InlineData("put a +1/+1 counter on this creature")]
    public void PackTacticsWithAnotherEffectStaysUnread(string effect)
    {
        var line = "Pack tactics — Whenever this creature attacks, if you attacked with creatures with total power 6 or "
            + $"greater this combat, {effect}.";
        Assert.Null(new TriggeredLineFamily().Read(Row(line), line));
    }

    // CR 508.3a: only an attack trigger carries the declaration, so no other condition reader takes the words.
    [Fact]
    public void TheConditionIsReadOnAnAttackTriggerOnly()
    {
        const string words = "you attacked with creatures with total power 6 or greater this combat";
        Assert.Null(ConditionPhrases.Condition(words, null));
        Assert.Equal(new ConditionDef.AttackedWithTotalPower(6), ConditionPhrases.Condition(words, null, onAttack: true));
        var entry = "Whenever another creature you control enters, if " + words
            + ", you may put a Dragon creature card from your hand onto the battlefield tapped and attacking.";
        Assert.Null(new TriggeredLineFamily().Read(Row(entry), entry));
    }

    private static CardEntity Row(string line) =>
        new() { Name = "Fixture Kobold", TypeLine = "Creature — Kobold", OracleText = line };
}
