using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

public sealed class CombatRestrictionSpellWriterTests
{
    private static readonly CombatRestrictionThisTurnFamily Family = new();

    [Theory]
    [InlineData("Up to two target creatures can't block this turn.", 0, 2)]
    [InlineData("Any number of target creatures can't block this turn.", 0, int.MaxValue)]
    [InlineData("Target creature can't attack or block this turn.", 1, 1)]
    [InlineData("Target creature gets +2/+0 until end of turn and can't be blocked this turn.", 1, 1)]
    [InlineData("Fixture deals 1 damage to target creature. It can't block this turn.", 1, 1)]
    [InlineData("Put two +1/+1 counters on target creature you control. That creature can't block this turn.", 1, 1)]
    [InlineData("Up to two target creatures each get +1/+0 until end of turn and can't be blocked this turn.", 0, 2)]
    public void ReadsAndWritesOneSlot(string line, int min, int max)
    {
        var row = Row(line);
        var reading = Family.Read(row, line);
        reading.Should().NotBeNull();
        Family.TryRender(reading!).Should().Be(line);
        Family.Uncite(Family.Cite(reading!), row).Should().Be(reading);
        var spell = Family.DefineSpell(reading!);
        spell.Should().NotBeNull();
        var target = spell!.Targets.Should().ContainSingle().Which;
        (target.Min, target.Max).Should().Be((min, max));
        var restriction = spell.Effect is EffectDef.Sequence seq ? seq.Steps[1] : spell.Effect;
        restriction.Should().BeOfType<EffectDef.RestrictCombat>().Which.Who.Should().Be(new Affected.Target(0, max > 1));
    }

    [Theory]
    [InlineData("Target creature can't be blocked this combat.")]
    [InlineData("Target creature can't block until your next turn.")]
    [InlineData("Target creature can't block this turn if able.")]
    [InlineData("Target creature can't block this turn and becomes a Coward.")]
    [InlineData("Creatures can't be blocked by more than one creature.")]
    [InlineData("Target creature can't be blocked except by Walls this turn.")]
    [InlineData("Target creature gets +2/+0 until end of turn and target creature can't block this turn.")]
    [InlineData("Target creature can't block this turn. Draw a card.")]
    [InlineData("Choose one —\n• Target creature can't block this turn.")]
    [InlineData("Target creature can't block this turn. Activate only if you own a card in exile.")]
    public void LeavesNearMissesUnread(string line) => Family.Read(Row(line), line).Should().BeNull();

    [Theory]
    [InlineData("Target creature can't be blocked this turn.", BotIntent.Buff | BotIntent.CombatTrick | BotIntent.BenefitsTarget)]
    [InlineData("Up to two target creatures can't block this turn.", BotIntent.Removal)]
    public void IntentComesFromTheRestriction(string line, BotIntent expected) =>
        Family.DefineSpell(Family.Read(Row(line), line)!)!.Effect.Intent.Should().Be(expected);

    [Fact]
    public void ASpellCitationRetainsSignedValuesWithoutCardData()
    {
        const string line = "Target creature gets +2/+0 until end of turn and can't be blocked this turn.";
        var reading = Family.Read(Row(line), line)!;
        Family.Uncite(Family.Cite(reading)).Should().Be(reading);
    }

    private static CardEntity Row(string line) => new()
    {
        Name = "Fixture", TypeLine = "Sorcery", Layout = "normal", OracleText = line,
    };
}
