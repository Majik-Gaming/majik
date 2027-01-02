using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class ReturnWordingMutationTests
{
    [Theory]
    [InlineData("Saving Grasp", "return target creature to its owner's hand")]
    [InlineData("Quicksilver Geyser", "return up to two target permanents to their owners' hands")]
    [InlineData("Churning Eddy", "return target creature and target permanent to their owners' hands")]
    [InlineData("Peel from Reality", "return target creature and target creature you don't control to their owners' hands")]
    [InlineData("Word of Undoing", "return target creature and all Auras attached to it to their owners' hands")]
    [InlineData("Hubris", "return target creature to its owner's hand")]
    [InlineData("Filter Out", "return all nonland permanents to their owners' hands")]
    [InlineData("Wave Goodbye", "return all creatures to their owners' hands")]
    [InlineData("River's Rebuke", "return all nonland permanents to their owners' hands")]
    public async Task ChangingASupportedWordingFailsTheOriginalBoard(string name, string differentWords)
    {
        var family = new InstructionSpellFamily();
        var original = Assert.Single(family.LinesOf(name)).Reading;
        var mutant = original with { Parameters = $"{InstructionSpellFamily.PartitionOf(original)};{differentWords}" };
        Assert.NotNull(family.TryRender(mutant));
        Assert.NotEqual(original, mutant);
        var runner = ProofRunner.For(new InstructionSpellProof());

        await runner.Baseline(original);

        Assert.True(await runner.Kills(original, mutant));
    }

    [Fact]
    public async Task DroppingTheAttachedAurasFailsTheUpkeepBoard()
    {
        var family = new TriggeredLineFamily();
        var line = Assert.Single(family.LinesOf("Mark of Eviction")).Reading;
        var frame = Assert.IsType<TriggeredAbilityDef>(TriggeredLineFamily.Frame(line));
        var returned = Assert.IsType<EffectDef.ReturnToOwnersHand>(frame.Effect);
        Assert.NotNull(returned.WithAuras);
        using (var baseline = new TestGame())
            await ReturnHostInstructionGame.PlayFixture(baseline, frame);

        using var game = new TestGame();
        Assert.True(await FamilyAudit.AssertionFails(() =>
            ReturnHostInstructionGame.PlayFixture(game, frame with { Effect = returned with { WithAuras = null } })));
    }
}
