using System.Globalization;
using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The proof of <see cref="EquippedCreatureGetsFamily"/>: the reading as the family's definition form
/// (<see cref="WholeLineFamily.Define"/>, what the generator writes), built by <see cref="DefinitionBuild"/> on an
/// Equipment with no other text and attached to one of two of your 3/5s beside an opponent's.
/// </summary>
public sealed class EquippedCreatureGetsProof : WholeLineProof<EquippedCreatureGetsFamily>
{
    private const string Equipped = "equipped";
    private const string Beside = "beside";
    private const string Theirs = "theirs";

    private static readonly CardEntity Equipment = new() { Name = "Fixture Blade", TypeLine = "Artifact — Equipment" };

    protected override CardEntity Host(LineReading node) => Equipment;

    public override string PartitionOf(LineReading node) =>
        EquippedCreatureGetsLinesInAGameTests.Change(node.Parameters).Toughness < 0
            ? EquippedCreatureGetsFamily.LowersToughness
            : EquippedCreatureGetsFamily.Raises;

    public override void Arrange(LineReading node, Scene scene)
    {
        var game = scene.Game;
        scene.Facts[Equipped] = game.Place(scene.You, EquippedCreatureGetsLinesInAGameTests.Host);
        scene.Facts[Beside] = game.Place(scene.You, EquippedCreatureGetsLinesInAGameTests.Host);
        scene.Facts[Theirs] = game.Place(game.Bob, EquippedCreatureGetsLinesInAGameTests.Host);
    }

    protected override Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var game = scene.Game;
        var definition = CardDefinition.Artifact(Equipment.Name, "{1}").WithSubtypes(CardSubtype.Equipment);
        if (!omitLine)
            foreach (var ability in Family.Define(node)!) definition.WithAbility(ability);
        var blade = game.Place(scene.You, (Permanent)DefinitionBuild.Build(definition.Build(), scene.You));
        using var scope = game.Game.EnterScope();
        blade.AttachTo((Permanent)scene.Facts[Equipped]!);
        return Task.CompletedTask;
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        var (power, toughness) = EquippedCreatureGetsLinesInAGameTests.Change(node.Parameters);
        Stats(scene, Equipped).Should().Be((3 + power, 5 + toughness), "the equipped creature gets exactly the change");
        Stats(scene, Beside).Should().Be((3, 5), "only the equipped creature (CR 301.5c)");
        Stats(scene, Theirs).Should().Be((3, 5), "only the equipped creature");
        ScenarioKit.Unchanged(before, after, 1);
    }

    private static (int, int) Stats(Scene scene, string fact)
    {
        var creature = (Permanent)scene.Facts[fact]!;
        return (creature.GetEffectivePower(), creature.GetEffectiveToughness());
    }

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        var (power, toughness) = EquippedCreatureGetsLinesInAGameTests.Change(node.Parameters);
        foreach (var (p, t) in new[] { (power + 1, toughness), (power - 1, toughness), (power, toughness + 1), (power, toughness - 1) })
            yield return node with { Parameters = $"{Signed(p)}/{Signed(t)}" };
    }

    private static string Signed(int n) => n.ToString("+0;-0;+0", CultureInfo.InvariantCulture);
}
