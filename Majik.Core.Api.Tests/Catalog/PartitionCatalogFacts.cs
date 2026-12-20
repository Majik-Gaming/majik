using System.Text;
using Majik.Core.Api.Tests.Families;
using Majik.Core.CardText;

namespace Majik.Core.Api.Tests.Catalog;

/// <summary>Scenario evidence for a family whose partitions can be proved independently.</summary>
internal static class PartitionCatalogFacts
{
    private static readonly Scenario[] Scenarios = Enum.GetValues<Scenario>();

    internal static string FileName(string family, string partition) =>
        $"partition-{family}--{Convert.ToHexStringLower(Encoding.UTF8.GetBytes(partition))}.tsv";

    internal static IEnumerable<(string Name, string Text)> Project(string id, AbilityCatalog.Standing standing,
        IReadOnlyList<ProofCell> cells, Func<string, bool> isRealGame)
    {
        if (standing.Family is not { Info.Form: ProofForm.Scenarios, Info.Partitions.Count: > 0 } family)
            throw new InvalidOperationException($"{id} needs declared scenario partitions to emit partition evidence.");

        var played = AbilityCatalog.PassingProofs(family, cells, isRealGame)
            .ToLookup(cell => (cell.Partition, cell.Scenario));
        var passing = 0;
        var required = 0;
        foreach (var partition in family.Info.Partitions)
        {
            var exclusions = family.Info.Exclusions.Where(exclusion => exclusion.Partition is null || exclusion.Partition == partition)
                .ToLookup(exclusion => exclusion.Scenario);
            var rows = new StringBuilder("family\tpartition\tscenario\tresult\tgames\texclusions\n");
            foreach (var scenario in Scenarios)
            {
                var games = string.Join(" | ", played[(partition, scenario)].Select(Description).Distinct().Order(StringComparer.Ordinal));
                var reasons = string.Join(" | ", exclusions[scenario].Select(exclusion => Field(exclusion.Reason)).Order(StringComparer.Ordinal));
                var excluded = exclusions.Contains(scenario);
                var passed = games.Length > 0;
                if (!excluded) required++;
                if (passed) passing++;
                var result = excluded ? "excluded" : passed ? "passed" : "missing";
                rows.Append(id).Append('\t').Append(Field(partition)).Append('\t').Append(scenario).Append('\t')
                    .Append(result).Append('\t').Append(passed ? games : "-").Append('\t')
                    .Append(excluded ? reasons : "-").Append('\n');
            }
            yield return (FileName(id, partition), rows.ToString());
        }

        if (passing != standing.Passing || required != standing.Required)
            throw new InvalidOperationException($"Partition evidence for {id} disagrees with the family catalog.");
    }

    private static string Description(ProofCell cell) =>
        Field(cell.Wording is { } wording ? $"{cell.Test} [{wording}]" : cell.Test);

    private static string Field(string text) => text.Replace('\t', ' ').ReplaceLineEndings(" ");
}
