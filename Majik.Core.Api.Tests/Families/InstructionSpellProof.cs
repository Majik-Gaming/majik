using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The proof of <see cref="InstructionSpellFamily"/>: an instant whose only instruction is the reading is cast and
/// does what the row's games say (<see cref="SpellRowGame"/>).</summary>
public sealed class InstructionSpellProof : WholeLineProof<InstructionSpellFamily>
{
    public override IEnumerable<LineReading> PoolReadings => base.PoolReadings.Append(
        new LineReading(InstructionSpellFamily.FamilyName, $"forbid-attack;{((BoardSpellGame)SpellRowGame.For("forbid-attack")).Words}"));

    public override string PartitionOf(LineReading node) => InstructionSpellFamily.PartitionOf(node);

    private SpellRowGame Game(LineReading node) => SpellRowGame.For(PartitionOf(node));

    protected override CardEntity Host(LineReading node)
    {
        var printed = Family.TryRender(node) ?? "";
        var counted = CountedBoostWords.Of(Words(node)) is not null || InstructionSpellFamily.PartitionOf(node) == "damage";
        // "Deals X damage" with no "where X is" is the announced X (CR 107.3a).
        var cost = counted && !(Words(node).Contains(" deals X damage ", StringComparison.Ordinal)
            && !Words(node).Contains("where X is", StringComparison.Ordinal)) ? "{1}" : "{X}";
        if (InstructionSpellFamily.PartitionOf(node) == ConditionedSpellRow.Name
            && Words(node).IndexOf(ConditionedSpellRow.BasisSeparator, StringComparison.Ordinal) is >= 0 and var split)
            printed = Words(node)[..split] + ".\n" + printed;
        if (printed.Contains("the sacrificed creature's power", StringComparison.Ordinal))
            printed = "As an additional cost to cast this spell, sacrifice a creature.\n" + printed;
        if (printed.Contains(CountedBoostWords.ExiledPower, StringComparison.Ordinal))
            printed = "As an additional cost to cast this spell, exile a creature card from your graveyard.\n" + printed;
        if (printed.Contains(LinkedCastInAGameTests.BargainSpellClause, StringComparison.Ordinal))
            printed = "Bargain\n" + printed;
        if (PartitionOf(node) == "kicked" && KickedSpellGame.LinkedPriceWitness(Family.DefineSpell(node)) is { } witness)
        {
            var face = NamedCardFactory.DeclaredDefinitionOf(witness)!.Faces[0];
            printed = OptionalCastPriceFamily.Print(OptionalCastPriceDef.Of(face)!) + "\n" + printed;
        }
        if (node.Rest is not { } label)
            return new() { Name = node.Self ?? "Instruction Fixture", TypeLine = "Instant", Layout = "normal",
                ManaCost = cost, OracleText = printed };
        return new() { Name = $"{label} // Other Half", TypeLine = "Instant // Sorcery", Layout = "split",
            Faces = [new(label, cost, "Instant", printed[(label.Length + 2)..]), new("Other Half", "{R}", "Sorcery", "")] };
    }

    public override void Arrange(LineReading node, Scene scene)
    {
        scene.Facts["printed face"] = (node.Rest, node.FuseFace);
        if (PartitionOf(node) == "kicked")
        {
            scene.Facts["printed words"] = Words(node);
            if (Words(node).Contains(LinkedCastInAGameTests.BargainSpellClause, StringComparison.Ordinal))
                scene.Facts["bargain spell"] = LinkedCastInAGameTests.BargainSpellCard(Words(node));
            else if (KickedSpellGame.LinkedPriceWitness(Family.DefineSpell(node)) is { } witness)
                scene.Facts["linked spell"] = witness;
        }
        var game = Game(node);
        if (game is CastFromHandSpellGame handCast)
            scene.Facts[BoardSpellGame.FixtureBoard] = handCast.ArrangeOriginal(scene, Family.DefineSpell(node)!);
        else if (game is BoardSpellGame { SharesItsBoardWithMutants: true } board)
            scene.Facts[BoardSpellGame.FixtureBoard] = board.ArrangeFixture(scene, Words(node));
    }

    private static string Words(LineReading node) => node.Parameters[(node.Parameters.IndexOf(';') + 1)..];

    protected override Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        if (!Equals(scene.Facts["printed face"], (node.Rest, node.FuseFace)))
            throw new NotSupportedException("The reading must identify the face played by this game.");
        scene.Facts["words"] = Words(node);
        scene.Facts["self"] = node.Self;
        return Game(node).PlaySpell(omitLine ? null : Family.DefineSpell(node)!, scene);
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        if (Game(node) is BoardSpellGame board) board.Check(scene);
        else if (Game(node) is KickedSpellGame kicked) kicked.Check(scene);
        else if (Game(node) is CastManaDrawSpellGame castManaDraw) castManaDraw.Check(scene, before, after);
        else if (Game(node) is CoinFlipSpellGame coin) coin.Check(scene, Words(node));
        else Game(node).Check(before, after);
    }

    /// <summary>Another row, no words, and the row's near misses: none of them is this reading.</summary>
    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        var row = PartitionOf(node);
        yield return node with { Parameters = "zz" + node.Parameters[row.Length..] };
        yield return node with { Parameters = row };
        if (row == LookAssignmentsSpellGame.Key)
        {
            foreach (var changed in LookAssignmentsObserver.Mutations(Words(node)))
                yield return node with { Parameters = $"{row};{changed}" };
            yield break;
        }
        if (row == TopTakeSpellGame.Key)
        {
            foreach (var changed in TopTakeObserver.Mutations(Words(node)))
                yield return node with { Parameters = $"{row};{changed}" };
        }
        if (Game(node) is MillHandSpellGame)
        {
            foreach (var changed in MillHandSpellGame.Mutations(Words(node)).Where(changed => changed != Words(node)))
                yield return node with { Parameters = $"{row};{changed}" };
            yield break;
        }
        if (row == DamageRedirectSpellGame.Id)
            foreach (var changed in DamageRedirectSpellGame.Mutations(Words(node)).Where(changed => changed != Words(node)))
                yield return node with { Parameters = $"{row};{changed}" };
        if (row == "keyword-action" && Words(node) is "incubate X twice, where X is the number of lands you control")
        {
            yield return node with { Parameters = $"{row};incubate X, where X is the number of lands you control" };
            yield return node with { Parameters = $"{row};incubate X twice, where X is the number of creatures you control" };
        }
        foreach (var words in Game(node).OtherWords)
            if (words != Words(node)) yield return node with { Parameters = $"{row};{words}" };
    }
}
