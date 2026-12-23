using FluentAssertions;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

/// <summary>The generated frames for targeted entry pumps, mana-only team pumps, and limited self pumps
/// (CR 603.3d, 602.5b, 613.4c, 514.2).</summary>
[Trait("NotAGuard", "unit tests of one family's writer")]
public sealed class PumpUntilEndOfTurnWriterTests
{
    private const string FixedPump = "{R}: This creature gets +1/+0 until end of turn.";
    private static readonly TargetSpec Creature = new(Selector.Permanents(ObjectFilter.Is(CardType.Creature)), 1, 1, new())
        { Description = "target creature" };

    private static TriggeredAbilityDef Pump(int power, int toughness, Affected? who = null, DurationDef? duration = null, params TargetSpec[] targets) =>
        new(new TriggerDef.EntersSelf(), new EffectDef.ModifyPt(who ?? new Affected.Target(0), new QuantityDef.Fixed(power),
            new QuantityDef.Fixed(toughness), duration ?? DurationDef.UntilEndOfTurn), Seq.Of(targets.Length == 0 ? [TargetSpec.CreaturePermanent] : targets));

    [Fact]
    public void KinsbaileSkirmisher_KeepsItsExactCreatureTarget_SlotAndDuration_AndRegeneratesItsCommittedFile()
    {
        var row = Pool("Kinsbaile Skirmisher");
        var generated = Written(row);
        generated.Definition.Faces[0].Abilities.Should().ContainSingle().Which.Should().Be(
            new TriggeredAbilityDef(new TriggerDef.EntersSelf(), new EffectDef.ModifyPt(new Affected.Target(0),
                new QuantityDef.Fixed(1), new QuantityDef.Fixed(1), DurationDef.UntilEndOfTurn), Seq.Of(Creature)));
        var committed = typeof(CardDefinition).Assembly.GetTypes().Single(t => DefinitionGenerator.CardOfGenerated(t) == row.Name);
        committed.GetProperty("Definition")!.GetValue(null).Should().Be(generated.Definition);

        var text = DefinitionSource.Write(generated);

        text.Should().NotContain(row.OracleText!).And.Contain("using Majik.Core.Layers;\nusing Majik.Core.Targeting;\n")
            .And.Contain("new EffectDef.ModifyPt(new Affected.Target(0), new QuantityDef.Fixed(1), new QuantityDef.Fixed(1), DurationDef.UntilEndOfTurn),\n"
                + "            Seq.Of(TargetSpec.CreaturePermanent)))");
    }

    [Fact]
    public void AZeroPump_IsWritten_AsItsOwnNumbers()
    {
        var text = DefinitionSource.Write(Hand(Pump(0, 2)));

        text.Should().Contain("new QuantityDef.Fixed(0), new QuantityDef.Fixed(2), DurationDef.UntilEndOfTurn)");
    }

    [Fact]
    public void ANegativePump_HasNoWriter()
    {
        var write = () => DefinitionSource.Write(Hand(Pump(-1, 1)));

        write.Should().Throw<NotSupportedException>();
    }

    [Fact]
    public void AnotherDuration_HasNoWriter()
    {
        var write = () => DefinitionSource.Write(Hand(Pump(1, 1, duration: new DurationDef.Conditional([new DurationCondition(DurationObject.Source, DurationState.OnBattlefield)]))));

        write.Should().Throw<NotSupportedException>();
    }

    [Fact]
    public void AnotherSelector_HasNoWriter_TheTargetIsSlotZeroOnly()
    {
        var write = () => DefinitionSource.Write(Hand(Pump(1, 1, who: new Affected.Target(1))));

        write.Should().Throw<NotSupportedException>();
    }

    [Fact]
    public void ADifferentTarget_HasNoWriter()
    {
        var other = new TargetSpec(Selector.Permanents(ObjectFilter.Is(CardType.Artifact)), 1, 1, new()) { Description = "target artifact" };

        var write = () => DefinitionSource.Write(Hand(Pump(1, 1, targets: other)));

        write.Should().Throw<NotSupportedException>();
    }

