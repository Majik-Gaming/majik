using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.CardText.Families.SpellInstructionRows;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class TargetPlayerCreatesReadingTests
{
    [Theory]
    [InlineData("a Treasure token", "Treasure", 1)]
    [InlineData("two Treasure tokens", "Treasure", 2)]
    [InlineData("ten Gold tokens", "Gold", 10)]
    [ProvesFamily("line.spell-instruction", Scenario.Baseline, Partition = TargetPlayerCreatesSpellGame.Partition)]
    public async Task ReadsWritesAndPlaysOnePlayerSlot(string batch, string token, int count)
    {
        var text = $"Target player creates {batch}.";
        var host = new CardEntity { Name = "Instruction Fixture", TypeLine = "Instant", OracleText = text, Layout = "normal" };
        var family = new InstructionSpellFamily();
        var read = OneLineSpell.Read(text.TrimEnd('.'), host);
        Assert.NotNull(read);
        var (reading, spell) = read.Value;
        family.TryRender(reading).Should().Be(text);
        spell.Targets.Should().Equal(TargetSpec.Player());
        var expected = new EffectDef.CreatePredefinedTokens(QuantityDef.Of(count), PredefinedToken.Named(token))
        {
            Creator = new Affected.Target(0),
        };
        spell.Effect.Should().Be(expected);
        var writer = (IAbilitySourceWriter)family;
        writer.TryWriteSpell(spell, host.Name)!.Value.Call.Should().Contain("Creator = new Affected.Target(0)");
        foreach (var wrong in new[] { expected with { Creator = new Affected.Target(1) }, expected with { ExplicitYou = true } })
            writer.TryWriteSpell(new SpellDef(spell.Targets, wrong), host.Name).Should().BeNull();
        writer.TryWriteSpell(new SpellDef(default, expected), host.Name).Should().BeNull();
        await ProofRunner.For(new InstructionSpellProof()).Baseline(reading);
    }

    [Fact]
    public void RefusesOtherSubjectsAndTokenShapes()
    {
        var row = new TargetPlayerCreatesSpellRow();
        foreach (var words in new TargetPlayerCreatesSpellGame().OtherWords)
            row.Read(new Phrase(words), Grammar.Engine.Start()).Should().BeNull(words);
    }
}
