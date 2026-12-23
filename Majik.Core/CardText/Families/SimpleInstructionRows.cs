using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>
/// The closed list of instructions <see cref="SimpleActivationFamily"/> claims: untargeted, one sentence, done by the
/// ability's controller. An instruction is one row here with its games. The reading is the grammar's effect readers and
/// the C# the record's own <c>SourceIn</c>.
/// </summary>
internal static class SimpleInstructionRows
{
    internal const string Draw = "draw";
    internal const string GainLife = "gain-life";

    internal static readonly IReadOnlyList<SimpleInstructionRow> All =
    [
        // CR 121.1, 121.2: one to five cards, no "for each" and no "equal to".
        new(Draw, ": Draw ", static effect => effect is EffectDef.Draw { Count: QuantityDef.Fixed { Value: >= 1 and <= 5 } }),
        // CR 119.3.
        new(GainLife, ": You gain ", static effect => effect is EffectDef.GainLife { Amount: QuantityDef.Fixed { Value: >= 1 } }),
    ];

    /// <summary>The row of <paramref name="effect"/>, or null when no row is exactly it.</summary>
    internal static SimpleInstructionRow? Of(EffectDef effect)
    {
        foreach (var row in All)
            if (row.Matches(effect)) return row;
        return null;
    }

    /// <summary>Whether the line holds the words a row's instruction begins with. Allocates nothing.</summary>
    internal static bool MayHold(string line)
    {
        foreach (var row in All)
            if (line.Contains(row.Marker, StringComparison.Ordinal)) return true;
        return false;
    }
}

/// <summary>One instruction: the partition of its lines, the words it is printed with after the costs, and the exact
/// effect record it is.</summary>
internal sealed record SimpleInstructionRow(string Partition, string Marker, Func<EffectDef, bool> Matches);
