using System.Globalization;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using static Majik.Core.Api.Tests.Families.BushidoLinesInAGameTests;

namespace Majik.Core.Api.Tests.Families;

public sealed class BushidoProof : WholeLineProof<BushidoKeywordFamily>, INodeProof<LineReading>
{
    private const string Bearer = "Bushido bearer";
    private const string Expected = "bushido values";
    private const string Result = "bushido combat";
    private static readonly CardEntity Creature = new() { Name = Bearer, TypeLine = "Creature" };

    // The pool prints only single instances. These fixtures exercise order and duplicate preservation.
    IEnumerable<LineReading> INodeProof<LineReading>.Cases =>
        PoolReadings.Concat([new LineReading("bushido", "1;2"), new LineReading("bushido", "2;2")]);

    public override string PartitionOf(LineReading node) =>
        node.Parameters == "1" ? BushidoKeywordFamily.One : BushidoKeywordFamily.GreaterThanOne;

    protected override CardEntity Host(LineReading node) => Creature;

    public override void Arrange(LineReading node, Scene scene) => scene.Facts[Expected] = node.Parameters switch
    {
        "1" => new[] { 1 },
        "2" => new[] { 2 },
        "5" => new[] { 5 },
        "1;2" => new[] { 1, 2 },
        "2;2" => new[] { 2, 2 },
        _ => throw new ArgumentException($"No independent expectation for {node.Parameters}."),
    };

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var builder = CardDefinition.Creature(Bearer, "{0}", 0, 30);
        if (!omitLine)
            foreach (var ability in Family.Define(node)!.Value) builder.WithAbility(ability);

        var game = scene.Game;
        var bearer = game.Place(scene.You, (Permanent)DefinitionBuild.Build(builder, scene.You));
        var opponent = Body(game, game.Bob);
        scene.Facts[Result] = await PlayCombat(game, bearer, opponent, scene.You, game.Bob, bearerAttacks: true);
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after) =>
        ((CombatResult)scene.Facts[Result]!).Check((int[])scene.Facts[Expected]!);

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        var parts = node.Parameters.Split(';');
        yield return node with { Parameters = node.Parameters + ";1" };
        for (var i = 0; i < parts.Length; i++)
        {
            var replacement = (int.Parse(parts[i], CultureInfo.InvariantCulture) + 1).ToString(CultureInfo.InvariantCulture);
            yield return node with { Parameters = string.Join(';', parts.Select((p, j) => i == j ? replacement : p)) };
            yield return node with { Parameters = string.Join(';', parts.Where((_, j) => i != j)) };
        }
        if (!parts.SequenceEqual(parts.Reverse()))
            yield return node with { Parameters = string.Join(';', parts.Reverse()) };
    }
}
