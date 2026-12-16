using System.Globalization;
using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The Soulshift 1 scenario games use a definition-built fixture, because the card that prints that value has a sibling line
/// no family reads yet (#5995). Each scenario checks the controller at death (CR 603.10a), the mana-value limit, independent
/// targets after simultaneous deaths, and a held target that has become a new object (CR 400.7, 608.2b).
/// </summary>
public sealed class SoulshiftProof : WholeLineProof<SoulshiftKeywordFamily>, INodeProof<LineReading>
{
    // The pool repeats only equal numbers. This extra case makes a reordering observable.
    IEnumerable<LineReading> INodeProof<LineReading>.Cases => PoolReadings.Append(new("soulshift", "1;2"));

    public override string PartitionOf(LineReading node) => node.Parameters switch
    {
        "1" => SoulshiftKeywordFamily.One,
        _ when node.Parameters.Contains(';') => SoulshiftKeywordFamily.Multiple,
        _ => SoulshiftKeywordFamily.GreaterThanOne,
    };

    protected override CardEntity Host(LineReading node) => new() { TypeLine = "Artifact Creature" };

    public override void Arrange(LineReading node, Scene scene) => scene.Facts["printed limits"] = node.Parameters switch
    {
        "1" => new[] { 1 },
        "2" => new[] { 2 },
        "3" => new[] { 3 },
        "4" => new[] { 4 },
        "5" => new[] { 5 },
        "6" => new[] { 6 },
        "7" => new[] { 7 },
        "8" => new[] { 8 },
        "4;4" => new[] { 4, 4 },
        "1;2" => new[] { 1, 2 },
        _ => throw new ArgumentException($"No independent expectation for {node.Parameters}."),
    };

    protected override Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var bearer = scene.Game.Place(scene.You, Build(scene.You, node, omitLine));
        return SoulshiftLinesInAGameTests.PlayDeath(scene.Game, bearer, scene.You, (int[])scene.Facts["printed limits"]!);
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after) =>
        (after[0].Hand.Count - before[0].Hand.Count).Should().Be(((int[])scene.Facts["printed limits"]!).Length);

    internal Permanent Build(Player owner, LineReading node, bool omitLine = false)
    {
        var builder = CardDefinition.Creature("Soulshift fixture", "{9}", 1, 1);
        if (!omitLine)
            foreach (var ability in Family.Define(node)!.Value)
                builder.WithAbility(ability);
        return (Permanent)DefinitionBuild.Build(builder, owner);
    }

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        var parts = node.Parameters.Split(';');
        yield return node with { Parameters = node.Parameters + ";1" };
        for (var i = 0; i < parts.Length; i++)
        {
            var increased = (int.Parse(parts[i], CultureInfo.InvariantCulture) + 1).ToString(CultureInfo.InvariantCulture);
            yield return node with { Parameters = string.Join(';', parts.Select((part, j) => i == j ? increased : part)) };
            yield return node with { Parameters = string.Join(';', parts.Where((_, j) => i != j)) };
        }
        if (!parts.SequenceEqual(parts.Reverse()))
            yield return node with { Parameters = string.Join(';', parts.Reverse()) };
    }
}
