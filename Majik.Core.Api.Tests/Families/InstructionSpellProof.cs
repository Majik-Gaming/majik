using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The proof of <see cref="InstructionSpellFamily"/>: an instant whose only instruction is the reading is cast and
/// does what the row's games say (<see cref="SpellRowGame"/>).</summary>
public sealed class InstructionSpellProof : WholeLineProof<InstructionSpellFamily>
{
    public override string PartitionOf(LineReading node) => InstructionSpellFamily.PartitionOf(node);

    private SpellRowGame Game(LineReading node) => SpellRowGame.For(PartitionOf(node));

    protected override CardEntity Host(LineReading node) => new()
    {
        Name = node.Self ?? "Instruction Fixture", TypeLine = "Instant", Layout = "normal", ManaCost = "{X}",
        OracleText = Family.TryRender(node) ?? "",
    };

    public override void Arrange(LineReading node, Scene scene)
    {
        if (Game(node) is CastFromHandSpellGame handCast)
            scene.Facts[BoardSpellGame.FixtureBoard] = handCast.ArrangeOriginal(scene, Family.DefineSpell(node)!);
    }

    protected override Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        // A board is arranged for the words of the reading played.
        scene.Facts["words"] = node.Parameters[(node.Parameters.IndexOf(';') + 1)..];
        scene.Facts["self"] = node.Self;
        return Game(node).PlaySpell(omitLine ? null : Family.DefineSpell(node)!, scene);
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        if (Game(node) is BoardSpellGame board) board.Check(scene);
        else if (Game(node) is KickedSpellGame kicked) kicked.Check(scene);
        else if (Game(node) is CastManaDrawSpellGame castManaDraw) castManaDraw.Check(scene, before, after);
        else Game(node).Check(before, after);
    }

    /// <summary>Another row, no words, and the row's near misses: none of them is this reading.</summary>
    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        var row = PartitionOf(node);
        yield return node with { Parameters = "zz" + node.Parameters[row.Length..] };
        yield return node with { Parameters = row };
        foreach (var words in Game(node).OtherWords) yield return node with { Parameters = $"{row};{words}" };
    }
}
