using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

/// <summary>The one reader of a line of several instructions (CR 608.2c): it keeps every word, the order and the number,
/// and leaves unread every line it does not carry wholly.</summary>
public sealed class OrderedStepsTests
{
    private static (EffectDef.Instructions? Read, Grammar.Session Session) Read(string words)
    {
        var session = Grammar.Engine.Start();
        return (OrderedSteps.Read(new Phrase(words), session), session);
    }

    [Theory]
    [InlineData("you draw two cards and lose 2 life")]
    [InlineData("you lose 2 life and draw two cards")]
    [InlineData("you draw a card, then you gain 2 life")]
    [InlineData("you draw a card. You lose 1 life")]
    [InlineData("you draw a card. Then draw a card")]
    [InlineData("draw a card, gain 3 life")]
    [InlineData("you draw a card, you gain 2 life, and you lose 1 life")]
    [InlineData("each opponent loses 1 life and you gain 1 life")]
    [InlineData("target player loses 4 life and you gain 4 life")]
    [InlineData("target opponent loses 2 life. You gain 2 life")]
    [InlineData("target player loses 1 life and target opponent loses 2 life")]
    [InlineData("you gain 2 life and draw a card, then lose 1 life")]
    // Discard, mill, scry, surveil and token creation are steps too (CR 701.9, 701.17, 701.22, 701.25, 701.7).
    [InlineData("scry 2, then draw a card")]
    [InlineData("discard a card, then draw a card")]
    [InlineData("draw three cards, then discard two cards")]
    [InlineData("surveil 2, then draw two cards. You lose 2 life")]
    [InlineData("you draw two cards, lose 2 life, then mill two cards")]
    [InlineData("you gain 2 life, draw two cards, then discard two cards")]
    [InlineData("draw two cards and create two Treasure tokens")]
    [InlineData("draw a card. Investigate")]
    [InlineData("create two 2/2 black Romulan creature tokens. Draw two cards, then discard a card")]
    [InlineData("surveil 1, then you draw a card and lose 1 life")]
    [InlineData("mill two cards, draw two cards, then discard two cards")]
    // A card put from the hand onto the battlefield is a step of its own (CR 608.2c, 610.3).
    [InlineData("draw a card. You may put a land card from your hand onto the battlefield")]
    [InlineData("draw a card, then you may put a land card from your hand onto the battlefield tapped")]
    public void ALine_ReadsAndRendersBackExactly(string words)
    {
        var (read, session) = Read(words);

        read.Should().NotBeNull();
        OrderedSteps.Render(read!, session).Should().Be(words);
    }

    // CR 608.2c, 601.2c: a later instruction with no words of its own for whom it is about means the earlier target.
    [Theory]
    [InlineData("Target player draws two cards and loses 2 life.")]
    [InlineData("Untap target creature. It gets +2/+2 and gains reach until end of turn.")]
    [InlineData("Target opponent draws a card and loses 1 life.")]
    [InlineData("Put a +1/+1 counter on target creature you control. It gains hexproof until end of turn.")]
    [InlineData("Put a +1/+1 counter on target creature. That creature gains trample until end of turn.")]
    [InlineData("Target permanent you control gains hexproof and indestructible until end of turn. You gain 2 life.")]
    [InlineData("Put a +1/+1 counter on up to one target creature. It gains trample until end of turn.")]
    public void ALaterStepOnTheEarlierTarget_IsOneParagraphWithOneTarget(string text)
    {
        var card = new CardEntity { Name = "Fixture", TypeLine = "Instant", Layout = "normal", OracleText = text };
        var family = new OrderedStepsSpellFamily();

        var reading = family.Read(card, text);

        reading.Should().NotBeNull();
        var spell = family.DefineSpell(reading!);
        spell.Should().NotBeNull();
        spell!.Targets.Should().ContainSingle("the later step names no target of its own");
        family.TryRender(reading!).Should().Be(text);
    }

    [Fact]
    public void ATargetedRemovalSpellCanProliferateTwice()
    {
        const string text = "Destroy target creature. Proliferate twice.";
        var card = new CardEntity { Name = "Fixture", TypeLine = "Instant", Layout = "normal", OracleText = text };
        var family = new OrderedStepsSpellFamily();
        var reading = Assert.IsType<LineReading>(family.Read(card, text));

        var spell = Assert.IsType<SpellDef>(family.DefineSpell(reading));

        Assert.Equal(TargetSpec.CreaturePermanent, Assert.Single(spell.Targets));
        var steps = Assert.IsType<EffectDef.Instructions>(spell.Effect).Steps;
        Assert.Equal(2, steps.Count);
        Assert.IsType<EffectDef.Destroy>(steps[0]);
        Assert.IsType<EffectDef.KeywordAction>(steps[1]).Amount.Should().Be(QuantityDef.Of(2));
        family.TryRender(reading).Should().Be(text);
    }

