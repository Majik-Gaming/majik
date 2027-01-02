using FluentAssertions;
using Majik.Core.CardData;
using Majik.TestSupport;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

/// <summary>"Choose one. If you control a commander as you cast this spell, you may choose both instead.": the line is read
/// and written whole, with its limit, or not at all (CR 601.2b, 700.2).</summary>
[Trait("Category", "Guard")]
public sealed class CommanderChoiceSpellWriterTests
{
    private const string Header = "Choose one. If you control a commander as you cast this spell, you may choose both instead.";
    private const string Copy = "\n• Create a token that's a copy of target permanent, except it's a 4/4 Dragon creature with flying in addition to its other types.";
    private const string Draw = "\n• Target player draws cards equal to the greatest mana value among permanents you control.";
    private const string Redraw = "\n• Each player may discard their hand and draw five cards.";
    private const string Flashback = "\n• Each instant and sorcery card in your graveyard gains flashback until end of turn. The flashback cost is equal to its mana cost.";

    private static EffectDef.Modal Printed => (EffectDef.Modal)RequiredCard.Definition("Will of the Temur").Faces[0].Spell!.Effect;

    [Fact]
    public void TheCommittedDefinitionIsWhatTheLineReads()
    {
        var written = Written(Pool("Will of the Temur"));

        written.Definition.Should().Be(RequiredCard.Definition("Will of the Temur"));
        Printed.Limit.Should().Be(new ModeLimit(new ConditionDef.YouControl(new ObjectFilter.IsCommander()), 1));
        (Printed.Min, Printed.Max).Should().Be((1, 2));
    }

    [Theory]
    [InlineData(Header + Draw + Copy)]
    [InlineData(Header + Copy + "\n• Draw a card.")]
    [InlineData(Header + Redraw + Flashback)]
    [InlineData(Header + Flashback + Redraw)]
    [InlineData(Header + "\n• Create a token that's a copy of target permanent, except it's an 8/8 Bear creature in addition to its other types." + Draw)]
    public void TheHeaderReadsBothSpecializedAndSharedModes(string text) => Written(Sorcery(text)).Lines.Should().ContainSingle();

    [Fact]
    public void ATokenCopyModeCanGiveHasteAndDethrone()
    {
        var written = Written(Sorcery(Header
            + "\n• Create a token that's a copy of target permanent, except it has haste and dethrone." + Draw));
        var modal = Assert.IsType<EffectDef.Modal>(written.Definition.Faces[0].Spell!.Effect);
        modal.Modes[0].Effect.Should().Be(new EffectDef.CreateTokenCopies(new CopiedObject.Target(0),
            new QuantityDef.Fixed(1), new CopyExceptionsDef(AddKeywords: Seq.Of("Haste", "Dethrone"))));
    }

    [Theory]
    [InlineData("Choose one." + Copy + Draw)]
    [InlineData("Choose one. If you control your commander as you cast this spell, you may choose both instead." + Copy + Draw)]
    [InlineData(Header + Copy + Copy)]
    [InlineData(Header + Redraw + Redraw)]
    [InlineData(Header + Redraw + "\n• Each instant and sorcery card in your graveyard gains flashback until end of turn.")]
    [InlineData(Header + Copy + Draw + "\n• Draw a card.")]
    [InlineData(Header + Copy + Draw + "\nDraw a card.")]
    [InlineData(Header + "\n• Create a token that's a copy of target permanent, except its name is Fixture Will." + Draw)]
    [InlineData(Header + "\n• Create a token that's a copy of target permanent, except it has haste until end of turn." + Draw)]
    [InlineData(Header + Copy + "\n• Target player draws cards equal to the greatest toughness among creatures you control.")]
    public void AnyOtherHeaderOrModeRefusesTheWholeLine(string text) => Refused(Sorcery(text)).Should().NotBeEmpty();

    [Fact]
    public void ThePoolHeaderReadsOnlyWhenBothModesCanBeWritten()
    {
        var family = new CommanderChoiceSpellFamily();
        var ordinary = new ModalSpellFamily();
        var headers = EmbeddedCardRepository.Shared.Search(null, false, int.MaxValue)
            .SelectMany(card => PrintedLines.Of(card).Where(line => line.IsModal && line.Parts[0].Text == Header)
                .Select(line => (Card: card, Line: line))).ToArray();
        headers.Should().HaveCount(14);
        headers.Should().OnlyContain(pair => ordinary.Read(pair.Card, pair.Line) == null);
        headers.Where(pair => family.Read(pair.Card, pair.Line) != null).Select(pair => pair.Card.Name)
            .Should().BeEquivalentTo(["Collective Override", "Will of the Jeskai", "Will of the Temur"]);
    }

    [Fact]
    [Trait("ReleaseCohort", "check")]
    public void AModalIsNeverWrittenWithoutItsLimit()
    {
        var modes = Printed.Modes;
        Source(Printed).Should().Contain("new ModeLimit(");
        // A condition with no spelling, and a prompt that is not the one its effect gives.
        var unspelt = new ConditionDef.YouControl(new ObjectFilter.IsMonstrous());
        new DefinitionSourceWriter("Fixture").Condition(unspelt).Should().BeNull();
        var limited = new EffectDef.Modal(1, 2, modes, new ModeLimit(unspelt, 1));
        Source(limited).Should().BeNull();
        var spell = new SpellDef(Seq<TargetSpec>.Empty, limited);
        ((IAbilitySourceWriter)new CommanderChoiceSpellFamily()).TryWriteSpell(spell, "Fixture").Should().BeNull();
        ((IAbilitySourceWriter)new ModalSpellFamily()).TryWriteSpell(spell, "Fixture").Should().BeNull();
        Source(new EffectDef.Modal(1, 2, Seq.Of(new ModeDef("Draw a card.", modes[0].Targets, modes[0].Effect), modes[1]), Printed.Limit)).Should().BeNull();

        static string? Source(EffectDef.Modal modal)
        {
            var writer = new DefinitionSourceWriter("Fixture");
            var source = modal.SourceIn(writer);
            modal.TargetedSourceIn(new DefinitionSourceWriter("Fixture")).Should().Be(source);
            return source;
        }
    }

    private static CardEntity Sorcery(string text) => Row("Fixture Will", "Sorcery", text, power: null, toughness: null);
}
