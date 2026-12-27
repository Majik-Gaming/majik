using System.Text.RegularExpressions;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.CardText;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

[Trait("Category", "Guard")]
public sealed class PhasedBattlefieldGuardTests
{
    [Fact]
    public void PhasingLinesHaveNoDefinitionReader()
    {
        var cohort = (from card in AbilityCatalog.Pool()
                      from line in PrintedLines.Of(card)
                      where line.Number > 0 && Regex.IsMatch(LineText.Bare(line.Text),
                          @"\b(?:phases? (?:in|out)|phasing)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
                      select (card, line)).ToArray();
        Assert.NotEmpty(cohort);
        var readings = from row in cohort
                       from reader in DefinitionGenerator.Readers
                       where reader.Read(row.card, row.line) is not null
                       select $"{row.card.Name}, line {row.line.Number}: {reader.Id}";
        Assert.Empty(readings);
    }

    [Fact]
    public void RetainedReadsAreLimitedToMaintenanceAndPhasingHasNoProducer()
    {
        // Count each access, including declarations. A new caller in an
        // existing file must justify the exception too (CR 702.26b, d).
        var expected = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["Majik.Core/Cards/Permanent.cs"] = 2,
            ["Majik.Core/Cards/PermanentState.cs"] = 1,
            ["Majik.Core/Game/Game.cs"] = 3,
            ["Majik.Core/Game/Game.Leaving.cs"] = 1,
            ["Majik.Core/Game/Proposals/PaidCosts.cs"] = 3,
            ["Majik.Core/Game/TurnDriver.cs"] = 1,
            ["Majik.Core/Simulation/GameStateCloner.cs"] = 2,
            ["Majik.Core/Simulation/StandingRegistrations.cs"] = 2,
            ["Majik.Core/Zones/IZone.cs"] = 1,
            ["Majik.Core/Zones/Zone.cs"] = 3,
        };
        var identifiers = new Regex(@"\b(?:RetainedCardsView|TryGetRetained|SetPhasedStatus|SetPhasing)\b",
            RegexOptions.CultureInvariant);
        var root = Ratchet.RepoRoot();
        var actual = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var project in new[] { "Majik.Core", "Majik.Core.Api", "Majik.Bot", "Majik.Server" })
        foreach (var file in Directory.EnumerateFiles(Path.Combine(root, project), "*.cs", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (relative.Split('/').Any(part => part is "bin" or "obj")) continue;
            var count = identifiers.Count(File.ReadAllText(file));
            if (count != 0) actual.Add(relative, count);
        }

        Assert.Equal(expected.OrderBy(pair => pair.Key, StringComparer.Ordinal),
            actual.OrderBy(pair => pair.Key, StringComparer.Ordinal));
    }
}