    [Fact]
    public void AFailedUntapSourceRead_LeavesTheTargetUnclaimed()
    {
        var session = Grammar.Engine.Start();

        TapWords.ReadSource(new Phrase("untap target creature"), "untap ", session).Should().BeNull();

        session.Targets.Should().BeEmpty();
    }

    // CR 608.2c: "it" after a sentence about a player, or with no earlier target, is no permanent's.
    [Theory]
    [InlineData("Target player draws a card. It gains hexproof until end of turn.")]
    [InlineData("You gain 2 life. That creature gains hexproof until end of turn.")]
    [InlineData("Put a +1/+1 counter on each of up to two target creatures. It gains hexproof until end of turn.")]
    [InlineData("Put a +1/+1 counter on target creature. Target opponent loses 2 life. It gains trample until end of turn.")]
    [InlineData("Exile target creature. It gains haste until end of turn.")]
    [InlineData("You draw two cards and loses 2 life.")]
    public void APronoun_WithoutOneEarlierPermanentTarget_IsNotRead(string text)
    {
        var card = new CardEntity { Name = "Fixture", TypeLine = "Instant", Layout = "normal", OracleText = text };

        new OrderedStepsSpellFamily().Read(card, text).Should().BeNull();
    }

    // CR 608.2c: "other" leaves out the creature an earlier instruction named. A spell's group leaves out only the spell, so
    // read as one it would change that creature twice.
    [Theory]
    [InlineData("Put two +1/+1 counters on target creature you control. Other creatures you control get +1/+1 until end of turn.")]
    [InlineData("Target creature you control gets +2/+1 until end of turn. Each other creature you control gets +1/+1 until end of turn.")]
    [InlineData("Target creature gets +2/+2 until end of turn. Each other creature gains flying until end of turn.")]
    [InlineData("Target creature gets +2/+2 until end of turn.\nOther creatures you control get +1/+1 until end of turn.")]
    public void AGroupThatLeavesOutAnEarlierTarget_IsNotRead(string text) => Generated(text).Should().BeNull();

    // CR 608.2c, 400.7: the next paragraph's "that creature" is one that an earlier paragraph targeted and left in place.
    [Theory]
    [InlineData("Target creature gets +1/+0 until end of turn.", true)]
    [InlineData("Put a +1/+1 counter on target creature.", true)]
    [InlineData("Put a +1/+1 counter on target creature.\nDraw a card.", true)]
    [InlineData("Destroy target creature.", false)]
    [InlineData("Exile target creature.", false)]
    [InlineData("Return target creature to its owner's hand.", false)]
    [InlineData("Return target creature card from your graveyard to the battlefield.", false)]
    [InlineData("Target creature gets +1/+0 until end of turn.\nCreate a 1/1 white Soldier creature token.", false)]
    [InlineData("Draw a card.", false)]
    public void ThatCreatureOfTheNextParagraph_IsOneTheSpellLeftInPlace(string before, bool read) =>
        (Generated(before + "\nDelirium — If there are four or more card types among cards in your graveyard, "
            + "that creature gains double strike until end of turn.") is not null).Should().Be(read);

    private static GeneratedCard? Generated(string text) => DefinitionGenerator.Generate(new CardEntity
    {
        Name = "Fixture", TypeLine = "Instant", Layout = "normal", ManaCost = "{1}{G}", OracleText = text,
    }).Card;

    // CR 608.2c: the order and the number of the instructions are the record.
    [Fact]
    public void TheOrderAndTheNumberOfInstructions_AreTheRecord()
    {
        var forward = Read("you draw two cards and lose 2 life").Read!;
        var back = Read("you lose 2 life and draw two cards").Read!;

        forward.Steps.Should().Equal(
            new EffectDef.Draw(QuantityDef.Of(2)), new EffectDef.LoseLife(LifeLosers.You, QuantityDef.Of(2)));
        back.Steps.Should().Equal(forward.Steps.Reverse());
        back.Should().NotBe(forward);
        Read("you draw two cards, then lose 2 life").Read.Should().NotBe(forward, "the printed words are part of the record");
    }

    [Fact]
    public void Targets_AreDeclaredInPrintedOrder_OnceEach()
    {
        var (read, session) = Read("target player loses 1 life and target opponent loses 2 life");

        session.Targets.Should().Equal(TargetSpec.Player(), TargetSpec.Opponent());
        read!.Steps.Cast<EffectDef.LoseLife>().Select(step => step.Slot).Should().Equal(0, 1);
    }

