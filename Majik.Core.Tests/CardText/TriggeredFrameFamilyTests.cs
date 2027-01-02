using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardText;

/// <summary>
/// #6296 — the one triggered frame, "When/Whenever/At [event], [effect]." (CR 603.1): the grammar reads it whole, renders it
/// back as printed and refuses a line with any word the records do not carry.
/// </summary>
[Trait("NotAGuard", "unit tests of one frame family's reader")]
public sealed class TriggeredFrameFamilyTests
{
    private const string RecipientDamage = "Whenever this creature is dealt damage, draw a card.";
    private const string Enrage = "Enrage \u2014 " + RecipientDamage;
    private const string QualifiedAttack = "Whenever this creature attacks while you don't control another Dinosaur";
    private const string StunLine = QualifiedAttack + ", put a stun counter on it.";
    private const string EntryCounterHaste = "Whenever another nontoken creature you control enters, "
        + "put a +1/+1 counter on it. It gains haste until end of turn.";
    private const string EntryReveal = "When this creature enters, reveal cards from the top of your library "
        + "until you reveal a land card. Put that card onto the battlefield tapped and the rest on the bottom of your library in a random order.";

    private static CardEntity Creature(string name = "Zz Fixture Warden", string type = "Creature — Bird", string? oracle = null) =>
        new() { Name = name, TypeLine = type, OracleText = oracle };

    private static TriggeredAbilityDef? Read(string line, CardEntity? card = null) =>
        Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(line, card ?? Creature(), out _);

    private static string Render(TriggeredAbilityDef frame)
    {
        var session = Grammar.Engine.Start();
        session.UseTargets([.. frame.Targets]);
        return session.Render(NodeKind.Ability, frame);
    }

    private const string AtarkaLine = "Whenever a Dragon you control attacks, it gains double strike until end of turn.";

    [Fact]
    public void AReturnBatchReadsAndWritesItsTurnLimit()
    {
        const string line = "Whenever one or more noncreature permanents are returned to hand, draw a card. "
            + "This ability triggers only once each turn.";
        var frame = Assert.IsType<TriggeredAbilityDef>(Read(line));
        Assert.True(frame.OnceEachTurn);
        Assert.Equal(line, Render(frame));
    }

    [Theory]
    [InlineData("When this creature enters, draw a card.")]
    [InlineData("When this creature leaves the battlefield, each player draws cards equal to the amount of damage dealt to this creature this turn by sources they controlled.")]
    public void AnEventWithoutARiderProofDoesNotReadTheLineWithoutItsLimit(string line)
    {
        Assert.NotNull(Read(line));
        Assert.Null(Read(line + " This ability triggers only once each turn."));
    }

    [Fact]
    public void AnUnfilteredControllerCastCanPutAnOptionalCounterOnTheSource()
    {
        const string line = "Whenever you cast a spell, you may put a +1/+1 counter on this creature.";
        var frame = Read(line).Should().BeOfType<TriggeredAbilityDef>().Which;
        frame.Effect.Should().Be(new EffectDef.PutCounters(new Affected.ThisObject("this creature"), CounterType.PlusOnePlusOne, 1));
        frame.Optional.Should().BeTrue();
        Render(frame).Should().Be(line);
    }

    [Fact]
    public void AnUnfilteredControllerCastDoesNotSupplyXToASourceCounter()
    {
        const string line = "Whenever you cast a spell, you may put X +1/+1 counters on this creature.";
        Read(line).Should().BeNull();
        new TriggeredLineFamily().Read(Creature(oracle: line), line).Should().BeNull();
    }

    [Fact]
    public void AtarkaReadsAndWritesOneDeclaredAttackersUntargetedGrant()
    {
        var row = Creature("Atarka, World Render", "Legendary Creature — Dragon", AtarkaLine);
        var family = new TriggeredLineFamily();
        var reading = family.Read(row, AtarkaLine).Should().BeOfType<LineReading>().Which;
        reading.Parameters.Should().StartWith(WatchedEventPartition.Name + ";");
        family.TryRender(reading).Should().Be(AtarkaLine);
        family.Uncite(family.Cite(reading), row).Should().Be(reading);
        OracleTriggeredAbilityBinder.InstallsFrame(row, AtarkaLine).Should().BeTrue();

        var frame = family.Define(reading)!.Value.Should().ContainSingle().Which.Should().BeOfType<TriggeredAbilityDef>().Which;
        frame.When.Should().Be(new TriggerDef.ObjectAttacks(ObjectFilter.Is(CardSubtype.Dragon)));
        frame.Effect.Should().Be(new EffectDef.GrantKeywords(new Affected.TriggeringPermanent(),
            Seq.Of(new AbilityDef.Keyword("Double strike")), DurationDef.UntilEndOfTurn));
        frame.Targets.Should().BeEmpty();
        ((IAbilitySourceWriter)family).TryWriteAbility(frame, row.Name).Should().NotBeNull();
    }

    [Fact]
    public void WatchedAttackProofRejectsAChangedFunctionalZoneOrEntryChoice()
    {
        var row = Creature("Atarka, World Render", "Legendary Creature — Dragon", AtarkaLine);
        var family = new TriggeredLineFamily();
        var reading = Assert.IsType<LineReading>(family.Read(row, AtarkaLine));
        var frame = Assert.IsType<TriggeredAbilityDef>(Assert.Single(family.Define(reading)!.Value));
        var partition = new WatchedEventPartition();
        Assert.True(partition.Accepts(frame));

        foreach (var changed in new[]
        {
            frame with { FunctionsIn = ZoneType.Graveyard },
            frame with { RequiredAnchor = EntryAnchor.Dragons },
        })
        {
            Assert.False(partition.Accepts(changed));
            Assert.Null(((IAbilitySourceWriter)family).TryWriteAbility(changed, row.Name));
        }
    }

