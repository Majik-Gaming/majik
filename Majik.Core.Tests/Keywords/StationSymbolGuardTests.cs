using System.Runtime.CompilerServices;
using FluentAssertions;
using Xunit;

namespace Majik.Core.Tests.Keywords;

// CR 721.2: what a permanent has at N or more charge counters is a station symbol (StationSymbolDef). A factory or
// definition that asks the counters itself would give a different set of abilities to copies, the layer pass and
// lost-abilities effects.
[Trait("Category", "Guard")]
public sealed class StationSymbolGuardTests
{
    [Fact]
    public void CardsDoNotImplementAChargeThresholdOfTheirOwn()
    {
        var cardData = Path.Combine(RepoRoot(), "Majik.Core", "CardData");
        Directory.EnumerateFiles(cardData, "*.cs", SearchOption.AllDirectories)
            .Where(path => File.ReadLines(path).Where(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal))
                .Any(line => line.Contains("SourceHasCounters(CounterType.Charge", StringComparison.Ordinal)))
            .Select(Path.GetFileName).Should().BeEmpty("CR 721.2: StationSymbolDef is the one charge threshold on abilities");
    }

    private static string RepoRoot([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));
}
