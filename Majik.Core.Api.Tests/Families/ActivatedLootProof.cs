using System.Globalization;
using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Primitives;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Exercises every reading in isolation, including costs on cards whose other lines prevent a named build.
/// Only the separate named-card games in <see cref="ActivatedLootProofTests"/> supply record claims.</summary>
public sealed class ActivatedLootProof : WholeLineProof<ActivatedLootFamily>
{
    private const string Fixture = "Loot Fixture";

    public override string PartitionOf(LineReading node) => ActivatedLootFamily.PartitionOf(node);

    protected override CardEntity Host(LineReading node)
    {
        if (node.Rest is not { } face) return new CardEntity { Name = Fixture, TypeLine = "Artifact" };
        return FamilyCards.PoolLines().Where(c => c.Lines.Any(l => l.Face == face)).Select(c => c.Card).FirstOrDefault()
            ?? new CardEntity { Name = Fixture, TypeLine = "Artifact" };
    }

    public override void Arrange(LineReading node, Scene scene) => scene.Facts[Fixture] = node;

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var original = (LineReading)scene.Facts[Fixture]!;
        node.Rest.Should().Be(original.Rest);
        var definition = CardDefinition.Artifact(Fixture, "{0}");
        if (!omitLine)
            definition.WithAbility(Family.Define(node)!.Value.Single());
        var artifact = (Permanent)scene.Game.Place(scene.You, DefinitionBuild.Build(definition.Build(), scene.You));
        var (mana, tap, count) = Parameters(original);
        if (!tap) Fx.Tap(artifact, scene.You);
        var reflexive = PartitionOf(original) == ActivatedLootFamily.Reflexive;
        await ActivatedLootProofTests.Play(scene.Game, scene.You, artifact, mana, tap, count, newest: !reflexive, reflexive: reflexive);
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        var (_, _, count) = Parameters(node);
        after[0].Library.Should().Be(before[0].Library - count);
        after[0].Hand.Should().Equal(PartitionOf(node) == ActivatedLootFamily.Reflexive
            ? ScenarioKit.Library.Take(count) : new[] { "Memnite" }.Concat(ScenarioKit.Library.Take(count - 1)));
    }

    internal static (string Mana, bool Tap, int Count) Parameters(LineReading node)
    {
        var parts = node.Parameters.Split(';');
        return (parts[0], parts[1] == "1", int.Parse(parts[2], CultureInfo.InvariantCulture));
    }

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        var parts = node.Parameters.Split(';');
        var tail = parts.Length == 5 ? $";{parts[3]};{parts[4]}" : "";
        if (parts.Length == 5)
        {
            yield return node with { Parameters = node.Parameters.Replace("nonland card", "creature card", StringComparison.Ordinal) };
            yield return node with { Parameters = node.Parameters.Replace("two charge counters", "three charge counters", StringComparison.Ordinal) };
        }
        yield return node with { Parameters = $"{parts[0]}{{1}};{parts[1]};{parts[2]}{tail}" };
        yield return node with { Parameters = $"{parts[0]};{(parts[1] == "1" ? "0" : "1")};{parts[2]}{tail}" };
        yield return node with { Parameters = $"{parts[0]};{parts[1]};{(parts[2] == "1" ? "2" : "1")}{tail}" };
        yield return node with { Parameters = $"{parts[0]};{parts[1]};0" };
    }
}