    [Theory]
    // A step that depends on an earlier one.
    [InlineData("you may draw a card. If you do, you lose 1 life")]
    [InlineData("target player loses 2 life and you gain that much life")]
    [InlineData("you draw a card. It gains 2 life")]
    [InlineData("you may draw a card and lose 1 life")]
    // A bare verb with no "you" step before it.
    [InlineData("lose 2 life and draw a card")]
    [InlineData("each opponent loses 1 life and gain 1 life")]
    [InlineData("target player loses 1 life and lose 1 life")]
    // Not a step this reader has a game for.
    [InlineData("you draw cards equal to the number of creatures you control and lose 2 life")]
    [InlineData("you gain 2 life and proliferate")]
    // A discard this reader has no record for.
    [InlineData("draw three cards, then discard two cards unless you discard an artifact card")]
    [InlineData("discard your hand, then draw seven cards")]
    [InlineData("each opponent discards a card and you draw a card")]
    [InlineData("you draw two cards, then discard a card at random")]
    [InlineData("discard a creature card, then draw a card")]
    // A step that asks what an earlier one did.
    [InlineData("discard a card. If you do, draw a card")]
    [InlineData("mill two cards, then you may draw a card")]
    [InlineData("you draw X cards and you lose X life")]
    // Each instruction is read by one family: these are no instructions of two.
    [InlineData("you draw a card")]
    [InlineData("you lose 1 life")]
    // A new sentence starts with a capital, and only a new sentence.
    [InlineData("you draw a card. you lose 1 life")]
    [InlineData("you draw a card and You lose 1 life")]
    // Seven joins.
    [InlineData("you gain 1 life, gain 1 life, gain 1 life, gain 1 life, gain 1 life, gain 1 life, gain 1 life, and gain 1 life")]
    public void ALine_NotWhollyInstructionsItKnows_IsUnread(string words)
    {
        var (read, session) = Read(words);

        read.Should().BeNull();
        session.Targets.Should().BeEmpty("a failed division declares no target");
    }

    [Fact]
    public void ASpellsDrainIsReadAsALaterStepOnlyByItsOwnName()
    {
        const string damage = "Fixture deals 1 damage to each opponent";
        const string joined = "Exile target creature. " + damage + " and you gain 1 life.";
        // CR 608.2c: no event or instruction has given "it" a source in this spell.
        const string unnamed = "Exile target creature. It deals 1 damage to each opponent and you gain 1 life.";
        var single = new CardEntity { Name = "Fixture", TypeLine = "Instant", OracleText = damage + "." };
        var combined = new CardEntity { Name = "Fixture", TypeLine = "Instant", OracleText = joined };
        var pronoun = new CardEntity { Name = "Fixture", TypeLine = "Instant", OracleText = unnamed };

        new InstructionSpellFamily().Read(single, single.OracleText!).Should().NotBeNull();
        new OrderedStepsSpellFamily().Read(combined, joined).Should().NotBeNull();
        new OrderedStepsSpellFamily().Read(pronoun, unnamed).Should().BeNull();
    }

    [Fact]
    public void SixJoins_AreRead()
    {
        var (read, _) = Read("you gain 1 life, gain 1 life, gain 1 life, gain 1 life, gain 1 life, gain 1 life, and gain 1 life");

        read.Should().NotBeNull();
        read!.Steps.Should().HaveCount(7);
    }

    // CR 608.2c: a stop inside the token's quoted ability does not end one of the spell's instructions.
    [Fact]
    public void AStopInsideQuotationMarks_IsNoJoin()
    {
        var (read, _) = Read("you gain 1 life, gain 1 life, gain 1 life, gain 1 life, gain 1 life, gain 1 life, and create "
            + "a 1/1 red Mercenary creature token with \"{T}: Target creature you control gets +1/+0 until end of turn. "
            + "Activate only as a sorcery.\"");

        read.Should().NotBeNull();
        read!.Steps.Should().HaveCount(7);
    }

    // CR 113.3a: the paragraph is the spell ability of an instant or sorcery with one face; nothing else is claimed.
    [Theory]
    [InlineData("Sorcery", "normal", true)]
    [InlineData("Kindred Instant — Goblin", "normal", true)]
    [InlineData("Enchantment", "normal", false)]
    [InlineData("Creature — Goblin", "normal", false)]
    [InlineData("Sorcery", "split", false)]
    [InlineData("Sorcery // Instant", "normal", false)]
    public void TheSpellFamily_ReadsTheParagraphOfAnInstantOrSorceryWithOneFace(string types, string layout, bool reads)
    {
        const string text = "You draw two cards and lose 2 life.";
        var card = new CardEntity { Name = "Fixture", TypeLine = types, Layout = layout, OracleText = text };

        (new OrderedStepsSpellFamily().Read(card, text) is not null).Should().Be(reads);
    }