    [Theory]
    [InlineData("Plated Rootwalla", true)]
    [InlineData("Gerrard's Battle Cry", false)]
    public void ManaOnlyPump_RegeneratesTheCommittedDefinition(string name, bool limited)
    {
        var row = Pool(name);
        var generated = Written(row);
        var frame = generated.Definition.Faces[0].Abilities.Should().ContainSingle()
            .Which.Should().BeOfType<ActivatedAbilityDef>().Subject;
        frame.Targets.Should().BeEmpty();
        frame.Timing.OnceEachTurn.Should().Be(limited);
        var pump = frame.Effect.Should().BeOfType<EffectDef.ModifyPt>().Subject;
        pump.Duration.Should().Be(DurationDef.UntilEndOfTurn);
        pump.Who.GetType().Should().Be(limited ? typeof(Affected.ThisObject) : typeof(Affected.Each));
        var committed = typeof(CardDefinition).Assembly.GetTypes()
            .Single(t => DefinitionGenerator.CardOfGenerated(t) == name);
        committed.GetProperty("Definition")!.GetValue(null).Should().Be(generated.Definition);
        var text = DefinitionSource.Write(generated);
        text.Should().Contain("using Majik.Core.Layers;\n")
            .And.NotContain("using Majik.Core.Targeting;").And.NotContain(row.OracleText!);
        text.Should().Contain(limited ? "Affected.ThisObject.ThisCreature" : "EffectDef.ModifyPt.CreaturesYouControlUntilEndOfTurn");
        text.Contains("TimingDef.OncePerTurn", StringComparison.Ordinal).Should().Be(limited);
    }

    [Theory]
    [InlineData("Wolfsbane, Highland Hero", 9)]
    [InlineData("Kyodai, Soul of Kamigawa", 6)]
    public void AShortSelfReference_WritesTheCardNamePrefix(string name, int length)
    {
        var generated = Written(Pool(name));

        DefinitionSource.Write(generated).Should().Contain($"new Affected.ThisObject(CardName[..{length}])");
    }

    [Theory]
    [InlineData("Plated Rootwalla", true)]
    [InlineData("Gerrard's Battle Cry", false)]
    public void AChangedActivationTiming_IsWrittenOnlyWithItsRider(string name, bool limited)
    {
        var frame = (ActivatedAbilityDef)Written(Pool(name)).Definition.Faces[0].Abilities[0];
        var changed = new ActivatedAbilityDef(frame.Costs, frame.Targets, frame.Effect,
            limited ? TimingDef.Sorcery : TimingDef.OncePerTurn);

        // Not this family's line any more; pump-activation prints it, restriction and all (CR 602.5).
        AbilitySource.PrintedLine(changed, out _).Should()
            .EndWith(limited ? "Activate only as a sorcery." : "Activate only once each turn.");
    }

