using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Zones;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The reading on a creature spell: countered every way, it resolves; without the line it does not.</summary>
public sealed class ThisSpellCannotBeCounteredProof : WholeLineProof<SpellCannotBeCounteredFamily>
{
    private const string Fixture = "Unanswerable Fixture";
    private const string Countered = "countered";

    protected override CardEntity Host(LineReading node) => new()
    {
        Name = Fixture, TypeLine = "Creature", ManaCost = "{1}", OracleText = Family.TryRender(node),
    };

    public override void Arrange(LineReading node, Scene scene)
    {
    }

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var definition = CardDefinition.Creature(Fixture, "{1}", 1, 1);
        if (!omitLine)
            foreach (var ability in Family.Define(node)!.Value)
                definition.WithAbility(ability);
        var card = scene.Game.Place(scene.You, DefinitionBuild.Build(definition.Build(), scene.You), ZoneType.Hand);
        var spell = await CannotBeCounteredGames.Cast(scene.Game, scene.You, card, "1");
        scene.Facts[Countered] = await CannotBeCounteredGames.CounterEveryWay(scene.Game, scene.You, scene.Game.Bob, spell);
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        scene.Facts[Countered].Should().Be(false);
        after[0].Battlefield.Should().Contain(Fixture);
    }

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        yield return node with { Parameters = "spells" };
        yield return node with { Parameters = "" };
    }
}

/// <summary>The reading on an artifact of yours: the sample spells of both seats, countered every way.</summary>
public sealed class SpellsCannotBeCounteredProof : WholeLineProof<SpellsCannotBeCounteredFamily>
{
    private const string Fixture = "Shelter Fixture";
    private const string Results = "results";

    protected override CardEntity Host(LineReading node) => new()
    {
        Name = Fixture, TypeLine = "Artifact", ManaCost = "{1}", OracleText = Family.TryRender(node),
    };

    public override void Arrange(LineReading node, Scene scene)
    {
    }

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var definition = CardDefinition.Artifact(Fixture, "{1}");
        if (!omitLine)
            foreach (var ability in Family.Define(node)!.Value)
                definition.WithAbility(ability);
        scene.Game.Place(scene.You, DefinitionBuild.Build(definition.Build(), scene.You));
        scene.Facts[Results] = await SampleSpells.CounterAll(scene.Game, scene.You, scene.Game.Bob);
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after) =>
        ((List<(string, bool)>)scene.Facts[Results]!).Should()
            .Equal(SampleSpells.Expected(SampleSpells.Kind.Of(node.Parameters)), node.Parameters);

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        var yours = node.Parameters.EndsWith(" you control", StringComparison.Ordinal);
        var everyone = yours ? node.Parameters[..^" you control".Length] : node.Parameters;
        yield return node with { Parameters = yours ? everyone : everyone + " you control" };
        yield return node with { Parameters = (node.Parameters.StartsWith("Sliver", StringComparison.Ordinal) ? "Creature" : "Sliver") + " spells" };
    }
}
