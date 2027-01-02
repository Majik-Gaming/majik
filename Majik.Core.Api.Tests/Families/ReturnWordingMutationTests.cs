using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[OwnCardRows("Each printed reading must expose a distinct change in targets or affected objects.")]
[Trait("Category", "Guard")]
public sealed class ReturnWordingMutationTests
{
    [Theory]
    [InlineData("Hoodwink", "return target permanent to its owner's hand")]
    [InlineData("Saving Grasp", "return target creature to its owner's hand")]
    [InlineData("Aether Gale", "return six target permanents to their owners' hands")]
    [InlineData("Counterintelligence", "return one or two target permanents to their owners' hands")]
    [InlineData("Quicksilver Geyser", "return up to two target permanents to their owners' hands")]
    [InlineData("Aether Tradewinds", "return target permanent and target permanent to their owners' hands")]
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
        Assert.NotNull(family.DefineSpell(mutant));
        Assert.NotEqual(original, mutant);
        var proof = new InstructionSpellProof();

        await ProofRunner.For(proof).Baseline(original);

        using var scene = proof.NewScene();
        proof.Arrange(original, scene);
        var before = scene.Snapshot();
        Assert.True(await FamilyAudit.AssertionFails(async () =>
        {
            await proof.Play(mutant, scene);
            proof.Check(original, scene, before, scene.Snapshot());
        }));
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
