using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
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

    [Theory]
    [InlineData("Galvanizing Sawship", true)]
    [InlineData("Mind Stone", false)]
    public void TheStationCardCheckSeesAHandWrittenThreshold(string name, bool reads)
    {
        var source = $$"""
            [CardName("{{name}}")]
            class Ship { bool Active() => source.Counters.Count(CounterType.Charge) >= 3; }
            """;
        ReadsChargeForAStationCard(source).Should().Be(reads);
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("bool Active() => source.Counters.Count(CounterType.Charge) >= 3;", true)]
    [InlineData("bool Active() => source.Counters.Count(CounterType . Charge) >= 3;", true)]
    public void TheStationCardCheckDistinguishesAddingChargeCountersFromReadingThem(string extra, bool reads)
    {
        var source = $$"""
            [CardName("Galvanizing Sawship")]
            class Ship
            {
                object Landfall() => new EffectDef.PutCounters(source, CounterType.Charge, 4);
                {{extra}}
            }
            """;
        ReadsChargeForAStationCard(source).Should().Be(reads);
    }

    private static bool ReadsChargeForAStationCard(string source) =>
        source.Contains("CounterType", StringComparison.Ordinal)
        && source.Contains("Charge", StringComparison.Ordinal)
        && CardName.Matches(source).Any(match =>
            PrintedLines.IsStation(EmbeddedCardRepository.Shared.GetByName(match.Groups[1].Value)?.OracleText))
        && CSharpSyntaxTree.ParseText(source).GetRoot().DescendantNodes()
            .OfType<MemberAccessExpressionSyntax>()
            .Any(access => access.Name.Identifier.ValueText == "Charge"
                && access.Expression.GetLastToken().ValueText == "CounterType"
                && !IsCounterPlacement(access));

    private static bool IsCounterPlacement(MemberAccessExpressionSyntax access) =>
        access.Parent is ArgumentSyntax { Parent: ArgumentListSyntax { Parent: ObjectCreationExpressionSyntax creation } args } arg
        && (arg.NameColon is { Name.Identifier.ValueText: "Counter" }
            || arg.NameColon is null && args.Arguments.IndexOf(arg) == 1)
        && creation.Type is QualifiedNameSyntax { Right.Identifier.ValueText: "PutCounters" } type
        && type.Left.GetLastToken().ValueText == "EffectDef";

    private static readonly Regex CardName = new(@"CardName(?:\(| = )""([^""]+)""", RegexOptions.Compiled);

    private static string RepoRoot([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));
}
