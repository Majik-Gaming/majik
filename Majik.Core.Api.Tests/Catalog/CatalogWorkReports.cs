using System.Globalization;
using System.Text;

namespace Majik.Core.Api.Tests.Catalog;

internal static class CatalogWorkReports
{
    internal static string Needs(IEnumerable<CatalogUnlocks.Card> refused)
    {
        var text = new StringBuilder("card\theld\tholds\tneeds definition\topen lines\trow ids\tnode ids\tline node ids\t"
            + "wiring lines\tper-card proof\tcomposition or proof\n");
        foreach (var card in refused.OrderBy(c => c.Name, StringComparer.Ordinal))
        {
            var lines = card.OpenLines.OrderBy(l => l.Number).ToList();
            var holds = new List<string>(card.Exceptions);
            if ((card.Holds & CatalogUnlocks.Hold.Characteristics) != 0) holds.Add("characteristics (line 0)");
            if ((card.Holds & CatalogUnlocks.Hold.NoProofUnit) != 0)
                holds.Add("no proof unit on " + string.Join(',', lines.Where(l => !l.Read && l.Rows.All(r => r.FamilyProved))
                    .Select(l => Number(l.Number))));
            text.AppendJoin('\t', card.Name, YesNo(card.Held), string.Join(" | ", holds), YesNo(card.NeedsDefinition),
                Number(lines.Count),
                string.Join('|', lines.Select(l => LineIds(l.Number, l.Rows.Select(r => r.Id)))),
                string.Join(',', card.Missing.Select(NodeId)),
                string.Join('|', lines.Select(l => LineIds(l.Number, l.Rows.SelectMany(r => r.Nodes).Select(NodeId)))),
                string.Join(',', lines.Where(l => l.NamesUnbuiltText).Select(l => Number(l.Number))),
                YesNo(card.OnlyOwnProvedRows), YesNo(card.NeedsCompositionOrProof)).Append('\n');
        }
        return text.ToString();
    }

    internal static string Parts(AbilityCatalog.Result result)
    {
        var nodes = result.Nodes.ToDictionary(n => n.Id, StringComparer.Ordinal);
        var text = new StringBuilder("rank\tnode id\tfinishes\tfinished\talone\treading\texample\n");
        for (var i = 0; i < result.Parts.Count; i++)
        {
            var part = result.Parts[i];
            var node = nodes[NodeId(part.Id)];
            text.AppendJoin('\t', Number(i + 1), node.Id, Number(part.Finishes), Number(part.Total), Number(part.Alone),
                Field(node.Reading), Field(Example(result.Index.Nodes[(node.Kind, node.Reading)]))).Append('\n');
        }
        return text.ToString();
    }

    /// <summary>The printed line the most occurrences of a reading share, so that the example is a usual one and not
    /// the shortest oddity (a cost of {0}). Ties go to the shorter line, then by ordinal.</summary>
    internal static string Example(IEnumerable<AbilityCatalog.Occurrence> occurrences) => occurrences
        .GroupBy(o => o.Printed, StringComparer.Ordinal)
        .OrderByDescending(g => g.Count()).ThenBy(g => g.Key.Length).ThenBy(g => g.Key, StringComparer.Ordinal)
        .First().Key;

    private static string LineIds(int line, IEnumerable<string> ids) =>
        Number(line) + "=" + string.Join(',', ids.Distinct(StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal));

    private static string NodeId(string unit) => unit["node:".Length..];
    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
    private static string YesNo(bool value) => value ? "yes" : "no";
    private static string Field(string value) => value.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
}