    // The low-level grammar reads life loss as a step. The shared row admits it as a standalone instruction.
    [Theory]
    [InlineData("you lose 2 life")]
    [InlineData("each opponent loses 1 life")]
    [InlineData("target player loses 3 life")]
    public void LifeLoss_IsReadOnlyAsAStep(string words) =>
        Grammar.Engine.Start().Read<EffectDef>(NodeKind.Effect, new Phrase(words)).Should().BeNull();

    // A step a spell family claims alone: the same words, joined, keep every word (CR 608.2c).
    [Theory]
    [InlineData("Return a creature you control to its owner's hand, then destroy all creatures.")]
    [InlineData("Destroy target creature. You gain 3 life.")]
    [InlineData("Destroy target creature. Draw a card.")]
    [InlineData("Destroy target creature. Exile Fixture.")]
    [InlineData("Fixture deals 3 damage to target creature. Draw a card.")]
    [InlineData("Destroy all creatures. You draw two cards.")]
    [InlineData("Fixture deals 3 damage to any target and you gain 3 life.")]
    [InlineData("Fixture deals 2 damage to any target, then draw a card.")]
    [InlineData("Fixture deals 2 damage to any target. Draw a card.")]
    public void AStepASpellFamilyClaimsAlone_Joins(string text)
    {
        var card = new CardEntity { Name = "Fixture", TypeLine = "Sorcery", Layout = "normal", OracleText = text };

        var reading = new OrderedStepsSpellFamily().Read(card, text);

        reading.Should().NotBeNull();
        new OrderedStepsSpellFamily().TryRender(reading!).Should().Be(text);
    }

    // Plan test 9, and the refused words: a step that reads what an earlier one did, two targets, or no family's words.
    [Theory]
    [InlineData("Destroy target creature. Draw a card for each creature you control.")]
    [InlineData("Destroy target creature. If you do, draw a card.")]
    [InlineData("Destroy target creature. Its controller loses 2 life.")]
    [InlineData("Destroy target creature, then return it to its owner's hand.")]
    [InlineData("Destroy target creature. Destroy target artifact if it entered this turn.")]
    [InlineData("Destroy target creature. Proliferate three times.")]
    [InlineData("Destroy target creature. It can't be regenerated. You gain 3 life.")]
    [InlineData("Destroy target creature. You gain life equal to its toughness.")]
    [InlineData("Exile target creature. If it was a Zombie, draw a card.")]
    [InlineData("You may destroy target creature. If you do, you lose 3 life.")]
    [InlineData("Fixture deals X damage to any target and you gain X life.")]
    [InlineData("Target player loses 2 life. Destroy target creature that player controls.")]
    // No card prints these beside another step, so no game plays the joining.
    [InlineData("Target creature can't block this turn. Seek a card.")]
    [InlineData("Untap target creature. Draw a card.")]
    // Two targets; a step on what an earlier one did.
    [InlineData("Target creature gets +2/+2 until end of turn. Another target creature gets -2/-2 until end of turn. Untap that creature.")]
    public void AStepThatLeansOnAnother_OrIsNoFamilysAlone_IsUnread(string text)
    {
        var card = new CardEntity { Name = "Fixture", TypeLine = "Sorcery", Layout = "normal", OracleText = text };

        new OrderedStepsSpellFamily().Read(card, text).Should().BeNull();
    }

    // Slice 1b: a step that changes a creature, claimed alone by a spell family (CR 608.2c, 611.2a, 122.6, 701.26a).
    [Theory]
    [InlineData("Target creature gains flying until end of turn. Draw a card.")]
    [InlineData("Put a +1/+1 counter on target creature. It gains flying until end of turn.")]
    [InlineData("Target creature gets +2/+2 until end of turn. Draw a card.")]
    [InlineData("Target creature gets -3/-3 until end of turn. You gain 3 life.")]
    [InlineData("Target creature gets +1/+1 and gains trample until end of turn. Draw a card.")]
    [InlineData("Creatures you control get +1/+1 until end of turn. Draw a card.")]
    [InlineData("Put a +1/+1 counter on target creature. Draw a card.")]
    [InlineData("Put a +1/+1 counter on each creature you control. You gain 2 life.")]
    [InlineData("Tap target creature. Draw a card.")]
    public void AStepThatChangesACreature_Joins(string text)
    {
        var card = new CardEntity { Name = "Fixture", TypeLine = "Sorcery", Layout = "normal", OracleText = text };

        var reading = new OrderedStepsSpellFamily().Read(card, text);

        reading.Should().NotBeNull();
        new OrderedStepsSpellFamily().TryRender(reading!).Should().Be(text);
    }
}