    [Theory]
    [InlineData(RecipientDamage)]
    [InlineData(Enrage)]
    public void RecipientDamageRoundTripsAsOneOwnedFrame(string line)
    {
        var row = Creature();
        row.OracleText = line;
        var family = new TriggeredLineFamily();
        var reading = family.Read(row, line).Should().BeOfType<LineReading>().Which;
        var frame = family.Define(reading)!.Value.Should().ContainSingle().Which.Should().BeOfType<TriggeredAbilityDef>().Which;

        frame.When.Should().Be(new TriggerDef.DamageReceivedSelf("this creature"));
        frame.Effect.Should().Be(new EffectDef.Draw(new QuantityDef.Fixed(1)));
        Render(frame).Should().Be(line);
        ((IAbilitySourceWriter)family).TryWriteAbility(frame, row.Name).Should().NotBeNull();
    }

    [Theory]
    [InlineData("a Dragon", "a Bird")]
    [InlineData("a Dragon", "another Dragon")]
    [InlineData("you control", "an opponent controls")]
    [InlineData("it gains", "target creature gains")]
    [InlineData("double strike", "first strike")]
    [InlineData("it gains", "if you control a Dragon, it gains")]
    public void AttackerKeywordGrantsKeepTheirWholeWording(string original, string replacement)
    {
        var line = AtarkaLine.Replace(original, replacement, StringComparison.Ordinal);
        var row = Creature(oracle: line);
        var family = new TriggeredLineFamily();
        var reading = Assert.IsType<LineReading>(family.Read(row, line));
        var frame = Assert.IsType<TriggeredAbilityDef>(Assert.Single(family.Define(reading)!.Value));

        Assert.IsType<TriggerDef.ObjectAttacks>(frame.When);
        Assert.IsType<EffectDef.GrantKeywords>(frame.Effect);
        Assert.Equal(line, Render(frame));
        Assert.True(OracleTriggeredAbilityBinder.InstallsFrame(row, line));
    }

    [Theory]
    [InlineData("end of turn", "end of combat")]
    [InlineData("it gains", "if you won the last game, it gains")]
    public void UnsupportedAttackGrantHasNoWholeLineClaim(string original, string replacement)
    {
        var line = AtarkaLine.Replace(original, replacement, StringComparison.Ordinal);
        var row = Creature(oracle: line);
        new TriggeredLineFamily().Read(row, line).Should().BeNull();
        OracleTriggeredAbilityBinder.InstallsFrame(row, line).Should().BeFalse();
    }

    [Theory]
    [InlineData("Equipped creature has “Flying\n", "\nTrample.”")]
    [InlineData("Station\n8+ | Flying\n", "")]
    [InlineData("Choose one —\n• ", "\n• Draw a card.")]
    public void AtarkaGrantRequiresAnOwnedUnconditionalParagraph(string prefix, string suffix)
    {
        var row = Creature(oracle: prefix + AtarkaLine + suffix);
        var family = new TriggeredLineFamily();
        var original = family.Read(Creature(oracle: AtarkaLine), AtarkaLine)!;

        family.Read(row, AtarkaLine).Should().BeNull();
        family.Uncite(family.Cite(original), row).Should().BeNull();
        OracleTriggeredAbilityBinder.InstallsFrame(row, AtarkaLine).Should().BeFalse();
    }

