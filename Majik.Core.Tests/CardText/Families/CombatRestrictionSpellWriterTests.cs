using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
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

    // CR 611.2b, 514.2: a restriction with a duration of its own is no "this turn" line, so nothing reads, writes or cites it
    // as one. Each definition is written when the duration is null and refused when it is not.
    [Theory]
    [InlineData("Target creature can't block this turn.")]
    [InlineData("Target creature gets +2/+0 until end of turn and can't be blocked this turn.")]
    [InlineData("Put two +1/+1 counters on target creature you control. That creature can't block this turn.")]
    public void ASpellWithAConditionalRestrictionIsNotWrittenAsThisTurn(string line)
    {
        var writer = (IAbilitySourceWriter)Family;
        var spell = Family.DefineSpell(Family.Read(Row(line), line)!)!;
        writer.TryWriteSpell(spell, "Fixture").Should().NotBeNull();

        writer.TryWriteSpell(new SpellDef(spell.Targets, Lasting(spell.Effect)), "Fixture").Should().BeNull();
    }

    [Theory]
    [InlineData("{T}: Target creature can't block this turn.")]
    [InlineData("{2}: Target creature can't attack or block this turn.")]
    [InlineData("{1}, {T}: Target creature gets +1/+0 until end of turn and can't be blocked this turn.")]
    public void AnActivationWithAConditionalRestrictionIsNotCitedAsThisTurn(string line)
    {
        var row = Row(line);
        row.TypeLine = "Creature — Bird";
        var reading = Family.Read(row, line);
        reading.Should().NotBeNull();
        var writer = (IAbilitySourceWriter)Family;
        var frame = Family.Define(reading!)!.Value.OfType<ActivatedAbilityDef>().Single();
        writer.TryWriteAbility(frame, "Fixture").Should().NotBeNull();
        writer.TryPrintAbility(frame).Should().Be(line);

        var lasting = new ActivatedAbilityDef(frame.Costs, frame.Targets, Lasting(frame.Effect), frame.Timing, frame.FlavorWord);
        writer.TryWriteAbility(lasting, "Fixture").Should().BeNull();
        writer.TryPrintAbility(lasting).Should().BeNull();
    }

    [Fact]
    public void EveryConditionalRestrictionPrintsItsOwnDuration()
    {
        foreach (var (verb, restrictions) in new[]
                 {
                     ("can't attack", Seq.Of(CombatRestriction.CannotAttack)),
                     ("can't block", Seq.Of(CombatRestriction.CannotBlock)),
                     ("can't attack or block", Seq.Of(CombatRestriction.CannotAttack, CombatRestriction.CannotBlock)),
                 })
            Grammar.Engine.Start().Render(NodeKind.Effect,
                    new EffectDef.RestrictCombat(Affected.ThisObject.ThisCreature, restrictions, Remains))
                .Should().EndWith($" {verb} for as long as ~ remains on the battlefield");
    }

    [Fact]
    public void TheConditionalNodesWriteTheirOwnDefinition()
    {
        const string remains = "new DurationDef.Conditional(Seq.Of(new DurationCondition(DurationObject.Source, DurationState.OnBattlefield)))";
        var target = new Affected.Target(0);
        var both = Seq.Of(CombatRestriction.CannotAttack, CombatRestriction.CannotBlock);
        const string restrict = "new EffectDef.RestrictCombat(new Affected.Target(0), Seq.Of(CombatRestriction.CannotAttack, CombatRestriction.CannotBlock)";
        var writer = new DefinitionSourceWriter("Fixture");

        new EffectDef.LoseAllAbilities(target, Remains).SourceIn(writer)
            .Should().Be($"new EffectDef.LoseAllAbilities(new Affected.Target(0), {remains})");
        writer.Namespaces.Should().Contain("Majik.Core.Layers");
        new EffectDef.RestrictCombat(target, both, Remains).SourceIn(writer).Should().Be($"{restrict}, {remains})");
        writer.Namespaces.Should().Contain("Majik.Core.Effects");
        new EffectDef.RestrictCombat(target, both).SourceIn(writer).Should().Be($"{restrict})");
    }

    private static DurationDef.Conditional Remains => new(Seq.Of(
        new DurationCondition(DurationObject.Source, DurationState.OnBattlefield)));

    // "Can't be blocked" has no conditional form, so its lasting twin is "can't block".
    private static EffectDef Lasting(EffectDef effect) => effect switch
    {
        EffectDef.RestrictCombat r => new EffectDef.RestrictCombat(r.Who,
            r.Restrictions is [CombatRestriction.CannotBeBlocked] ? Seq.Of(CombatRestriction.CannotBlock) : r.Restrictions, Remains),
        EffectDef.Sequence s => new EffectDef.Sequence(new Seq<EffectDef>(s.Steps.Select(Lasting))),
        _ => effect,
    };

    private static CardEntity Row(string line) => new()
    {
        Name = "Fixture", TypeLine = "Sorcery", Layout = "normal", OracleText = line,
    };
}
