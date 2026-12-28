using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class ActivatedEachPlayerExilesProof : WholeLineProof<ActivatedEachPlayerExilesFamily>
{
    protected override CardEntity Host(LineReading node) => new() { Name = EachPlayerExileInAGameTests.Fixture, TypeLine = "Artifact" };

    public override void Arrange(LineReading node, Scene scene)
    {
        scene.Game.Place(scene.Game.Bob, "Forest", ZoneType.Graveyard);
        var own = scene.Game.Place(scene.You, "Grizzly Bears", ZoneType.Graveyard);
        scene.Game.Script(scene.You).QueueFromPile(own);
    }

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        if (omitLine) return;
        var frame = Assert.IsType<ActivatedAbilityDef>(Assert.Single(Family.Define(node)!.Value));
        var source = EachPlayerExileInAGameTests.Install(scene.Game, scene.You, frame);
        Assert.True(await scene.Game.ActivateAsync(scene.You, Assert.Single(source.Abilities.OfType<ActivatedAbility>())));
        await scene.Game.ResolveAsync();
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        Assert.Equal(before[0].Exile + 1, after[0].Exile);
        Assert.Equal(before[1].Exile + 1, after[1].Exile);
        Assert.Empty(after[0].Graveyard);
        Assert.Empty(after[1].Graveyard);
    }

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        yield return node with { Parameters = node.Parameters.Replace("Each opponent", "Target opponent", StringComparison.Ordinal) };
        yield return node with { Parameters = node.Parameters.Replace("a card", "two cards", StringComparison.Ordinal) };
        yield return node with { Parameters = node.Parameters.Replace("You may exile", "Exile", StringComparison.Ordinal) };
    }
}

public sealed partial class EachPlayerExileInAGameTests
{
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Baseline)]
    public async Task ThePrintedReadingPlaysAndNearMissesAreRefused()
    {
        var proof = new ActivatedEachPlayerExilesProof();
        var runner = ProofRunner.For(proof);
        var reading = Assert.Single(proof.PoolReadings);
        Assert.Empty(await FamilyAudit.RegisteredReadings(FamilyId));
        Assert.Empty(await FamilyAudit.RegisteredLineRemovals(FamilyId));
        foreach (var mutant in proof.Mutations(reading))
            Assert.True(await runner.Kills(reading, mutant), mutant.Parameters);
    }
}
