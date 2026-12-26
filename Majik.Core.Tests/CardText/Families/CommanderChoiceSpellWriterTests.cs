using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardData.Defined.Generated;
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

    private static EffectDef.Modal Printed => (EffectDef.Modal)WillOfTheTemur.Definition.Faces[0].Spell!.Effect;

    [Fact]
    public void TheCommittedDefinitionIsWhatTheLineReads()
    {
        var written = Written(Pool("Will of the Temur"));

        written.Definition.Should().Be(WillOfTheTemur.Definition);
        Printed.Limit.Should().Be(new ModeLimit(new ConditionDef.YouControl(new ObjectFilter.IsCommander()), 1));
        (Printed.Min, Printed.Max).Should().Be((1, 2));
    }

    [Theory]
    [InlineData(Header + Draw + Copy)]
    [InlineData(Header + "\n• Create a token that's a copy of target permanent, except it's an 8/8 Bear creature in addition to its other types." + Draw)]
    public void TheSameModesInAnotherOrderOrSizeAreData(string text) => Written(Sorcery(text)).Lines.Should().ContainSingle();

    [Theory]
    [InlineData("Choose one." + Copy + Draw)]
    [InlineData("Choose one. If you control your commander as you cast this spell, you may choose both instead." + Copy + Draw)]
    [InlineData(Header + Copy + "\n• Draw a card.")]
    [InlineData(Header + Copy + Copy)]
    [InlineData(Header + Copy + Draw + "\n• Draw a card.")]
    [InlineData(Header + Copy + Draw + "\nDraw a card.")]
    [InlineData(Header + "\n• Create a token that's a copy of target permanent, except its name is Fixture Will." + Draw)]
    [InlineData(Header + "\n• Create a token that's a copy of target permanent, except it has haste and dethrone." + Draw)]
    [InlineData(Header + Copy + "\n• Target player draws cards equal to the greatest toughness among creatures you control.")]
    public void AnyOtherHeaderOrModeRefusesTheWholeLine(string text) => Refused(Sorcery(text)).Should().NotBeEmpty();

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
