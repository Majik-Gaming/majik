using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

/// <summary>The shared frame of a spell paragraph (<see cref="SpellLineFamily"/>): the paragraph is read beside the card's other
/// lines, which are their families' to prove, and a paragraph that leans on another one is not read.</summary>
[Trait("Category", "Guard")]
public sealed class SpellLineFamilyTests
{
    private const string Removal = "Exile target nonland permanent.";
    private const string Return = "Return target creature card from your graveyard to your hand.";
    private const string Damage = "Zz Fixture Spell deals 3 damage to target creature.";
    private const string Tokens = "Create two 1/1 white Soldier creature tokens.";
    private const string Counters = "Put a +1/+1 counter on each creature you control.";
    private const string AnyTarget = "Zz Fixture Spell deals 3 damage to any target.";
    private const string Steps = "You draw two cards and lose 2 life.";
    private const string Cycling = "Cycling {2} ({2}, Discard this card: Draw a card.)";

    private static readonly WholeLineFamily[] Families =
        [
            new TargetedRemovalSpellFamily(), new GraveyardReturnSpellFamily(), new TargetedDamageFamily(),
            new FixedCreatureTokenSpellFamily(), new PutCountersSpellFamily(), new DamageToAnyTargetFamily(),
            new OrderedStepsSpellFamily(), new InstructionSpellFamily(),
        ];

    private static CardEntity Spell(string text, string type = "Instant") =>
        Row("Zz Fixture Spell", type, text, cost: "{2}{B}", power: null, toughness: null);

    [Theory]
    [InlineData(Removal)]
    [InlineData(Return)]
    [InlineData(Damage)]
    [InlineData(Tokens)]
    [InlineData(Counters)]
    [InlineData(AnyTarget)]
    [InlineData(Steps)]
    public void AParagraphBesideACyclingLine_IsReadAndTheCardGetsBoth(string paragraph)
    {
        var card = Written(Spell($"{paragraph}\n{Cycling}"));

        card.Lines.Should().HaveCount(2);
        card.Lines[0].Spell.Should().Be(Written(Spell(paragraph)).Lines.Single().Spell);
        card.Definition.Faces[0].Abilities.Should().ContainSingle();
    }

    [Theory]
    [InlineData(Removal)]
    [InlineData(Return)]
    [InlineData(Damage)]
    [InlineData(Tokens)]
    [InlineData(Counters)]
    [InlineData(AnyTarget)]
    [InlineData(Steps)]
    public void AParagraphBesideAnUnreadLine_LeavesTheCardRefusedForThatLineAlone(string paragraph) =>
        Refused(Spell($"{paragraph}\nZz an unread sentence.")).Should().ContainSingle()
            .Which.Should().Contain("line 2").And.Contain("not read whole");

    // Each is one word or one number away from a paragraph a family reads.
    [Theory]
    [InlineData("Create two 1/1 white Soldier creature tokens. Draw a card if you do.")]
    [InlineData("Create X 1/1 white Soldier creature tokens.")]
    [InlineData("Create two 1/1 white Soldier creature tokens instead.")]
    [InlineData("Put a -1/-1 counter on each creature you control.")]
    [InlineData("Put a +1/+1 counter on target player.")]
    [InlineData("Put a +1/+1 counter on each creature you control until end of turn.")]
    [InlineData("Zz Fixture Spell deals 0 damage to any target.")]
    [InlineData("Zz Fixture Spell deals 03 damage to any target.")]
    [InlineData("Zz Fixture Spell deals X damage to any target.")]
    [InlineData("Zz Fixture Spell deals 3 damage to any target and you gain 3 life.")]
    [InlineData("Zz Fixture Spell deals 3 damage to any target. It can't be prevented.")]
    [InlineData("Target creature you control deals 3 damage to any target.")]
    [InlineData("You draw two cards and discard a card unless you discard a land card.")]
    [InlineData("You draw two cards and lose 2 life, then you win the game.")]
    public void ANearMiss_IsReadByNoneOfTheFourMovedFamilies(string paragraph)
    {
        var card = Spell(paragraph, "Sorcery");

        foreach (var family in Families.Skip(3))
            family.Read(card, paragraph).Should().BeNull($"{family.Name} must not take \"{paragraph}\"");
    }