    [Theory]
    [InlineData("Haste", false)]
    [InlineData("Station\n8+ | Flying\n" + Enrage, true)]
    [InlineData("Equipped creature has \u201cFlying\n" + Enrage + "\nTrample.\u201d", true)]
    [InlineData("Choose one \u2014\n\u2022 " + Enrage, true)]
    public void RecipientDamageProofRequiresItsOwnCompleteParagraph(string oracle, bool hasScopedMatch)
    {
        var own = Creature();
        own.OracleText = Enrage;
        var row = Creature();
        row.OracleText = oracle;
        var family = new TriggeredLineFamily();

        var occurrences = PrintedLines.Of(row)
            .Where(line => line.Parts.Any(part => part.Text.EndsWith(Enrage, StringComparison.Ordinal))).ToArray();
        occurrences.Should().HaveCount(hasScopedMatch ? 1 : 0);
        foreach (var occurrence in occurrences) family.Read(row, occurrence).Should().BeNull();
        family.Read(row, Enrage).Should().BeNull();
        family.Uncite(family.Cite(family.Read(own, Enrage)!), row).Should().BeNull();
        OracleTriggeredAbilityBinder.InstallsFrame(row, Enrage).Should().BeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheBinderInstallsOneRealRecipientTriggerBesideAnIdenticalQuotedLine(bool quotedFirst)
    {
        const string quoted = "Equipped creature has \u201cFlying\n" + Enrage + "\nTrample.\u201d";
        var row = Creature(oracle: quotedFirst ? quoted + "\n" + Enrage : Enrage + "\n" + quoted);
        var family = new TriggeredLineFamily();
        var occurrences = PrintedLines.Of(row).Where(line => line.Text == Enrage).ToArray();
        occurrences.Should().HaveCount(2);
        family.Read(row, Enrage).Should().BeNull();
        occurrences.Count(line => family.Read(row, line) is not null).Should().Be(1);

        using var game = new TestGame();
        var source = game.Place(game.Alice, "Grizzly Bears");
        var installed = OracleTriggeredAbilityBinder.Bind(source, row).Should().ContainSingle().Which;
        var program = installed.Program.Should().BeOfType<TriggerProgram.FrameProgram>().Which;
        program.Frame.When.Should().Be(new TriggerDef.DamageReceivedSelf("this creature"));
    }

    private const string FilteredCast = "Whenever you cast a noncreature or Dragon spell";
    private const string WhelpLine = FilteredCast + ", this creature deals 1 damage to each opponent.";

    [Theory]
    [InlineData("Legendary Artifact", "Whenever you cast a creature spell, you may discard a card. If you do, draw a card.", 1)]
    [InlineData("Enchantment", "When this enchantment enters, you may discard a card. If you do, draw two cards.", 2)]
    [InlineData("Enchantment", "When this enchantment enters, you may discard a card. If you do, draw a card.", 1)]
    public void TheOptionalDiscardClauseReadsBackAsOneResolutionPayment(string type, string line, int count)
    {
        var row = Creature(type: type, oracle: line);
        var frame = Assert.IsType<TriggeredAbilityDef>(Read(line, row));
        frame.Optional.Should().BeFalse();
        frame.Targets.Should().BeEmpty();
        frame.Effect.Should().Be(new EffectDef.OptionalDiscardDraw(new EffectDef.Draw(QuantityDef.Of(count))));
        Render(frame).Should().Be(line);

        var family = new TriggeredLineFamily();
        var reading = family.Read(row, line).Should().BeOfType<LineReading>().Which;
        family.Uncite(family.Cite(reading), row).Should().Be(reading);
        OracleTriggeredAbilityBinder.InstallsFrame(row, line).Should().BeTrue();
        using var game = new TestGame();
        Permanent source = count == 1 ? new Artifact(row.Name, "") : new Enchantment(row.Name, "");
        game.Place(game.Alice, source);
        var installed = Assert.Single(OracleTriggeredAbilityBinder.Bind(source, row, game.Alice));
        source.AddAbility(installed);
        OptionalTriggerBinder.Bind(source, line).Should().Be(0);
        installed.OptionalPrompt.Should().BeNull();
        var quoted = Creature(type: type, oracle: "Equipped creature has “Flying\n" + line + "\nTrample.”");
        family.Read(quoted, line).Should().BeNull();
        OracleTriggeredAbilityBinder.InstallsFrame(quoted, line).Should().BeFalse();
    }

    [Theory]
    [InlineData("Whenever you cast a creature spell, discard a card. If you do, draw a card.")]
    [InlineData("Whenever you cast a creature spell, you may discard a card, then draw a card.")]
    [InlineData("When this enchantment enters, you may discard two cards. If you do, draw two cards.")]
    [InlineData("When this enchantment enters, you may discard a card. If you do, draw three cards.")]
    [InlineData("When this enchantment enters, you may discard a card. If you do, draw two cards. You gain 1 life.")]
    [InlineData("Whenever you cast a red creature spell, you may discard a card. If you do, draw a card.")]
    [InlineData("Whenever you cast an artifact spell, you may discard a card. If you do, draw a card.")]
    [InlineData("Whenever you cast a creature spell, you may discard a card. If you do, draw two cards.")]
    public void TheOptionalDiscardReaderRefusesUnsupportedClauses(string line)
    {
        var row = Creature(type: "Enchantment", oracle: line);
        Read(line, row).Should().BeNull();
        new TriggeredLineFamily().Read(row, line).Should().BeNull();

        using var game = new TestGame();
        var source = new Enchantment(row.Name, "");
        game.Place(game.Alice, source);
        OracleTriggeredAbilityBinder.Bind(source, row, game.Alice).Should().BeEmpty();
    }

    [Fact]
    public void AnOptionalDiscardWithASecondMayOrInAnotherZoneIsNotWritten()
    {
        var payment = new EffectDef.OptionalDiscardDraw(new EffectDef.Draw(QuantityDef.Of(1)));
        var when = new TriggerDef.SpellCast(TriggerPlayer.You, new CostSpellFilter.Type(CardType.Creature));
        var valid = new TriggeredAbilityDef(when, payment);
        var writer = (IAbilitySourceWriter)new TriggeredLineFamily();
        writer.TryWriteAbility(valid, "Payment Fixture").Should().NotBeNull();

        foreach (var mismatch in new[] { valid with { Optional = true }, valid with { FunctionsIn = ZoneType.Graveyard } })
            writer.TryWriteAbility(mismatch, "Payment Fixture").Should().BeNull();
    }

    [Fact]
    public void WhelpReadsAndWritesTheExactTypedFilterAndFixedDamage()
    {
        var row = Creature(type: "Creature — Dragon", oracle: WhelpLine);
        var family = new TriggeredLineFamily();
        var reading = family.Read(row, WhelpLine).Should().BeOfType<LineReading>().Which;
        reading.Parameters.Should().StartWith(TriggeredLineFamily.FilteredCastOpponentDamage + ";");
        family.TryRender(reading).Should().Be(WhelpLine);
        family.Uncite(family.Cite(reading), row).Should().Be(reading);
        OracleTriggeredAbilityBinder.InstallsFrame(row, WhelpLine).Should().BeTrue();

        var frame = family.Define(reading)!.Value.Should().ContainSingle().Which.Should().BeOfType<TriggeredAbilityDef>().Which;
        frame.When.Should().Be(new TriggerDef.SpellCast(TriggerPlayer.You,
            new CostSpellFilter.Either(new CostSpellFilter.Except(new CostSpellFilter.Type(CardType.Creature)),
                new CostSpellFilter.Subtype(CardSubtype.Dragon), UsesAnd: false)));
        frame.Effect.Should().Be(new EffectDef.DealDamage(DamagedPlayers.Opponents, QuantityDef.Of(1))
        {
            PrintedSource = "this creature",
        });
        frame.Targets.Should().BeEmpty();
        ((IAbilitySourceWriter)family).TryWriteAbility(frame, row.Name).Should().NotBeNull();
    }

    [Fact]
    public void TheProductClaimsTheOpponentVersionOfWhelpsTrigger()
    {
        const string line = "Whenever an opponent casts a noncreature or Dragon spell, this creature deals 1 damage to each opponent.";
        var row = Creature(oracle: line);
        var reading = new TriggeredLineFamily().Read(row, line);
        reading.Should().NotBeNull();
        reading!.Parameters.Should().StartWith(WatchedEventPartition.Name + ";");
    }

    [Theory]
    [InlineData("Whenever you cast a noncreature and Dragon spell, this creature deals 1 damage to each opponent.")]
    [InlineData(FilteredCast + ", this creature deals 1 damage to each player.")]
    [InlineData(FilteredCast + ", this creature deals 1 damage to each player. Draw a card.")]
    public void WhelpReaderRefusesOtherFrames(string line)
    {
        Read(line).Should().BeNull();
        var row = Creature(oracle: line);
        new TriggeredLineFamily().Read(row, line).Should().BeNull();
        OracleTriggeredAbilityBinder.InstallsFrame(row, line).Should().BeFalse();
    }

    [Theory]
    [InlineData("Equipped creature has \u201cFlying\n", "\nTrample.\u201d")]
    [InlineData("Choose one —\n• ", "\n• Draw a card.")]
    [InlineData("Station\n8+ | Flying\n", "")]
    public void WhelpRequiresAnOwnedPrintedParagraph(string prefix, string suffix)
    {
        var row = Creature(oracle: prefix + WhelpLine + suffix);
        var family = new TriggeredLineFamily();
        var original = family.Read(Creature(oracle: WhelpLine), WhelpLine)!;

        family.Read(row, WhelpLine).Should().BeNull();
        family.Uncite(family.Cite(original), row).Should().BeNull();
        OracleTriggeredAbilityBinder.InstallsFrame(row, WhelpLine).Should().BeFalse();
    }

    private const string NogiLine = "Whenever Nogi attacks, if you control three or more Dragons, "
        + "until end of turn, Nogi becomes a Dragon with base power and toughness 5/5 and gains flying.";

    [Fact]
    public void NogiReadsAndWritesItsInterveningConditionAndExactForm()
    {
        var row = Creature("Nogi, Draco-Zealot", "Legendary Creature — Kobold Shaman", NogiLine);
        var family = new TriggeredLineFamily();
        var reading = family.Read(row, NogiLine).Should().BeOfType<LineReading>().Which;
        reading.Parameters.Should().StartWith(InterveningAttackFormPartition.Name + ";");
        family.TryRender(reading).Should().Be(NogiLine);
        family.Uncite(family.Cite(reading), row).Should().Be(reading);
        OracleTriggeredAbilityBinder.InstallsFrame(row, NogiLine).Should().BeTrue();

        var frame = family.Define(reading)!.Value.Should().ContainSingle().Which.Should().BeOfType<TriggeredAbilityDef>().Which;
        frame.When.Should().Be(new TriggerDef.AttacksSelf("Nogi"));
        frame.If.Should().Be(new ConditionDef.YouControlAtLeast(3, ObjectFilter.Is(CardSubtype.Dragon)));
        frame.Effect.Should().Be(new EffectDef.BecomeForm("Nogi")
        {
            Subtypes = Seq.Of(CardSubtype.Dragon), Power = new QuantityDef.Fixed(5), Toughness = new QuantityDef.Fixed(5), Keywords = Seq.Of("Flying"), UntilEndOfTurn = true,
        });
        frame.Targets.Should().BeEmpty();
        ((IAbilitySourceWriter)family).TryWriteAbility(frame, row.Name).Should().NotBeNull();
    }

    [Theory]
    [InlineData("three or more Dragons", "two or more Dragons")]
    [InlineData("three or more Dragons", "three or more Birds")]
    [InlineData("if you control three or more Dragons, ", "if you control at least, ")]
    [InlineData("attacks, if you control", "attacks while you control")]
    [InlineData("Nogi becomes", "this creature becomes")]
    [InlineData("Nogi becomes", "target creature becomes")]
    [InlineData("becomes a Dragon", "becomes a Dragon instant")]
    [InlineData("5/5", "6/5")]
    [InlineData("gains flying", "gains trample")]
    [InlineData("until end of turn", "until end of combat")]
    public void NogiReaderDoesNotWidenThePrintedClaim(string original, string replacement)
    {
        var line = NogiLine.Replace(original, replacement, StringComparison.Ordinal);
        var row = Creature("Nogi, Draco-Zealot", "Legendary Creature — Kobold Shaman", line);
        Read(line, row).Should().BeNull();
        new TriggeredLineFamily().Read(row, line).Should().BeNull();
        OracleTriggeredAbilityBinder.InstallsFrame(row, line).Should().BeFalse();
    }

    [Theory]
    [InlineData("becomes a Dragon", "becomes a Dragon creature", true)]
    [InlineData("if you control three or more Dragons, ", "", false)]
    public void SourceFormsAlsoReadWithAnExplicitCreatureTypeOrWithoutACondition(string old, string replacement, bool conditional)
    {
        var line = NogiLine.Replace(old, replacement, StringComparison.Ordinal);
        var row = Creature("Nogi, Draco-Zealot", "Legendary Creature — Kobold Shaman", line);
        var frame = Read(line, row).Should().BeOfType<TriggeredAbilityDef>().Which;
        (frame.If is not null).Should().Be(conditional);
        frame.Targets.Should().BeEmpty();
        frame.Effect.Should().BeOfType<EffectDef.BecomeForm>().Which.Type.Should()
            .Be(conditional ? CardType.Creature : null);
    }

    [Theory]
    [InlineData("Equipped creature has “Flying\n", "\nTrample.”")]
    [InlineData("Station\n8+ | Flying\n", "")]
    [InlineData("Choose one —\n• ", "\n• Draw a card.")]
    public void NogiFrameRequiresAnOwnedUnconditionalParagraph(string before, string after)
    {
        var row = Creature("Nogi, Draco-Zealot", "Legendary Creature — Kobold Shaman", before + NogiLine + after);
        var family = new TriggeredLineFamily();
        var reading = family.Read(Creature(row.Name, row.TypeLine!, NogiLine), NogiLine)!;

        family.Read(row, NogiLine).Should().BeNull();
        family.Uncite(family.Cite(reading), row).Should().BeNull();
        OracleTriggeredAbilityBinder.InstallsFrame(row, NogiLine).Should().BeFalse();
    }

    [Fact]
    public void PackleaderReadsAndRendersTheCompleteOptionalDraw()
    {
        const string line = "Whenever another creature you control with power 3 or greater enters, you may draw a card.";
        var frame = Read(line);

        frame.Should().NotBeNull();
        frame!.Effect.Should().Be(new EffectDef.Draw(new QuantityDef.Fixed(1)));
        Render(frame).Should().Be(line);
    }

    [Fact]
    public void OrderedCounterAndHasteReadAndWriteTwoInstructionsForTheSameEntrant()
    {
        var row = Creature(type: "Creature — Bear", oracle: EntryCounterHaste);
        var frame = Read(EntryCounterHaste, row).Should().BeOfType<TriggeredAbilityDef>().Which;
        var recipient = new Affected.TriggeringPermanent();
        frame.When.Should().Be(new TriggerDef.ObjectEnters(TriggerPlayer.You, ObjectFilter.Is(CardType.Creature) & !ObjectFilter.Token,
            Another: true));
        frame.Effect.Should().Be(new EffectDef.Sequence(Seq.Of<EffectDef>(
            new EffectDef.PutCounters(recipient, CounterType.PlusOnePlusOne, 1),
            new EffectDef.GrantKeywords(recipient, Seq.Of(new AbilityDef.Keyword("Haste")), DurationDef.UntilEndOfTurn))));
        frame.Targets.Should().BeEmpty();
        Render(frame).Should().Be(EntryCounterHaste);
        var family = new TriggeredLineFamily();
        var reading = family.Read(row, EntryCounterHaste).Should().BeOfType<LineReading>().Which;
        family.Uncite(family.Cite(reading), row).Should().Be(reading);
        ((IAbilitySourceWriter)family).TryWriteAbility(frame, row.Name).Should().NotBeNull();
        OracleTriggeredAbilityBinder.InstallsFrame(row, PrintedLines.Of(row)[1]).Should().BeTrue();
        var quoted = Creature(type: "Creature — Bear", oracle: "Equipped creature has “Flying\n" + EntryCounterHaste + "”");
        OracleTriggeredAbilityBinder.InstallsFrame(quoted, EntryCounterHaste).Should().BeFalse();
    }

    [Theory]
    [InlineData("another nontoken creature you control", "another token creature you control")]
    [InlineData("another nontoken creature you control", "a nontoken creature you control")]
    [InlineData("another nontoken creature you control", "another nontoken creature an opponent controls")]
    [InlineData("on it", "on two target creatures")]
    [InlineData("a +1/+1 counter", "two +1/+1 counters")]
    [InlineData("a +1/+1 counter", "a -1/-1 counter")]
    [InlineData("It gains haste until end of turn.", "It gains trample until end of turn.")]
    [InlineData("It gains haste until end of turn.", "")]
    [InlineData("It gains haste until end of turn.", "It gains haste until end of turn. Draw a card.")]
    [InlineData("put a", "you may put a")]
    public void SimilarEntryWordingIsOutsideTheCounterAndHasteProof(string original, string changed)
    {
        var line = EntryCounterHaste.Replace(original, changed, StringComparison.Ordinal).TrimEnd();
        var row = Creature(type: "Creature — Bear", oracle: line);
        new TriggeredLineFamily().Read(row, line).Should().BeNull();
    }

    [Fact]
    public void TheFirstLandEffectHasOneOwnedEntryFrameAndNoTargets()
    {
        var row = Creature(type: "Creature — Frog Scout", oracle: EntryReveal);
        var family = new TriggeredLineFamily();
        var line = PrintedLines.Of(row)[1];
        var reading = family.Read(row, line).Should().BeOfType<LineReading>().Which;
        var ability = family.Define(reading)!.Value.Single().Should().BeOfType<TriggeredAbilityDef>().Which;
        ability.When.Should().Be(new TriggerDef.EntersSelf("this creature"));
        ability.Effect.Should().Be(new EffectDef.RevealFirstLandTapped());
        ability.Targets.Should().BeEmpty();
        Render(ability).Should().Be(EntryReveal);
        family.Uncite(family.Cite(reading), row).Should().Be(reading);
        ((IAbilitySourceWriter)family).TryWriteAbility(ability, row.Name).Should().NotBeNull();
        OracleTriggeredAbilityBinder.InstallsFrame(row, line).Should().BeTrue();
    }

    [Fact]
    public void TheRegaliasRevealHasOneOwnedAttackFrame()
    {
        var row = EmbeddedCardRepository.Shared.GetByName("The Regalia")!;
        var line = Assert.Single(PrintedLines.Of(row), line => line.Text.Contains("reveal cards", StringComparison.Ordinal));
        var family = new TriggeredLineFamily();
        var reading = Assert.IsType<LineReading>(family.Read(row, line));
        var frame = Assert.IsType<TriggeredAbilityDef>(Assert.Single(family.Define(reading)!.Value));
        Assert.Equal(new TriggerDef.AttacksSelf("The Regalia"), frame.When);
        Assert.IsType<EffectDef.RevealFirstLandTapped>(frame.Effect);
        var owner = Assert.IsType<WatchedEventPartition>(TriggeredLinePartition.OwnerOf(frame));
        Assert.True(owner.Accepts(frame));
        Assert.IsType<AttackRevealFirstLandRow>(TriggerProduct.InstructionOf(frame.Effect));
        Assert.Equal(line.Text, family.TryRender(reading));
    }

    [Theory]
    [InlineData("this creature", "this artifact")]
    [InlineData("a land card", "a basic land card")]
    [InlineData("a land card", "a creature card")]
    [InlineData("onto the battlefield tapped", "onto the battlefield")]
    [InlineData("the bottom", "the top")]
    [InlineData("a random order", "any order")]
    [InlineData("a random order.", "a random order. Draw a card.")]
    public void NeighboringRevealWordingHasNoWholeLineProof(string oldWords, string newWords)
    {
        var text = EntryReveal.Replace(oldWords, newWords, StringComparison.Ordinal);
        var row = Creature(type: "Creature — Frog Scout", oracle: text);
        new TriggeredLineFamily().Read(row, text).Should().BeNull();
        OracleTriggeredAbilityBinder.InstallsFrame(row, text).Should().BeFalse();
    }

    [Theory]
    [InlineData("Equipped creature has “Flying\n", "”")]
    [InlineData("Station\n8+ | Flying\n", "")]
    public void ADetachedRevealParagraphDoesNotInstallAnEntryTrigger(string before, string after)
    {
        var row = Creature(type: "Creature — Frog Scout", oracle: before + EntryReveal + after);
        new TriggeredLineFamily().Read(row, EntryReveal).Should().BeNull();
        OracleTriggeredAbilityBinder.InstallsFrame(row, EntryReveal).Should().BeFalse();
    }

    [Fact]
    public void AQualifiedAttackCannotBeWrittenAsAnOrdinaryAttack()
    {
        var attack = new TriggerDef.AttacksSelf("this creature")
        {
            While = new ConditionDef.YouControlNone(ObjectFilter.Is(CardSubtype.Dinosaur) & ObjectFilter.Other),
        };
        var frame = new TriggeredAbilityDef(attack,
            new EffectDef.PutCounters(new Affected.Target(0), CounterType.PlusOnePlusOne, 1), Seq.Of(TargetSpec.CreaturePermanent));
        var render = () => new AttacksSelfTriggerFamily().Render(attack, Grammar.Engine.Start());

        render().Should().Be(QualifiedAttack);
        ((IAbilitySourceWriter)new TriggeredLineFamily()).TryWriteAbility(frame, "Fixture Dinosaur").Should().BeNull();
        ((IAbilitySourceWriter)new PutCountersOnTargetFamily()).TryWriteAbility(frame, "Fixture Dinosaur").Should().BeNull();
    }

    [Fact]
    public void QualifiedSelfStunReadsAndWritesTheAttackTimeCondition()
    {
        var row = Creature(type: "Creature — Dinosaur");
        row.OracleText = StunLine;
        var family = new TriggeredLineFamily();
        var reading = family.Read(row, StunLine).Should().BeOfType<LineReading>().Which;
        reading.Parameters.Should().StartWith(TriggeredLineFamily.QualifiedAttackStun + ";");
        family.TryRender(reading).Should().Be(StunLine);
        family.Uncite(family.Cite(reading), row).Should().Be(reading);
        OracleTriggeredAbilityBinder.InstallsFrame(row, StunLine).Should().BeTrue();

        var frame = family.Define(reading)!.Value.Should().ContainSingle().Which.Should().BeOfType<TriggeredAbilityDef>().Which;
        frame.When.Should().Be(new TriggerDef.AttacksSelf("this creature")
        {
            While = new ConditionDef.YouControlNone(ObjectFilter.Is(CardSubtype.Dinosaur) & ObjectFilter.Other),
        });
        frame.If.Should().BeNull();
        frame.Targets.Should().BeEmpty();
        frame.Effect.Should().Be(new EffectDef.PutCounters(new Affected.ThisObject("it"), CounterType.Stun, 1));
        ((IAbilitySourceWriter)family).TryWriteAbility(frame, row.Name).Should().NotBeNull();
        PutCountersEffectFamily.IsKeyword(CounterType.Stun).Should().BeFalse();
    }

    [Theory]
    [InlineData(QualifiedAttack + ", put two stun counters on it.")]
    [InlineData(QualifiedAttack + ", put a stun counter on target creature.")]
    [InlineData(QualifiedAttack + ", you may put a stun counter on it.")]
    [InlineData(QualifiedAttack + ", put a +1/+1 counter on it.")]
    [InlineData("Whenever this creature attacks, put a stun counter on it.")]
    [InlineData("Whenever this creature attacks while you don't control another Vehicle, put a stun counter on it.")]
    [InlineData("Whenever this creature attacks while you don't control another Dinosaur or Bird, put a stun counter on it.")]
    [InlineData("Whenever this creature attacks, if you control no other Dinosaurs, put a stun counter on it.")]
    public void QualifiedSelfStunDoesNotExpandToOtherClaims(string line)
    {
        var row = Creature();
        row.OracleText = line;
        new TriggeredLineFamily().Read(row, line).Should().BeNull();
    }

    [Theory]
    [InlineData("Station\n8+ | Flying\n", "")]
    [InlineData("STATION 3\n", "")]
    [InlineData("Choose one —\n• ", "\n• Draw a card.")]
    [InlineData("LEVEL 2-3\n", "")]
    [InlineData("Solved — ", "")]
    [InlineData("Equipped creature has “Flying\n", "\nTrample.”")]
    [InlineData("Equipped creature has \"Flying\n", "\nTrample.\"")]
    [InlineData("Haste", "")]
    public void QualifiedSelfStunRequiresItsCompleteUnconditionalParagraph(string prefix, string suffix)
    {
        var row = Creature();
        var genuine = Creature();
        genuine.OracleText = StunLine;
        var family = new TriggeredLineFamily();
        var reading = family.Read(genuine, StunLine)!;

        row.OracleText = prefix == "Haste" ? prefix : prefix + StunLine + suffix;

        family.Read(row, StunLine).Should().BeNull();
        family.Uncite(family.Cite(reading), row).Should().BeNull();
        OracleTriggeredAbilityBinder.InstallsFrame(row, StunLine).Should().BeFalse();
    }

    [Theory]
    [InlineData("Whenever this creature attacks, it gets +2/+0 until end of turn.", nameof(TriggerDef.AttacksSelf))]
    [InlineData("Whenever this creature attacks, it gets +2/+0 until end of turn for each artifact you control.",
        nameof(TriggerDef.AttacksSelf))]
    [InlineData("Whenever this creature attacks or blocks, it gets +2/+0 until end of turn.", nameof(TriggerDef.AttacksOrBlocksSelf))]
    [InlineData("At the beginning of each upkeep, target creature gets +1/+1 until end of turn.", nameof(TriggerDef.EachUpkeep))]
    [InlineData("At the beginning of each upkeep, you may draw a card.", nameof(TriggerDef.EachUpkeep))]
    [InlineData("When this creature enters, target creature gets +1/+1 until end of turn.", nameof(TriggerDef.EntersSelf))]
    [InlineData("When this creature dies, target creature gets -1/-1 until end of turn.", nameof(TriggerDef.DiesSelf))]
    [InlineData("When this creature enters or dies, put a +1/+1 counter on target creature.", nameof(TriggerDef.EntersOrDiesSelf))]
    [InlineData("Whenever this creature enters or attacks, target creature gets +1/+0 until end of turn.",
        nameof(TriggerDef.EntersOrAttacksSelf))]
    [InlineData("Whenever a land you control enters, this creature gets +1/+1 until end of turn.",
        nameof(TriggerDef.ObjectEnters))]
    [InlineData("Whenever this creature deals combat damage to an opponent, it gets +1/+1 until end of turn.",
        nameof(TriggerDef.CombatDamageSelf))]
    [InlineData("Whenever this creature deals combat damage to a player, it gains flying until end of turn.",
        nameof(TriggerDef.CombatDamageSelf))]
    [InlineData("Whenever one or more creatures you control deal combat damage to a player, target creature gets +1/+1 until end of turn.",
        nameof(TriggerDef.YourCreaturesHitAPlayer))]
    [InlineData("Whenever a Dinosaur you control deals combat damage to a player, draw a card.", nameof(TriggerDef.YourCreatureSubtypeHitsAPlayer))]
    [InlineData("At the beginning of your upkeep, target creature you control gets +2/+2 until end of turn.", nameof(TriggerDef.YourStep))]
    [InlineData("At the beginning of combat on your turn, target creature you control gains haste until end of turn.",
        nameof(TriggerDef.YourStep))]
    [InlineData("At the beginning of your end step, put a +1/+1 counter on target creature.", nameof(TriggerDef.YourStep))]
    [InlineData("At the beginning of your draw step, regenerate target creature.", nameof(TriggerDef.YourStep))]
    [InlineData("At the beginning of your second main phase, target creature gets +1/+1 until end of turn.", nameof(TriggerDef.YourStep))]
    [InlineData("When this creature leaves the battlefield, target creature gets +1/+1 until end of turn.", nameof(TriggerDef.LeavesSelf))]
    public void ALine_IsReadWholeAndRendersBack(string line, string trigger)
    {
        var frame = Read(line);

        frame.Should().NotBeNull();
        frame!.When.GetType().Name.Should().Be(trigger);
        Render(frame).Should().Be(line);
    }

    [Fact]
    public void AnAbilityWordBeforeADash_IsKeptOnTheFrameAndRendersBack()
    {
        var line = "Landfall — Whenever a land you control enters, this creature gets +2/+2 until end of turn.";

        var frame = Read(line)!;

        frame.Word.Should().Be("Landfall");
        Render(frame).Should().Be(line);
    }

    [Fact]
    public void TheCardsOwnName_IsItsSelfReference()
    {
        var line = "Whenever Zz Fixture Warden attacks, it gets +1/+1 until end of turn.";

        var frame = Read(line)!;

        frame.When.Should().Be(new TriggerDef.AttacksSelf("Zz Fixture Warden"));
        Render(frame).Should().Be(line);
    }

    [Fact]
    public void ItOnATriggerOfItsOwnSource_IsTheSource()
    {
        var frame = Read("Whenever this creature attacks, it gets +2/+0 until end of turn.")!;

        ((EffectDef.ModifyPt)frame.Effect).Who.Should().BeOfType<Affected.ThisObject>();
    }

    [Theory]
    [InlineData("Whenever a land you control enters, it gains flying until end of turn.")]
    public void ItOnATriggerOfAnotherPermanent_IsThatPermanent(string line)
    {
        var frame = Read(line)!;

        ((EffectDef.GrantKeywords)frame.Effect).Who.Should().BeOfType<Affected.TriggeringPermanent>();
        Render(frame).Should().Be(line);
    }

    [Fact]
    public void DealingCombatDamageToAPlayerAndToAnOpponent_AreDifferentReadings()
    {
        var player = Read("Whenever this creature deals combat damage to a player, it gets +1/+1 until end of turn.")!;
        var opponent = Read("Whenever this creature deals combat damage to an opponent, it gets +1/+1 until end of turn.")!;

        player.Should().NotBe(opponent);
        ((TriggerDef.CombatDamageSelf)player.When).To.Should().Be(TriggerPlayer.APlayer);
        ((TriggerDef.CombatDamageSelf)opponent.When).To.Should().Be(TriggerPlayer.AnOpponent);
    }

    [Theory]
    [InlineData("Whenever this creature deals combat damage to a player, put a +1/+1 counter on it.", "this creature", 1)]
    [InlineData("Whenever Zz Fixture Warden deals combat damage to a player, put two +1/+1 counters on it.", "Zz Fixture Warden", 2)]
    public void TheCombatCounterFrameHasItsOwnEventAndRecipient(string line, string bearer, int count)
    {
        var family = new TriggeredLineFamily();
        var reading = family.Read(Creature(oracle: line), line)!;
        var expected = new TriggeredAbilityDef(new TriggerDef.CombatDamageSelf(TriggerPlayer.APlayer, bearer),
            new EffectDef.PutCounters(new Affected.ThisObject("it"), CounterType.PlusOnePlusOne, count));

        Read(line).Should().Be(expected);
        family.Define(reading)!.Value.Should().ContainSingle().Which.Should().Be(expected);
        AbilitySource.Writers.Should().ContainSingle(writer => writer.Writer.TryWriteAbility(expected, Creature().Name) != null);
        Render(expected).Should().Be(line);
    }

    [Theory]
    [InlineData("Whenever this creature deals combat damage to a player, put a +1/+1 counter on target creature.", "combat-damage")]
    public void ACombatDamageCounterUsesTheSharedWatchedEventPartition(string line, string partition)
    {
        var family = new TriggeredLineFamily();
        var canonical = line.Replace("this creature", "~", StringComparison.Ordinal).Replace(',', '^');
        Read(line).Should().NotBeNull();
        var reading = family.Read(Creature(oracle: line), line).Should().BeOfType<LineReading>().Which;
        reading.Parameters.Should().StartWith(WatchedEventPartition.Name + ";");
        family.TryRender(reading).Should().Be(line);
        family.TryRender(new LineReading(family.Name, $"{partition};{canonical}", "this creature")).Should().BeNull();
    }

    [Fact]
    public void AnOptionalAttackCounterRetainsItsTarget()
    {
        const string line = "Whenever this creature attacks, you may put a +1/+1 counter on target creature.";
        var frame = Read(line).Should().BeOfType<TriggeredAbilityDef>().Which;
        frame.Optional.Should().BeTrue();
        frame.Effect.Should().Be(new EffectDef.PutCounters(new Affected.Target(0), CounterType.PlusOnePlusOne, 1));
        frame.Targets.Should().ContainSingle();
        Render(frame).Should().Be(line);
    }

    [Fact]
    public void ACombatDamageCounterDoesNotClaimAnUnrecognizedTargetRestriction()
    {
        const string line = "Whenever this creature deals combat damage to a player, put a +1/+1 counter on target creature that was dealt damage this way.";
        new TriggeredLineFamily().Read(Creature(oracle: line), line).Should().BeNull();
    }

    [Fact]
    public void ACreatureBlockingCanPumpItself()
    {
        const string line = "Whenever this creature blocks, it gets +2/+0 until end of turn.";
        var frame = Assert.IsType<TriggeredAbilityDef>(Read(line));
        Assert.Equal(new TriggerDef.BlockChange(TriggerDef.BlockEventKind.Blocks,
            ObjectFilter.Is(CardType.Creature), PrintedReference: "this creature"), frame.When);
        Assert.Equal(new EffectDef.ModifyPt(new Affected.ThisObject("it"), new QuantityDef.Fixed(2),
            new QuantityDef.Fixed(0), DurationDef.UntilEndOfTurn), frame.Effect);
        Assert.Equal(line, Render(frame));
    }

    [Theory]
    // CR 603.5: "may" and payments.
    [InlineData("Whenever this creature attacks, you may put X +1/+1 counters on target creature.")]
    [InlineData("Whenever this creature attacks, you may pay {X}. If you do, it gets +2/+0 until end of turn.")]
    // Events that have no record types.
    [InlineData("Whenever this creature deals damage to a player, it gets +2/+0 until end of turn.")]
    [InlineData("When this creature changes its name, target creature gets +1/+1 until end of turn.")]
    [InlineData("At the beginning of your third main phase, target creature gets +1/+1 until end of turn.")]
    // Effects, targets and durations the grammar does not read.
    [InlineData("Whenever this creature attacks, draw a card for each creature you control this turn.")]
    [InlineData("Whenever this creature attacks, it gets +2/+0 until your next turn.")]
    [InlineData("Whenever this creature attacks, it gets +2/+0.")]
    [InlineData("Whenever this creature attacks, it gets +2/+0 until end of combat.")]
    [InlineData("Whenever this creature attacks, it gets +2/+0 until end of turn for each artifact you control with an odd mana value.")]
    [InlineData("Whenever this creature attacks, it gets +2/+0 until end of turn and you gain 1 life.")]
    [InlineData("Whenever this creature attacks, it gets +2/+0 until end of turn. Activate only once each turn.")]
    [InlineData("Whenever this creature attacks, it gets +2/+0 until end of turn. This ability triggers only once each turn.")]
    // "It" for a trigger that names no one object.
    [InlineData("At the beginning of your upkeep, it gets +1/+1 until end of turn.")]
    [InlineData("When this creature dies, it gets +1/+1 until end of turn.")]
    [InlineData("Whenever one or more creatures you control deal combat damage to a player, it gets +1/+1 until end of turn.")]
    // A keyword or a rules word before the dash restricts the ability.
    [InlineData("Max speed — Whenever this creature attacks, it gets +2/+0 until end of turn.")]
    [InlineData("Flying — Whenever this creature attacks, it gets +2/+0 until end of turn.")]
    // Quoted and modal text are no ability of the card.
    [InlineData("Enchanted creature has \"Whenever this creature attacks, it gets +2/+0 until end of turn.\"")]
    [InlineData("• Whenever this creature attacks, it gets +2/+0 until end of turn.")]
    // Another object's name is not a self reference.
    [InlineData("Whenever Somebody Else attacks, it gets +2/+0 until end of turn.")]
    // CR 107.3m: X is the spell's; no record carries it to a triggered ability.
    [InlineData("When this creature enters, each creature gets -X/-X until end of turn.")]
    [InlineData("When this creature enters, target creature gets +X/+0 until end of turn.")]
    // Of two creatures in one block, only a source that is one of them says which the other is.
    [InlineData("Whenever a creature you control blocks a creature, that creature gets -1/-1 until end of turn.")]
    [InlineData("Whenever a creature you control becomes blocked by a creature, it gets +1/+1 until end of turn.")]
    [InlineData("Whenever a creature you control becomes blocked by a creature, this creature deals 1 damage to that creature's controller.")]
    [InlineData("Whenever a creature you control blocks a creature, that creature's controller loses 2 life.")]
    // CR 509.3: how many creatures, how often, and which of two sides.
    [InlineData("Whenever this creature becomes blocked by two or more creatures, it gets +1/+1 until end of turn.")]
    [InlineData("Whenever this creature becomes blocked for the first time each turn, it gets +1/+1 until end of turn.")]
    [InlineData("Whenever one or more creatures you control become blocked, you gain 1 life.")]
    [InlineData("Whenever this creature blocks, defending player discards a card.")]
    [InlineData("Whenever this creature blocks or becomes blocked by one or more creatures, that creature gets +1/+1 until end of turn.")]
    [InlineData("Whenever this creature blocks or becomes blocked by a creature with greater power, it gets +1/+1 until end of turn.")]
    public void ALineWithAWordNoRecordCarries_IsNotRead(string line) => Read(line).Should().BeNull();

    [Theory]
    [InlineData("Whenever this creature attacks, target creature gets +1/+1 until end of turn and it gains flying until end of turn.")]
    [InlineData("Whenever another nontoken creature you control enters, put a +1/+1 counter on target creature. It gains haste until end of turn.")]
    public void TheTargetAndItsFollowUpAreJoinedInstructions(string line)
    {
        var frame = Read(line);

        frame.Should().NotBeNull();
        frame!.Targets.Should().ContainSingle();
        frame.Effect.Should().BeOfType<EffectDef.Instructions>();
        Render(frame).Should().Be(line);
    }

    [Theory]
    [InlineData("Instant")]
    [InlineData("Sorcery")]
    public void ASpellCard_HasNoTriggeredAbilityOfItsOwn(string type) =>
        Read("When this spell enters, target creature gets +1/+1 until end of turn.", Creature(type: type)).Should().BeNull();

    [Fact]
    public void AnEffectWithACommaInIt_CutsAtTheCommaWhereBothHalvesReadWhole()
    {
        var line = "Whenever this creature attacks, target creature gains flying, first strike, and lifelink until end of turn.";

        var frame = Read(line);

        frame.Should().NotBeNull();
        Render(frame!).Should().Be(line);
    }
}