    [Theory]
    [InlineData("{2}", 1, 0, "This creature")]
    [InlineData("{1}{R}", 4, 0, "Zz Fixture Dragon")]
    [InlineData("{W/U}", 0, 1, "This creature")]
    [InlineData("{2}{G}", 2, 3, "Zz Fixture Dragon")]
    public void AnUnrestrictedSelfPumpWritesItsExactCostAndObject(string cost, int power, int toughness, string self)
    {
        const string name = "Zz Fixture Dragon";
        var printed = $"{cost}: {self} gets +{power}/+{toughness} until end of turn.";
        var card = Written(Row(name, "Creature — Dragon", printed));
        var reading = card.Lines.Should().ContainSingle().Which.Reading;
        var partition = toughness == 0 ? "fixed-self-power" : "fixed-self-toughness";
        reading.Parameters.Should().Be($"{partition};{power};{toughness};{cost}");
        var expected = new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.Mana(cost)), default,
            new EffectDef.ModifyPt(new Affected.ThisObject(self), new QuantityDef.Fixed(power), new QuantityDef.Fixed(toughness),
                DurationDef.UntilEndOfTurn), TimingDef.AnyTime);
        card.Definition.Faces[0].Abilities.Should().ContainSingle().Which.Should().Be(expected);
        var text = DefinitionSource.Write(card);
        text.Should().Contain($"static c => c.Mana(\"{cost}\")")
            .And.Contain($"new QuantityDef.Fixed({power}), new QuantityDef.Fixed({toughness}), DurationDef.UntilEndOfTurn)")
            .And.NotContain("TimingDef.OncePerTurn");
    }

    [Fact]
    public void AOnceEachTurnPowerPumpCanAlsoWriteItsUnrestrictedFrame()
    {
        var family = (IAbilitySourceWriter)new PumpUntilEndOfTurnFamily();
        var effect = new EffectDef.ModifyPt(Affected.ThisObject.ThisCreature,
            new QuantityDef.Fixed(2), new QuantityDef.Fixed(0), DurationDef.UntilEndOfTurn);
        var costs = Seq.Of<CostDef>(new CostDef.Mana("{R}"));
        family.TryPrintAbility(new ActivatedAbilityDef(costs, default, effect, TimingDef.AnyTime))
            .Should().Be("{R}: This creature gets +2/+0 until end of turn.");
        family.TryPrintAbility(new ActivatedAbilityDef(costs, default, effect, TimingDef.OncePerTurn))
            .Should().Be("{R}: This creature gets +2/+0 until end of turn. Activate only once each turn.");
    }

    [Fact]
    public void TheUnrestrictedPartitionReadsAnAdventurersFaceAloneAndLeavesConditionalPumpsUnclaimed()
    {
        var family = new PumpUntilEndOfTurnFamily();
        var omen = Pool("Stormshriek Feral // Flush Out");
        var pump = PrintedLines.Of(omen).Single(line => line.Text.Contains("gets +1/+0", StringComparison.Ordinal));
        // CR 720.2b. The front face is read as the creature card it is; the line without its face names no line.
        family.Read(omen, pump.RecordText).Should().NotBeNull();
        family.Read(omen, pump.Text).Should().BeNull();
        var leveler = Pool("Kargan Dragonlord");
        PrintedLines.Of(leveler).Where(line => line.Text.Contains("gets +1/+0", StringComparison.Ordinal))
            .Should().NotBeEmpty().And.OnlyContain(line => family.Read(leveler, line.RecordText) == null);
    }

    [Theory]
    [InlineData("STATION 2\n{0}")]
    [InlineData("3+ | Flying\n{0}")]
    [InlineData("{0}\nSTATION 2\n{0}")]
    [InlineData("{0}\n3+ | Flying\n{0}")]
    [InlineData("Solved — {0}")]
    [InlineData("It has \"{0}\"")]
    [InlineData("{0} Activate only as a sorcery.")]
    [InlineData("Flying")]
    public void FixedSelfPumpsRequireAnUnconditionalPrintedOccurrence(string oracle)
    {
        var family = new PumpUntilEndOfTurnFamily();
        foreach (var pump in new[] { FixedPump, FixedPump.Replace("/+0", "/+2", StringComparison.Ordinal) })
        {
            var card = Row("Fixture", text: string.Format(oracle, pump));
            family.Read(card, pump).Should().BeNull();
            var citation = family.Cite(family.Read(Row("Fixture", text: pump), pump)!);
            family.Uncite(citation, card).Should().BeNull();
        }
    }

    [Theory]
    [InlineData("\"", "\"", false)]
    [InlineData("\"", "\"", true)]
    [InlineData("“", "”", false)]
    [InlineData("“", "”", true)]
    public void AQuotedDuplicateIsAmbiguousWithoutTheOwnedOccurrence(string open, string close, bool quotedFirst)
    {
        var family = new PumpUntilEndOfTurnFamily();
        var grant = $"Other creatures you control have {open}{FixedPump}{close}";
        var row = Row("Fixture", text: quotedFirst ? $"{grant}\n{FixedPump}" : $"{FixedPump}\n{grant}");
        var owned = PrintedLines.Of(row).Single(line => line.Text == FixedPump);
        var reading = family.Read(row, owned).Should().BeOfType<LineReading>().Which;
        var citation = family.Cite(reading);

        family.Read(row, FixedPump).Should().BeNull();
        family.Uncite(citation, row).Should().BeNull();
        family.Uncite(citation, row, owned).Should().Be(reading);
        PumpUntilEndOfTurnFamily.ReadFrame(row, owned).Should().Be(family.Define(reading)!.Value.Single());
        PumpUntilEndOfTurnFamily.ReadFrame(row, owned with { }).Should().BeNull();
    }

    [Theory]
    [InlineData("STATION 2")]
    [InlineData("3+ | Flying")]
    public void ASeparateStationAbilityDoesNotScopeAnEarlierPump(string station)
    {
        new PumpUntilEndOfTurnFamily().Read(Row("Fixture", text: $"{FixedPump}\n{station}\nFlying"), FixedPump)
            .Should().NotBeNull();
    }

    [Theory]
    [InlineData("Glorious Charge", "spell-team", 1, 1, null)]
    [InlineData("Awaken the Bear", "spell-trample", 3, 3, "Trample")]
    [InlineData("Kindled Fury", "spell-first-strike", 1, 0, "First strike")]
    [InlineData("Mighty Leap", "spell-grant", 2, 2, "Flying")]
    public void SpellPump_RegeneratesItsExactFrame(string name, string partition, int p, int t, string? keyword)
    {
        var row = Pool(name);
        var generated = Written(row);
        var line = generated.Lines.Should().ContainSingle().Which;
        line.Reading.Parameters.Split(';')[0].Should().Be(partition);
        var expected = keyword is null
            ? new SpellDef(default, EffectDef.ModifyPt.CreaturesYouControlUntilEndOfTurn(p, t))
            : new SpellDef(Seq.Of(TargetSpec.CreaturePermanent), new EffectDef.Sequence(Seq.Of<EffectDef>(
                new EffectDef.ModifyPt(new Affected.Target(0), new QuantityDef.Fixed(p), new QuantityDef.Fixed(t), DurationDef.UntilEndOfTurn),
                EffectDef.Grant(new Affected.Target(0), keyword))));
        line.Spell.Should().Be(expected);
        generated.Definition.Faces[0].Spell.Should().Be(expected);
        var committed = typeof(CardDefinition).Assembly.GetTypes().Single(type => DefinitionGenerator.CardOfGenerated(type) == name);
        committed.GetProperty("Definition")!.GetValue(null).Should().Be(generated.Definition);
        DefinitionSource.Write(generated).Should().Contain(".Spell(").And.NotContain(row.OracleText!);
    }

    [Theory]
    [InlineData("Target creature gets +1/+0 and gains flying and first strike until end of turn.")]
    [InlineData("Target creature gets +1/+0 and gains your choice of deathtouch or lifelink until end of turn.")]
    [InlineData("Target creature gets +1/+0 and gains protection from red until end of turn.")]
    [InlineData("Target creature you control gets +1/+0 and gains flying until end of turn.")]
    [InlineData("Target creature gets +01/+0 and gains flying until end of turn.")]
    [InlineData("Target creature gets +1/-0 and gains flying until end of turn.")]
    [InlineData("Target creature gets +X/+0 and gains flying until end of turn.")]
    [InlineData("Target creature gets +1/+0 and gains flying until your next turn.")]
    [InlineData("Other creatures you control get +1/+1 until end of turn.")]
    [InlineData("Creatures you control get +1/+1 until end of turn. Draw a card.")]
    public void ASpellOutsideTheFrameIsNotRead(string line)
    {
        var row = Row("Zz Pump Spell", "Instant", line);
        new PumpUntilEndOfTurnFamily().Read(row, line).Should().BeNull();
    }

    [Theory]
    [InlineData("Glorious Charge")]
    [InlineData("Awaken the Bear")]
    [InlineData("Kindled Fury")]
    [InlineData("Mighty Leap")]
    public void ASpellCitationStandsForItsReadingWithoutTheCard(string name)
    {
        var family = new PumpUntilEndOfTurnFamily();
        var reading = Written(Pool(name)).Lines.Single().Reading;
        family.Uncite($"family:{reading.Family}({reading.Parameters})").Should().Be(reading);
    }

    [Theory]
    [InlineData("Draw a card.")]
    [InlineData("Target creature gets +1/+1 and gains trample until end of turn.")]
    public void TwoSpellInstructionsCannotReplaceOneAnother(string after)
    {
        Refused(Row("Zz Pump Spell", "Sorcery", "Creatures you control get +1/+1 until end of turn.\n" + after))
            .Should().ContainSingle(reason => reason.Contains("line 2: a second spell ability", StringComparison.Ordinal));
    }

    [Fact]
    public void TheSpellWriterRequiresTheEntireFrame()
    {
        var spell = Written(Pool("Awaken the Bear")).Definition.Faces[0].Spell!;
        var steps = ((EffectDef.Sequence)spell.Effect).Steps;
        var writer = (IAbilitySourceWriter)new PumpUntilEndOfTurnFamily();
        var switched = new EffectDef.Sequence(Seq.Of(steps[1], steps[0]));
        var otherSlot = new EffectDef.Sequence(Seq.Of(steps[0], EffectDef.Grant(new Affected.Target(1), "Trample")));
        var otherDuration = new EffectDef.Sequence(Seq.Of(steps[0], new EffectDef.GrantKeywords(new Affected.Target(0),
            Seq.Of(new AbilityDef.Keyword("Trample")), new DurationDef.Conditional([new DurationCondition(DurationObject.Source, DurationState.OnBattlefield)]))));
        var wrongFrames = new[]
        {
            new SpellDef(spell.Targets, switched),
            new SpellDef(spell.Targets, otherSlot),
            new SpellDef(spell.Targets, otherDuration),
            new SpellDef(default, spell.Effect),
            new SpellDef(Seq.Of(TargetSpec.CreaturePermanent, TargetSpec.CreaturePermanent), spell.Effect),
        };
        foreach (var wrong in wrongFrames) writer.TryWriteSpell(wrong, "Fixture").Should().BeNull();
    }
}