    [Theory]
    [InlineData("Destroy that creature.")]
    [InlineData("Destroy that creature instead.")]
    [InlineData("Exile the chosen creature.")]
    [InlineData("If this spell was kicked, destroy target creature.")]
    [InlineData("Destroy target creature dealt damage this way.")]
    [InlineData("Return that card from your graveyard to your hand.")]
    public void AParagraphThatLeansOnAnother_IsNotRead(string paragraph)
    {
        var card = Spell($"Exile target creature.\n{paragraph}");

        foreach (var family in Families)
            family.Read(card, paragraph).Should().BeNull($"{family.Name} cannot say what \"{paragraph}\" leans on");
    }

    // Every family is asked for every line of the pool, so a line that is not its kind of paragraph costs it nothing.
    [Fact]
    public void ALineOfAnotherKind_IsLeftWithoutAllocating()
    {
        var card = Spell(Cycling);
        var line = PrintedLines.Of(card).Single(l => l.Number == 1);

        foreach (var family in Families)
            AllocationMeasurement.MinimumBytes(() =>
            {
                for (var i = 0; i < 100; i++) family.Read(card, line);
            }).Should().Be(0, $"{family.Name} read a line it does not take");
    }

    [Theory]
    [InlineData("Creature — Bird")]
    [InlineData("Enchantment")]
    public void APermanentsParagraph_IsNotASpells(string type)
    {
        foreach (var family in Families)
            foreach (var paragraph in new[] { Removal, Return, Damage, Tokens, Counters, AnyTarget, Steps })
                family.Read(Spell(paragraph, type), paragraph).Should().BeNull();
    }

    [Theory]
    [InlineData("Choose one —\n• Destroy target creature.\n• Draw a card.", "Destroy target creature.")]
    [InlineData("Exile target creature.\nChoose one —\n• Destroy target creature.\n• Draw a card.", "Destroy target creature.")]
    public void AModeIsNotAParagraph(string text, string mode)
    {
        foreach (var family in Families)
            family.Read(Spell(text), mode).Should().BeNull();
    }

    // The default citation keeps the paragraph's words, so only the effect's own wording shows that every word was read.
    private sealed class DropsAWord : SpellLineFamily
    {
        public DropsAWord() : base("zz-drops-a-word", "CR 608.2c")
        {
        }

        private protected override bool Candidate(string paragraph) => true;

        private protected override EffectDef? ReadInstruction(Phrase words, IGrammar grammar) =>
            grammar.Read<EffectDef>(NodeKind.Effect, new Phrase(words.Text.Replace(" quickly", "", StringComparison.Ordinal), words.Card));

        private protected override bool Accepts(SpellDef spell) => true;

        private protected override string PartitionOfFrame(SpellDef spell) => "zz";
    }

    [Theory]
    [InlineData("Destroy target creature.", true)]
    [InlineData("Destroy target creature quickly.", false)]
    public void AWordTheInstructionDoesNotCarry_IsNeverDropped(string paragraph, bool read)
    {
        var family = new DropsAWord();
        var reading = family.Read(Spell(paragraph), paragraph);

        (reading is not null).Should().Be(read);
        if (reading is null) return;
        family.TryRender(reading).Should().Be(paragraph);
        family.Uncite(family.Cite(reading)).Should().Be(reading);
    }

    [Theory]
    [InlineData("{X}{R}", true)]
    [InlineData("{2}{R}", false)]
    public void AnAnnouncedX_NeedsACostThatHasIt(string cost, bool read)
    {
        const string line = "Zz Fixture Spell deals X damage to target creature.";
        var card = Row("Zz Fixture Spell", "Sorcery", line, cost: cost, power: null, toughness: null);

        (new TargetedDamageFamily().Read(card, line) is not null).Should().Be(read);
    }

    [Fact]
    public void AnotherCardsName_IsNotTheSpellsOwn()
    {
        const string line = "Lightning Bolt deals 3 damage to target creature.";

        new TargetedDamageFamily().Read(Spell(line), line).Should().BeNull();
    }
}
