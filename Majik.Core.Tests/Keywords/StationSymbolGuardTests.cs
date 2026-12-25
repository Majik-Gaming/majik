using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Xunit;

namespace Majik.Core.Tests.Keywords;

// CR 722.2: what a permanent has at N or more charge counters is a station symbol (StationSymbolDef). A factory or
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
            .Select(Path.GetFileName).Should().BeEmpty("CR 722.2: StationSymbolDef is the one charge threshold on abilities");
    }

    // The same for a station card's own hand-written code, however it asks for the counters.
    [Fact]
    public void ACardWithStationSymbolsDoesNotAskForItsChargeCounters()
    {
        var cardData = Path.Combine(RepoRoot(), "Majik.Core", "CardData");
        Directory.EnumerateFiles(cardData, "*.cs", SearchOption.AllDirectories)
            .Where(path => ReadsChargeForAStationCard(File.ReadAllText(path)))
            .Select(Path.GetFileName).Should().BeEmpty("CR 722.2: write the symbol with WithStationSymbol");
    }

    [Fact]
    public void TheStationCardCheckSeesAHandWrittenThreshold()
    {
        ReadsChargeForAStationCard("[CardName(\"Galvanizing Sawship\")] x => x.Counters.Count(CounterType.Charge) >= 3")
            .Should().BeTrue();
        ReadsChargeForAStationCard("[CardName(\"Mind Stone\")] x => x.Counters.Count(CounterType.Charge) >= 3")
            .Should().BeFalse();
    }

    private static bool ReadsChargeForAStationCard(string source) =>
        source.Contains("CounterType.Charge", StringComparison.Ordinal)
        && CardName.Matches(source).Any(match =>
            PrintedLines.IsStation(EmbeddedCardRepository.Shared.GetByName(match.Groups[1].Value)?.OracleText));

    private static readonly Regex CardName = new(@"CardName(?:\(| = )""([^""]+)""", RegexOptions.Compiled);

    private static string RepoRoot([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));
}
