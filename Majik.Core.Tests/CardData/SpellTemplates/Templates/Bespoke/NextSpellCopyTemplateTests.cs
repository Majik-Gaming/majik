using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardData.SpellTemplates;
using Majik.Core.CardData.SpellTemplates.Templates.Bespoke;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData.SpellTemplates.Templates.Bespoke;

public sealed class NextSpellCopyTemplateTests
{
    private const string Instruction = "When you next cast an instant or sorcery spell this turn, copy that spell. " +
        "You may choose new targets for the copy.";
    private const string WithRaid = Instruction + "\nRaid — If you attacked this turn, when you next cast an instant or sorcery " +
        "spell this turn, copy that spell an additional time. You may choose new targets for the copies.";

    [Theory]
    [InlineData("that spell. You")]
    [InlineData("it. You")]
    [InlineData("that spell and you")]
    [InlineData("it and you")]
    public void BothWordingFormsReadAndRenderAsTheSameInstruction(string copy)
    {
        var words = Instruction.Replace("that spell. You", copy, StringComparison.Ordinal);
        var family = new InstructionSpellFamily();
        var row = new CardEntity { Name = "Copy Fixture", TypeLine = "Instant", OracleText = words };
        var reading = family.Read(row, words);
        Assert.NotNull(reading);
        family.TryRender(reading).Should().Be(words);
        family.DefineSpell(reading)!.Effect.Should().Be(new EffectDef.CopyNextInstantOrSorcery());
    }

    [Fact]
    public void WholeInstructionNeedsNoPartialTemplate()
    {
        using var game = new TestGame();
        new NextSpellCopyTemplate().TryBind(Context(game, Instruction, "Doublecast")).Should().BeNull();
    }

    [Fact]
    public void RaidRemainsAPartialBindingAndRequiresTriggersAndStack()
    {
        using var game = new TestGame();
        var template = new NextSpellCopyTemplate();
        var ctx = Context(game, WithRaid);
        template.TryBind(ctx with { Stack = null, Triggers = null }).Should().BeNull();
        template.TryBind(ctx)!.Effect.Should().Be(new EffectDef.CopyNextInstantOrSorcery());
    }

    private static SpellBindContext Context(TestGame game, string text, string name = "Copy Fixture") =>
        new(new CardEntity { Name = name, OracleText = text }, game.Alice, static value => value,
            Effects: null, Stack: game.Services.Stack, Triggers: game.Services.Triggers);
}
